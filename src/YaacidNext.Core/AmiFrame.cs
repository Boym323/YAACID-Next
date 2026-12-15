using System.Text;

namespace YaacidNext.Core;

public sealed class AmiFrame
{
    private readonly Dictionary<string,string> fields = new(StringComparer.OrdinalIgnoreCase);
    public string this[string key] => fields.GetValueOrDefault(key, "");
    internal void Add(string line)
    {
        int i = line.IndexOf(':');
        if (i <= 0) throw new InvalidDataException("Malformed AMI field.");
        fields.TryAdd(line[..i].Trim(), line[(i+1)..].Trim());
    }
    public bool Is(string key, string value) => string.Equals(this[key], value, StringComparison.OrdinalIgnoreCase);
}

public sealed class AmiReader(Stream stream)
{
    private readonly byte[] buffer = new byte[4096];
    private int pos, count;
    private async Task<string> LineAsync(CancellationToken ct)
    {
        using var line = new MemoryStream();
        while (true)
        {
            if (pos == count)
            {
                count = await stream.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
                pos = 0;
                if (count == 0) throw new EndOfStreamException();
            }
            byte b = buffer[pos++];
            if (b == 10) return Encoding.UTF8.GetString(line.ToArray()).TrimEnd('\r');
            if (line.Length >= 8192) throw new InvalidDataException("AMI line too large.");
            line.WriteByte(b);
        }
    }
    public async Task ReadBannerAsync(CancellationToken ct)
    {
        if (!(await LineAsync(ct).ConfigureAwait(false)).StartsWith("Asterisk Call Manager/", StringComparison.Ordinal))
            throw new InvalidDataException("Unexpected AMI banner.");
    }
    public async Task<AmiFrame> ReadAsync(CancellationToken ct)
    {
        var frame = new AmiFrame();
        int length = 0, lines = 0;
        while (true)
        {
            string line = await LineAsync(ct).ConfigureAwait(false);
            if (line.Length == 0)
            {
                if (lines > 0) return frame;
                continue;
            }
            length += line.Length;
            if (++lines > 256 || length > 65536) throw new InvalidDataException("AMI frame too large.");
            frame.Add(line);
        }
    }
    public static async Task WriteAsync(Stream stream, CancellationToken ct, params (string Key,string Value)[] fields)
    {
        var text = new StringBuilder();
        foreach (var (key,value) in fields)
        {
            if (key.IndexOfAny(['\r','\n',':']) >= 0 || value.IndexOfAny(['\r','\n','\0']) >= 0)
                throw new ArgumentException("Invalid AMI field.");
            text.Append(key).Append(": ").Append(value).Append("\r\n");
        }
        text.Append("\r\n");
        await stream.WriteAsync(Encoding.UTF8.GetBytes(text.ToString()).AsMemory(), ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }
}
