namespace YaacidNext.Core;

public sealed record IncomingCall(string Id,string Caller,string Target,DateTimeOffset Time);
public sealed record RoutingOptions(string Did, string Extension = "", bool IncludeInternal = false, string[]? DestinationPrefixes = null, bool IncludeGroup = false);

// Single consumer only. Correlate legacy Dial source/destination IDs and modern Linkedid.
public sealed class CallRouter(RoutingOptions options, TimeProvider? clock = null)
{
    private sealed class Entry { public string Caller=""; public string Target=""; public bool Sent; public bool External; public DateTimeOffset Updated; }
    private readonly Dictionary<string,Entry> calls = new(StringComparer.Ordinal);
    private readonly Dictionary<string,string> aliases = new(StringComparer.Ordinal);
    private readonly TimeProvider time = clock ?? TimeProvider.System;
    private DateTimeOffset nextCleanup = DateTimeOffset.MinValue;
    private static bool ValidId(string value) => value.Length is > 0 and <= 128;
    private static bool ValidCaller(string value) => value.Length is > 0 and <= 64 && value.Any(char.IsAsciiDigit) && value.All(c=>char.IsAsciiDigit(c)||c is '+' or ' ' or '-' or '(' or ')');
    private string Root(string id) => aliases.GetValueOrDefault(id,id);
    public IncomingCall? Handle(AmiFrame f)
    {
        var now = time.GetUtcNow();
        if (now>=nextCleanup)
        {
            foreach (string key in calls.Where(x=>now-x.Value.Updated>TimeSpan.FromMinutes(10)).Select(x=>x.Key).ToArray()) calls.Remove(key);
            foreach (string key in aliases.Where(x=>!calls.ContainsKey(x.Value)).Select(x=>x.Key).ToArray()) aliases.Remove(key);
            nextCleanup=now.AddSeconds(30);
        }
        bool dial=f.Is("Event","Dial")||f.Is("Event","DialBegin");
        string source=f["Uniqueid"]; if(source.Length==0) source=f["SrcUniqueID"];
        string linked=f["Linkedid"];
        string id=ValidId(linked)?Root(linked):Root(source);
        if (!ValidId(id)) return null;
        if (!calls.TryGetValue(id,out var entry))
        {
            if(calls.Count>=8192) return null;
            calls[id]=entry=new Entry();
        }
        if (dial)
        {
            string destId=f["DestUniqueid"];
            if(ValidId(destId) && destId!=id && aliases.Count<32768)
                aliases.TryAdd(destId,id);
        }
        entry.Updated=now;
        if (source==id && (f.Is("Event","Newchannel") || f.Is("Event","Newstate") || f.Is("Event","Newcallerid") || dial))
        {
            string caller=f["CallerIDNum"];
            if (caller.Length==0) caller=f["CallerID"];
            if (entry.Caller.Length==0 && ValidCaller(caller)) entry.Caller=caller;
        }
        if (f.Is("Event","Newexten"))
        {
            string ext=f["Extension"];
            if (ext.Length==0) ext=f["Exten"];
            // Do not let a downstream leg overwrite the initial public DID.
            if (!entry.External && f.Is("Context","from-pstn") && f.Is("Priority","1")) { entry.External=true; entry.Target=ext; }
            else if (!entry.External && options.IncludeInternal && (f.Is("Context","ext-local")||f.Is("Context","from-internal")) && f.Is("Priority","1") && ext==options.Extension)
                entry.Target=ext;
        }
        bool match = entry.External ? entry.Target==options.Did :
            options.IncludeInternal && entry.Target.Length>0 && entry.Target==options.Extension;
        if (!match && options.IncludeGroup && dial)
        {
            string dest=f["Destination"]; if (dest.Length==0) dest=f["DestChannel"];
            if (options.DestinationPrefixes?.Any(p=>p.Length>0 && dest.StartsWith(p,StringComparison.OrdinalIgnoreCase))==true)
            { match=true; if(entry.Target.Length==0) entry.Target=options.Extension; }
        }
        if (!match || entry.Sent) return null;
        // A missing caller ID must not suppress the call entirely; wait for dialing
        // or a ringing/hangup event so late caller identification can still arrive.
        if(entry.Caller.Length==0 && !(dial || f.Is("Event","Hangup") ||
            (f.Is("Event","Newstate") && (f.Is("State","Ringing") || f.Is("ChannelStateDesc","Ringing"))))) return null;
        entry.Sent=true;
        return new IncomingCall(id,entry.Caller,entry.Target,now);
    }
}
