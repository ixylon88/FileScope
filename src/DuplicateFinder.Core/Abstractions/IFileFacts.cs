using DuplicateFinder.Core.Models;

namespace DuplicateFinder.Core.Abstractions;

internal interface IFileFacts
{
    IEnumerable<ListedEntry> ListDirectory(string directory);
    FileStamp ReadMetadata(string path);
    FileStamp Read(FileStream file);
    IReadOnlyList<NamedStream> Streams(FileStream file);
}
