using System.Net.Sockets;
using System.Net.Security;
using System.Security.Authentication;
using System.Threading.Channels;

namespace YaacidNext.Core;

public sealed record AmiOptions(string Host, int Port, string User, string Secret, bool Tls = true)
{
    public TimeSpan PingInterval { get; init; } = TimeSpan.FromSeconds(30);
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan RetryMin { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan RetryMax { get; init; } = TimeSpan.FromSeconds(60);
    public override string ToString() => "AMI options (redacted)";
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Host) || Port is < 1 or > 65535 ||
            string.IsNullOrWhiteSpace(User) || string.IsNullOrEmpty(Secret) ||
            User.IndexOfAny(['\r','\n','\0']) >= 0 || Secret.IndexOfAny(['\r','\n','\0']) >= 0 ||
            Timeout <= TimeSpan.Zero || PingInterval <= TimeSpan.Zero ||
            RetryMin <= TimeSpan.Zero || RetryMax < RetryMin)
            throw new ArgumentException("Invalid AMI configuration.");
    }
}
public sealed record AmiStatus(ConnectionState State, DateTimeOffset? LastPong, int Disconnects, string Message,
    DateTimeOffset? ConnectedSince=null, DateTimeOffset? LastFailureTime=null, string? LastFailureReason=null);

public sealed class AmiClient
{
    private readonly AmiOptions options;
    private readonly TimeProvider clock;
    private readonly Channel<AmiFrame> events = Channel.CreateBounded<AmiFrame>(new BoundedChannelOptions(4096)
    { SingleWriter = true, SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
    private AmiStatus status = new(ConnectionState.Disconnected,null,0,"Stopped");
    private int started;
    public AmiClient(AmiOptions options, TimeProvider? clock = null)
    {
        options.Validate(); this.options = options; this.clock = clock ?? TimeProvider.System;
    }
    public AmiStatus Status => Volatile.Read(ref status);
    public ChannelReader<AmiFrame> Events => events.Reader;
    private void Set(ConnectionState state, string message, DateTimeOffset? pong = null, bool failure = false)
    {
        var old = Status;
        var since=state==ConnectionState.Connected?(old.State==ConnectionState.Connected?old.ConnectedSince:pong):null;
        Volatile.Write(ref status,new AmiStatus(state,pong??old.LastPong,old.Disconnects+(failure?1:0),message,
            since,failure?clock.GetUtcNow():old.LastFailureTime,failure?message:old.LastFailureReason));
    }
    public async Task RunAsync(CancellationToken stop)
    {
        if (Interlocked.Exchange(ref started,1) != 0) throw new InvalidOperationException("Client already used.");
        double delay = options.RetryMin.TotalMilliseconds;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                bool healthy = false;
                try
                {
                    Set(ConnectionState.Connecting,"Connecting");
                    await SessionAsync(stop, () => { healthy = true; }).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
                catch (Exception ex) when (ex is IOException or SocketException or AuthenticationException or OperationCanceledException or TimeoutException)
                {
                    Set(ConnectionState.Reconnecting,ex is AuthenticationException ? "Authentication or TLS failed" : ex is OperationCanceledException or TimeoutException ? "Response timeout" : "Connection interrupted",failure:true);
                }
                if (healthy) delay = options.RetryMin.TotalMilliseconds;
                await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(options.RetryMax.TotalMilliseconds,delay*(1+Random.Shared.NextDouble()*0.1))),clock,stop).ConfigureAwait(false);
                delay = Math.Min(delay*2,options.RetryMax.TotalMilliseconds);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally { Set(ConnectionState.Disconnected,"Stopped"); events.Writer.TryComplete(); }
    }
    private async Task SessionAsync(CancellationToken stop, Action healthy)
    {
        using var tcp = new TcpClient();
        using var session = CancellationTokenSource.CreateLinkedTokenSource(stop);
        using var setupTimeout = new CancellationTokenSource(options.Timeout,clock);
        using var setup = CancellationTokenSource.CreateLinkedTokenSource(session.Token,setupTimeout.Token);
        await tcp.ConnectAsync(options.Host,options.Port,setup.Token).ConfigureAwait(false);
        tcp.Client.SetSocketOption(SocketOptionLevel.Socket,SocketOptionName.KeepAlive,true);
        using Stream stream = options.Tls ? new SslStream(tcp.GetStream(),false) : tcp.GetStream();
        if (stream is SslStream ssl)
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost=options.Host },setup.Token).ConfigureAwait(false);
        var reader = new AmiReader(stream);
        await reader.ReadBannerAsync(setup.Token).ConfigureAwait(false);
        Set(ConnectionState.Authenticating,"Authenticating");
        string login = Guid.NewGuid().ToString("N");
        await AmiReader.WriteAsync(stream,setup.Token,("Action","Login"),("Username",options.User),("Secret",options.Secret),("Events","call"),("ActionID",login)).ConfigureAwait(false);
        while (true)
        {
            var f = await reader.ReadAsync(setup.Token).ConfigureAwait(false);
            if (f["Response"].Length == 0 || (f["ActionID"].Length > 0 && f["ActionID"] != login)) continue;
            if (!f.Is("Response","Success")) throw new AuthenticationException("AMI login rejected.");
            break;
        }
        var pendingLock = new object();
        string? pendingId = null;
        TaskCompletionSource<bool>? pending = null;
        async Task ReadLoop()
        {
            while (true)
            {
                var f = await reader.ReadAsync(session.Token).ConfigureAwait(false);
                lock (pendingLock)
                {
                    if (pending != null && f["ActionID"] == pendingId &&
                        ((f.Is("Response","Success") && f.Is("Ping","Pong")) || f.Is("Response","Pong")))
                        pending.TrySetResult(true);
                }
                if (f["Event"].Length > 0 && !events.Writer.TryWrite(f))
                    throw new IOException("Event queue full.");
            }
        }
        async Task Heartbeat()
        {
            while (true)
            {
                string id = Guid.NewGuid().ToString("N");
                var reply = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                lock (pendingLock) { pendingId=id; pending=reply; }
                using var timeout = new CancellationTokenSource(options.Timeout,clock);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(session.Token,timeout.Token);
                await AmiReader.WriteAsync(stream,deadline.Token,("Action","Ping"),("ActionID",id)).ConfigureAwait(false);
                await reply.Task.WaitAsync(deadline.Token).ConfigureAwait(false);
                lock (pendingLock) { pending=null; pendingId=null; }
                healthy();
                Set(ConnectionState.Connected,"Connected",clock.GetUtcNow());
                await Task.Delay(options.PingInterval,clock,session.Token).ConfigureAwait(false);
            }
        }
        Task read = ReadLoop(), ping = Heartbeat();
        try { await (await Task.WhenAny(read,ping).ConfigureAwait(false)).ConfigureAwait(false); }
        finally
        {
            session.Cancel();
            tcp.Dispose();
            try { await Task.WhenAll(read,ping).ConfigureAwait(false); } catch { /* primary failure propagated */ }
        }
    }
}
