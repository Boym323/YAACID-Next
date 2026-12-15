using System.Threading.Channels;

namespace YaacidNext.Core;

public sealed class CallPipeline(CallRouter router,IContactLookup lookup,
    Action<IncomingCall> onCall,Action<IncomingCall,Contact?> onLookup,Action onFailure,
    int capacity=128,TimeSpan? lookupTimeout=null)
{
    public async Task RunAsync(ChannelReader<AmiFrame> frames,CancellationToken ct)
    {
        var queue=Channel.CreateBounded<IncomingCall>(new BoundedChannelOptions(capacity)
        {SingleReader=true,SingleWriter=true,FullMode=BoundedChannelFullMode.Wait});
        async Task Route()
        {
            try
            {
                await foreach(var frame in frames.ReadAllAsync(ct).ConfigureAwait(false))
                {
                    if(router.Handle(frame) is not { } call) continue;
                    onCall(call);
                    if(call.Caller.Length==0) continue;
                    if(!queue.Writer.TryWrite(call)) onFailure();
                }
            }
            finally { queue.Writer.TryComplete(); }
        }
        async Task Lookup()
        {
            await foreach(var call in queue.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                try
                {
                    using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(lookupTimeout??TimeSpan.FromSeconds(8));
                    var contact=await lookup.FindAsync(call.Caller,timeout.Token).ConfigureAwait(false);
                    if(!ct.IsCancellationRequested && !timeout.IsCancellationRequested) onLookup(call,contact);
                    else if(!ct.IsCancellationRequested) onFailure();
                }
                catch when(!ct.IsCancellationRequested) { onFailure(); }
            }
        }
        await Task.WhenAll(Route(),Lookup()).ConfigureAwait(false);
    }
}
