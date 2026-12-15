using System.Text;
using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using Microsoft.Extensions.Time.Testing;
using Xunit;
using YaacidNext.Core;

namespace YaacidNext.Tests;

public sealed class ProtocolTests
{
    private sealed class FragmentedStream(byte[] data):MemoryStream(data)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken cancellationToken=default)
            =>base.ReadAsync(buffer[..Math.Min(1,buffer.Length)],cancellationToken);
    }
    private static async Task<AmiFrame> Parse(string text)
    {
        using var stream=new FragmentedStream(Encoding.UTF8.GetBytes(text+"\r\n\r\n"));
        return await new AmiReader(stream).ReadAsync(default);
    }
    [Fact]
    public async Task FragmentedFramesAndEof()
    {
        using var stream=new FragmentedStream(Encoding.UTF8.GetBytes("Asterisk Call Manager/1.0\r\nEvent: Test\r\nKey: first: second\r\n\r\nResponse: Pong\r\nActionID: abc\r\n\r\n"));
        var reader=new AmiReader(stream);
        await reader.ReadBannerAsync(default);
        Assert.Equal("first: second",(await reader.ReadAsync(default))["key"]);
        Assert.Equal("abc",(await reader.ReadAsync(default))["ActionID"]);
        await Assert.ThrowsAsync<EndOfStreamException>(()=>reader.ReadAsync(default));
    }
    [Fact]
    public async Task MalformedAndOversizeRejected()
    {
        await Assert.ThrowsAsync<InvalidDataException>(()=>Parse("not a header"));
        await Assert.ThrowsAsync<InvalidDataException>(()=>Parse("Key: "+new string('x',9000)));
        using var memory=new MemoryStream();
        await Assert.ThrowsAsync<ArgumentException>(()=>AmiReader.WriteAsync(memory,default,("Username","bad\r\nAction: Command")));
        Assert.Equal(0,memory.Length);
    }
    [Fact]
    public async Task RoutingIsIndependentOfForwardingAndOtherExtensions()
    {
        var router=new CallRouter(new("5550100","100"));
        async Task<IncomingCall?> Send(string frame)=>router.Handle(await Parse(frame));
        Assert.Null(await Send("Event: Newchannel\r\nUniqueid: a\r\nCallerIDNum: 5550200"));
        Assert.NotNull(await Send("Event: Newexten\r\nUniqueid: a\r\nContext: from-pstn\r\nExtension: 5550100\r\nPriority: 1"));
        Assert.Null(await Send("Event: Dial\r\nSrcUniqueID: a\r\nDestUniqueID: a2\r\nDestination: Local/forward-1\r\nCallerID: 5550200"));
        Assert.Null(await Send("Event: Dial\r\nSrcUniqueID: a2\r\nDestination: SIP/100-1\r\nCallerID: 5550200"));
        Assert.Null(await Send("Event: Newchannel\r\nUniqueid: b\r\nCallerIDNum: 5550201"));
        Assert.Null(await Send("Event: Newexten\r\nUniqueid: b\r\nContext: from-pstn\r\nExtension: 5550101\r\nPriority: 1"));
        Assert.Null(await Send("Event: Dial\r\nSrcUniqueID: b\r\nDestUniqueID: b2\r\nDestination: SIP/100-2\r\nCallerID: 5550201"));
        Assert.Null(await Send("Event: Newchannel\r\nUniqueid: c\r\nCallerIDNum: 5550202"));
        Assert.Equal("5550202",(await Send("Event: Newexten\r\nUniqueid: c\r\nContext: from-pstn\r\nExtension: 5550100\r\nPriority: 1"))?.Caller);
    }
    [Fact]
    public async Task CacheExpiresWithVirtualTime()
    {
        var clock=new FakeTimeProvider();
        var router=new CallRouter(new("5550100"),clock);
        var initial=await Parse("Event: Newchannel\r\nUniqueid: a\r\nCallerIDNum: 5550200");
        var target=await Parse("Event: Newexten\r\nUniqueid: a\r\nContext: from-pstn\r\nExtension: 5550100\r\nPriority: 1");
        router.Handle(initial); Assert.NotNull(router.Handle(target));
        Assert.Null(router.Handle(target));
        clock.Advance(TimeSpan.FromMinutes(11));
        Assert.Null(router.Handle(target));
        Assert.NotNull(router.Handle(initial));
    }
    private sealed class BlockingLookup(TaskCompletionSource<bool> entered,TaskCompletionSource<bool> release):IContactLookup
    {
        public async Task<Contact?> FindAsync(string phone,CancellationToken ct)
        {
            entered.TrySetResult(true);
            await release.Task.WaitAsync(ct);
            return null;
        }
    }
    [Fact]
    public async Task SlowLookupDoesNotBlockRouting()
    {
        var entered=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int count=0;
        var pipeline=new CallPipeline(new CallRouter(new("5550100")),new BlockingLookup(entered,release),_=>{if(Interlocked.Increment(ref count)==2)second.TrySetResult(true);},(_,_)=>{},()=>{},lookupTimeout:TimeSpan.FromSeconds(10));
        var frames=Channel.CreateUnbounded<AmiFrame>();
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var task=pipeline.RunAsync(frames.Reader,stop.Token);
        async Task Call(string id)
        {
            await frames.Writer.WriteAsync(await Parse($"Event: Newchannel\r\nUniqueid: {id}\r\nCallerIDNum: 5550200"),stop.Token);
            await frames.Writer.WriteAsync(await Parse($"Event: Newexten\r\nUniqueid: {id}\r\nContext: from-pstn\r\nExtension: 5550100\r\nPriority: 1"),stop.Token);
        }
        try
        {
            await Call("a"); await entered.Task.WaitAsync(stop.Token);
            await Call("b"); await second.Task.WaitAsync(stop.Token);
            Assert.Equal(2,Volatile.Read(ref count));
        }
        finally { release.TrySetResult(true); frames.Writer.TryComplete(); await task; }
    }
    [Fact]
    public async Task LoginRejectionAndEofRetry()
    {
        using var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var accepted=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task Server()
        {
            for(int i=0;i<3;i++)
            {
                using var peer=await listener.AcceptTcpClientAsync(stop.Token);
                using var stream=peer.GetStream();
                await stream.WriteAsync(Encoding.UTF8.GetBytes("Asterisk Call Manager/1.0\r\n"),stop.Token);
                var reader=new AmiReader(stream); var login=await reader.ReadAsync(stop.Token);
                if(i==0){await AmiReader.WriteAsync(stream,stop.Token,("Response","Error"),("ActionID",login["ActionID"]));continue;}
                await AmiReader.WriteAsync(stream,stop.Token,("Response","Success"),("ActionID",login["ActionID"]));
                var ping=await reader.ReadAsync(stop.Token);
                await AmiReader.WriteAsync(stream,stop.Token,("Response","Pong"),("ActionID",ping["ActionID"]));
                if(i==1) continue; // immediate EOF after successful login/ping
                accepted.TrySetResult(true);
                await Task.Delay(Timeout.Infinite,stop.Token);
            }
        }
        var server=Server();
        var client=new AmiClient(new("127.0.0.1",((IPEndPoint)listener.LocalEndpoint).Port,"test","test",false)
        { Timeout=TimeSpan.FromSeconds(2),PingInterval=TimeSpan.FromSeconds(2),RetryMin=TimeSpan.FromMilliseconds(50),RetryMax=TimeSpan.FromMilliseconds(100) });
        var run=client.RunAsync(stop.Token);
        try
        {
            await accepted.Task.WaitAsync(stop.Token);
            while(client.Status.State!=ConnectionState.Connected||client.Status.Disconnects<2) await Task.Delay(10,stop.Token);
            Assert.True(client.Status.LastPong.HasValue);
            Assert.DoesNotContain("test",new AmiOptions("x",1,"test","test").ToString());
        }
        finally { await stop.CancelAsync(); await run; try{await server;}catch(OperationCanceledException){} }
        Assert.Equal(ConnectionState.Disconnected,client.Status.State);
    }

    [Fact]
    public async Task InternalCallsAreOptIn()
    {
        var incoming=await Parse("Event: Newchannel\r\nUniqueid: x\r\nCallerIDNum: 200");
        var target=await Parse("Event: Newexten\r\nUniqueid: x\r\nContext: from-internal\r\nExtension: 100\r\nPriority: 1");
        var off=new CallRouter(new("5550100","100"));
        off.Handle(incoming); Assert.Null(off.Handle(target));
        var on=new CallRouter(new("5550100","100",true));
        on.Handle(incoming); Assert.Equal("200",on.Handle(target)?.Caller);
        Assert.Null(on.Handle(target));
    }
    [Fact]
    public async Task WrongActionIdDoesNotKeepConnectionAliveWithVirtualTime()
    {
        using var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var clock=new FakeTimeProvider();
        var wrongSent=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var recovered=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task Server()
        {
            for(int i=0;i<2;i++)
            {
                using var peer=await listener.AcceptTcpClientAsync(stop.Token);
                using var stream=peer.GetStream();
                await stream.WriteAsync(Encoding.UTF8.GetBytes("Asterisk Call Manager/1.0\r\n"),stop.Token);
                var reader=new AmiReader(stream);
                var login=await reader.ReadAsync(stop.Token);
                await AmiReader.WriteAsync(stream,stop.Token,("Response","Success"),("ActionID",login["ActionID"]));
                var ping=await reader.ReadAsync(stop.Token);
                await AmiReader.WriteAsync(stream,stop.Token,("Response","Pong"),("ActionID",i==0?"incorrect":ping["ActionID"]));
                if(i==0)
                {
                    wrongSent.TrySetResult(true);
                    try { await reader.ReadAsync(stop.Token); } catch(EndOfStreamException) {}
                }
                else
                {
                    recovered.TrySetResult(true);
                    await Task.Delay(Timeout.Infinite,stop.Token);
                }
            }
        }
        var server=Server();
        var client=new AmiClient(new("127.0.0.1",((IPEndPoint)listener.LocalEndpoint).Port,"test","test",false)
        { Timeout=TimeSpan.FromSeconds(10),PingInterval=TimeSpan.FromSeconds(30),RetryMin=TimeSpan.FromSeconds(5),RetryMax=TimeSpan.FromSeconds(5) },clock);
        var run=client.RunAsync(stop.Token);
        try
        {
            await wrongSent.Task.WaitAsync(stop.Token);
            Assert.NotEqual(ConnectionState.Connected,client.Status.State);
            clock.Advance(TimeSpan.FromSeconds(11));
            while(client.Status.Disconnects==0) await Task.Delay(10,stop.Token);
            Assert.NotEqual(ConnectionState.Connected,client.Status.State);
            // Advance until the retry delay has been registered and elapsed, but do not
            // advance the clock during the next login/Ping handshake.
            while(client.Status.State==ConnectionState.Reconnecting)
            {
                clock.Advance(TimeSpan.FromSeconds(1));
                await Task.Delay(10,stop.Token);
            }
            await recovered.Task.WaitAsync(stop.Token);
            while(client.Status.State!=ConnectionState.Connected) await Task.Delay(10,stop.Token);
            Assert.Equal(1,client.Status.Disconnects);
            Assert.NotNull(client.Status.LastFailureTime);
            Assert.Equal("Response timeout",client.Status.LastFailureReason);
        }
        finally { await stop.CancelAsync(); await run; try{await server;}catch(OperationCanceledException){} }
    }

    [Fact]
    public async Task AnonymousCallNotMistakenForDownstreamExtension()
    {
        var router=new CallRouter(new("5550100","100"));
        router.Handle(await Parse("Event: Newchannel\r\nUniqueid: a\r\nCallerIDNum: <unknown>"));
        Assert.Null(router.Handle(await Parse("Event: Newexten\r\nUniqueid: a\r\nContext: from-pstn\r\nExtension: 5550100\r\nPriority: 1")));
        var call=router.Handle(await Parse("Event: Dial\r\nSrcUniqueID: a\r\nDestUniqueID: b\r\nDestination: SIP/100-1\r\nCallerID: <unknown>"));
        Assert.NotNull(call); Assert.Empty(call.Caller);
        Assert.Null(router.Handle(await Parse("Event: Newcallerid\r\nUniqueid: b\r\nCallerID: 100")));
    }
    [Fact]
    public async Task MemoryLookupAndSafeLaunchArguments()
    {
        var person=new Contact("42","Example");
        var lookup=new InMemoryContactLookup(new Dictionary<string,Contact>{{"5550200",person}});
        Assert.Equal(person,await lookup.FindAsync("5550200",default));
        Assert.Null(await lookup.FindAsync("5550201",default));
        var launcher=new ContactLauncher(Environment.ProcessPath!,["--id","{id}"]);
        var start=launcher.Prepare(person);
        Assert.False(start.UseShellExecute);
        Assert.Equal(new[]{"--id","42"},start.ArgumentList);
        Assert.Throws<InvalidOperationException>(()=>launcher.Prepare(new Contact("42;bad","Example")));
    }
}
