using System.Security;
using System.Text;

namespace FileScope.Core.Metadata;

public enum ZoneReadStatus { Missing, Read, Unreadable, TooLarge }

public sealed record ZoneField(string Section, string Key, string Value);

/// <summary>Reads the selected file's Zone.Identifier stream without opening its main data stream.</summary>
public sealed record ZoneIdentifier(ZoneReadStatus Status, IReadOnlyList<ZoneField> Fields)
{
    internal const int MaximumBytes = 1024 * 1024;
    private const string ZoneTransfer = "ZoneTransfer";
    private static readonly string[] KnownKeys =
        ["ReferrerUrl", "HostUrl", "ZoneId", "HostIpAddress", "LastWriterPackageFamilyName", "AppDefinedZoneId"];
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static ZoneIdentifier Read(string path, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows()) return new(ZoneReadStatus.Missing, []);

        try
        {
            using var stream = new FileStream(path + ":Zone.Identifier", FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var length = stream.Length;
            if (length > MaximumBytes) return new(ZoneReadStatus.TooLarge, []);

            // Read a bounded snapshot even if another application is updating the stream.
            var data = new byte[(int)length];
            stream.ReadExactly(data);
            if (stream.Length != length) return new(ZoneReadStatus.Unreadable, []);

            return Parse(data, token);
        }
        catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException
            || (ex.HResult & 0xffff) is 1 or 50 or 123) // Filesystem has no named streams.
        {
            return new(ZoneReadStatus.Missing, []);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or ArgumentException or NotSupportedException)
        {
            return new(ZoneReadStatus.Unreadable, []);
        }
    }

    internal static ZoneIdentifier Parse(byte[] data, CancellationToken token = default)
    {
        var text = Decode(data);
        if (text.Contains('\0')) return new(ZoneReadStatus.Unreadable, []);

        var fields = new List<(int Order, ZoneField Field)>();
        var section = ZoneTransfer;
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            token.ThrowIfCancellationRequested();
            line = line.Trim();
            if (line.Length == 0 || line[0] is ';' or '#') continue;
            if (line[0] == '[' && line[^1] == ']')
            {
                section = line[1..^1].Trim();
                continue;
            }

            var separator = line.IndexOf('=');
            if (separator <= 0) continue;
            var key = line[..separator].TrimEnd();
            var inZone = section.Equals(ZoneTransfer, StringComparison.OrdinalIgnoreCase);
            var order = inZone ? Array.FindIndex(KnownKeys, known => known.Equals(key, StringComparison.OrdinalIgnoreCase)) : -1;
            var field = new ZoneField(inZone ? ZoneTransfer : section, order < 0 ? key : KnownKeys[order], line[(separator + 1)..].TrimStart());
            fields.Add((order < 0 ? KnownKeys.Length : order, field));
        }

        // OrderBy is stable: repeated keys and additional fields retain their order within each priority.
        return new(ZoneReadStatus.Read, fields.OrderBy(item => item.Order).Select(item => item.Field).ToArray());
    }

    private static string Decode(byte[] data)
    {
        // Windows INI writers also emit UTF-16. A leading '[' identifies it even without a BOM.
        Encoding encoding = data switch
        {
            [(byte)'[', 0, ..] => Encoding.Unicode,
            [0, (byte)'[', ..] => Encoding.BigEndianUnicode,
            _ => StrictUtf8
        };
        using var reader = new StreamReader(new MemoryStream(data, writable: false), encoding, detectEncodingFromByteOrderMarks: true);
        try { return reader.ReadToEnd(); }
        catch (DecoderFallbackException)
        {
            // Older Windows writers use the system ANSI code page.
            return (CodePagesEncodingProvider.Instance.GetEncoding(0) ?? Encoding.Latin1).GetString(data);
        }
    }
}
