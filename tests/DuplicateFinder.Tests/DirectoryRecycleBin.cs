using DuplicateFinder.Core.Abstractions;

namespace DuplicateFinder.Tests;

/// <summary>Moves files inside the test directory at the same handoff where Windows would recycle them.</summary>
internal sealed class DirectoryRecycleBin(string directory, Action<string, string> move) : IRecycleBin
{
    public void Recycle(string path, Action validate)
    {
        validate();
        move(path, System.IO.Path.Combine(directory, System.IO.Path.GetFileName(path)));
    }
}
