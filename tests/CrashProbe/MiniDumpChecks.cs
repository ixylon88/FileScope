using System.Globalization;
using System.IO;

namespace CrashProbe;

// MINIDUMP_THREAD and the stream directory have the same on-disk layout on x64 and ARM64.
internal static class MiniDumpChecks
{
    internal static void Verify(string path, uint reportedThread)
    {
        using var input = new BinaryReader(File.OpenRead(path));
        if (input.ReadUInt32() != 0x504D444D) throw new InvalidDataException("Missing MDMP signature.");
        _ = input.ReadUInt32(); // version
        var streams = input.ReadUInt32();
        var directory = input.ReadUInt32();
        RequireRange(input, directory, streams * 12L);

        var found = false;
        for (var index = 0u; index < streams; index++)
        {
            input.BaseStream.Position = directory + index * 12L;
            var type = input.ReadUInt32();
            var size = input.ReadUInt32();
            var offset = input.ReadUInt32();
            if (type == 3) // ThreadListStream
            {
                RequireRange(input, offset, size);
                input.BaseStream.Position = offset;
                var count = input.ReadUInt32();
                if (4 + count * 48L > size) throw new InvalidDataException("Truncated thread list.");
                for (var n = 0u; n < count; n++)
                {
                    var entry = offset + 4L + n * 48L;
                    input.BaseStream.Position = entry;
                    if (input.ReadUInt32() != reportedThread) continue;
                    input.BaseStream.Position = entry + 32; // stack memory location, followed by thread context location
                    var stackBytes = input.ReadUInt32();
                    var stack = input.ReadUInt32();
                    var contextBytes = input.ReadUInt32();
                    var context = input.ReadUInt32();
                    ReadRange(input, stack, stackBytes);
                    ReadRange(input, context, contextBytes);
                    Console.WriteLine(FormattableString.Invariant($"Minidump thread {reportedThread} (0x{reportedThread:X}): {stackBytes} stack bytes, {contextBytes} context bytes read."));
                    found = true;
                    break;
                }
            }
            else if (type == 6) // ExceptionStream is optional when the runtime supplied no native exception context.
            {
                RequireRange(input, offset, size);
                input.BaseStream.Position = offset;
                if (size < 4 || input.ReadUInt32() != reportedThread) throw new InvalidDataException("Exception stream points to a different thread.");
            }
        }
        if (!found) throw new InvalidDataException($"Reported thread {reportedThread} is missing from the dump.");
    }

    internal static uint ReportedThread(string report, int pid)
    {
        var prefix = FormattableString.Invariant($"PID {pid}, thread ");
        var line = File.ReadLines(report).Single(text => text.StartsWith(prefix, StringComparison.Ordinal));
        return uint.Parse(line.AsSpan(prefix.Length), CultureInfo.InvariantCulture);
    }

    private static void ReadRange(BinaryReader input, uint offset, uint size)
    {
        RequireRange(input, offset, size);
        input.BaseStream.Position = offset;
        Span<byte> buffer = stackalloc byte[4096];
        for (long remaining = size; remaining > 0; remaining -= buffer.Length)
        {
            input.BaseStream.ReadExactly(buffer[..(int)Math.Min(remaining, buffer.Length)]);
        }
    }

    private static void RequireRange(BinaryReader input, uint offset, long size)
    {
        if (offset < 32 || size <= 0 || offset + size > input.BaseStream.Length) throw new InvalidDataException("Invalid minidump stream location.");
    }
}
