namespace YaacidNext.Core;

public sealed record IncomingCall(string Id,string Caller,string Target,DateTimeOffset Time);
public sealed record RoutingOptions(string Did, string Extension = "", bool IncludeInternal = false, string[]? DestinationPrefixes = null, bool IncludeGroup = false);
public sealed class CallRouter(RoutingOptions options, TimeProvider? clock = null)
{
    private sealed class Entry { public string Caller=""; public string Target=""; public bool Sent; public bool External; public DateTimeOffset Updated; }
    private readonly Dictionary<string,Entry> calls = new(StringComparer.Ordinal);
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private static bool ValidCaller(string value) => value.Length is > 0 and <= 64 && value.Any(char.IsAsciiDigit) && value.All(c=>char.IsAsciiDigit(c)||c is '+' or ' ' or '-' or '(' or ')');
    public IncomingCall? Handle(AmiFrame f)
    {
        var now = time.GetUtcNow();
        if (calls.Count > 8192) calls.Clear();
        foreach (string key in calls.Where(x=>now-x.Value.Updated>TimeSpan.FromMinutes(10)).Select(x=>x.Key).ToArray()) calls.Remove(key);
        string id = f["Linkedid"];
        if (id.Length==0) id=f["Uniqueid"];
        if (id.Length==0) id=f["SrcUniqueID"];
        if (id.Length==0 || id.Length>128) return null;
        if (!calls.TryGetValue(id,out var entry)) calls[id]=entry=new Entry();
        entry.Updated=now;
        if (f.Is("Event","Newchannel") || f.Is("Event","Newstate") || f.Is("Event","Newcallerid") || f.Is("Event","Dial") || f.Is("Event","DialBegin"))
        {
            string caller=f["CallerIDNum"];
            if (caller.Length==0) caller=f["CallerID"];
            if (entry.Caller.Length==0 && ValidCaller(caller)) entry.Caller=caller;
        }
        if (f.Is("Event","Newexten"))
        {
            string ext=f["Extension"];
            if (ext.Length==0) ext=f["Exten"];
            if (f.Is("Context","from-pstn") && f.Is("Priority","1")) { entry.External=true; entry.Target=ext; }
            else if (!entry.External && options.IncludeInternal && f.Is("Context","ext-local") && f.Is("Priority","1") && ext==options.Extension)
                entry.Target=ext;
        }
        bool match = entry.External ? entry.Target==options.Did :
            options.IncludeInternal && entry.Target.Length>0 && entry.Target==options.Extension;
        if (!match && !entry.External && entry.Target.Length==0 && (f.Is("Event","Dial")||f.Is("Event","DialBegin")))
        {
            string dest=f["Destination"]; if (dest.Length==0) dest=f["DestChannel"];
            if (options.IncludeGroup && options.DestinationPrefixes?.Any(p=>p.Length>0 && dest.StartsWith(p,StringComparison.OrdinalIgnoreCase))==true)
            { match=true; entry.Target=options.Extension; }
        }
        if (!match || entry.Sent || entry.Caller.Length==0) return null;
        entry.Sent=true;
        return new IncomingCall(id,entry.Caller,entry.Target,now);
    }
}
