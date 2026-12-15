using System.Data;
using ConnectionState = YaacidNext.Core.ConnectionState;
using System.Net;
using System.Net.Sockets;
using System.Text;
using YaacidNext.Core;

static void Check(bool condition,string name)
{
    if(!condition) throw new InvalidOperationException(name);
    Console.WriteLine("PASS "+name);
}
static async Task<AmiFrame> Frame(string value)
{
    using var memory=new MemoryStream(Encoding.UTF8.GetBytes(value+"\r\n\r\n"));
    return await new AmiReader(memory).ReadAsync(CancellationToken.None);
}
var router=new CallRouter(new("5550100","100"));
Check(router.Handle(await Frame("Event: Newchannel\r\nUniqueid: a\r\nCallerIDNum: 5550200"))==null,"caller alone");
var first=await routerEvent("a","5550100");
Check(first?.Caller=="5550200","own DID");
Check(await routerEvent("a","5550100")==null,"dedup");
router.Handle(await Frame("Event: Newchannel\r\nUniqueid: b\r\nCallerIDNum: 5550200"));
Check(await routerEvent("b","5550101")==null,"other DID");
router.Handle(await Frame("Event: Newchannel\r\nUniqueid: c\r\nCallerIDNum: 5550201"));
Check((await routerEvent("c","5550100"))?.Caller=="5550201","second call");
async Task<IncomingCall?> routerEvent(string id,string did)=>router.Handle(await Frame($"Event: Newexten\r\nUniqueid: {id}\r\nContext: from-pstn\r\nExtension: {did}\r\nPriority: 1"));
// Forwarding is downstream of the DID and cannot change the notification.
Check(router.Handle(await Frame("Event: Dial\r\nSrcUniqueID: a\r\nDestUniqueID: a-child\r\nDestination: Local/forward-1\r\nCallerID: 5550200"))==null,"forwarded leg deduplicated");
Check(router.Handle(await Frame("Event: Newexten\r\nUniqueid: a-child\r\nContext: from-pstn\r\nExtension: 5550101\r\nPriority: 1"))==null,"downstream DID cannot override");
Check(router.Handle(await Frame("Event: Dial\r\nSrcUniqueID: b\r\nDestUniqueID: b-child\r\nDestination: SIP/100-1\r\nCallerID: 5550200"))==null,"colleague's group route ignored by default");
var optIn=new CallRouter(new("5550100","100",false,["SIP/100-"],true));
Check(optIn.Handle(await Frame("Event: Dial\r\nSrcUniqueID: x\r\nDestination: SIP/100-1\r\nCallerID: 5550200"))!=null,"explicit group prefix");
using(var memory=new MemoryStream(Encoding.UTF8.GetBytes("Asterisk Call Manager/1.0\r\nResponse: Success\r\nActionID: test\r\n\r\n")))
{
    var parser=new AmiReader(memory); await parser.ReadBannerAsync(default);
    Check((await parser.ReadAsync(default))["ActionID"]=="test","banner and frame");
}
try { using var memory=new MemoryStream(); await AmiReader.WriteAsync(memory,default,("Secret","bad\r\nAction: Command")); throw new Exception("injection accepted"); }
catch(ArgumentException) { Console.WriteLine("PASS injection rejected"); }
// Generic configurable result mapping with synthetic records.
var table=new DataTable();
table.Columns.Add("Count",typeof(int)); table.Columns.Add("Id",typeof(int)); table.Columns.Add("Last",typeof(string)); table.Columns.Add("First",typeof(string)); table.Columns.Add("OrgId",typeof(int)); table.Columns.Add("Org",typeof(string));
table.Rows.Add(1,42,"Example","Alex",7,"Sample Co");
table.Rows.Add(2,42,"Example","Alex",7,"Sample Co");
table.Rows.Add(0,0,"","",0,"");
var mapping=new ResultMapping("Id","Last","First","Count",1,"OrgId","Org");
using(var rows=table.CreateDataReader())
{
    Check(rows.Read() && mapping.Map(rows)==new Contact("42","Example Alex"),"person mapping");
    Check(rows.Read() && mapping.Map(rows)==new Contact("7","Sample Co",ContactKind.Organization),"organization mapping");
    Check(rows.Read() && mapping.Map(rows)==null,"no matches do not launch");
}
using var listener=new TcpListener(IPAddress.Loopback,0);
listener.Start();
int port=((IPEndPoint)listener.LocalEndpoint).Port;
using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(20));
async Task Simulate()
{
    for(int attempt=0;attempt<2;attempt++)
    {
        using var peer=await listener.AcceptTcpClientAsync(stop.Token);
        using var net=peer.GetStream();
        await net.WriteAsync(Encoding.UTF8.GetBytes("Asterisk Call Manager/1.0\r\n"),stop.Token);
        var reader=new AmiReader(net); var login=await reader.ReadAsync(stop.Token);
        await AmiReader.WriteAsync(net,stop.Token,("Response","Success"),("ActionID",login["ActionID"]));
        var ping=await reader.ReadAsync(stop.Token);
        if(attempt==0)
            await AmiReader.WriteAsync(net,stop.Token,("Response","Success"),("Ping","Pong"),("ActionID",ping["ActionID"]));
        else
            await AmiReader.WriteAsync(net,stop.Token,("Response","Pong"),("ActionID",ping["ActionID"]));
        if(attempt==0)
        {
            // Receive next Ping, deliberately never answer. Client must close.
            await reader.ReadAsync(stop.Token);
            try { await reader.ReadAsync(stop.Token); } catch(EndOfStreamException) {}
        }
        else await Task.Delay(Timeout.Infinite,stop.Token);
    }
}
var server=Simulate();
var client=new AmiClient(new("127.0.0.1",port,"synthetic","synthetic",false)
{
    PingInterval=TimeSpan.FromMilliseconds(100),Timeout=TimeSpan.FromMilliseconds(300),
    RetryMin=TimeSpan.FromMilliseconds(100),RetryMax=TimeSpan.FromMilliseconds(200)
});
var run=client.RunAsync(stop.Token);
try
{
    while(client.Status.Disconnects<1 || client.Status.State!=ConnectionState.Connected)
        await Task.Delay(20,stop.Token);
    Check(client.Status.LastPong.HasValue,"blackhole detected and recovered");
}
finally { await stop.CancelAsync(); await run; try { await server; } catch(OperationCanceledException) {} }
Check(client.Status.State==ConnectionState.Disconnected,"shutdown");
