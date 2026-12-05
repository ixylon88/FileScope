using System.IO.Pipes;
using System.Text.Json;

namespace FileScope.Shared.Infrastructure;

/// <summary>Transfers one selection to a new FileScope instance without putting file paths on its command line.</summary>
public static class FileSelectionTransfer
{
    public const string Argument = "--duplicatefinder-selection";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private const PipeOptions Options = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;

    public static async Task SendAsync(string[] paths, Action<Guid> startFileScope)
    {
        var id = Guid.NewGuid();
        using var pipe = new NamedPipeServerStream(PipeName(id), PipeDirection.Out, 1, PipeTransmissionMode.Byte, Options);
        startFileScope(id);

        using var deadline = new CancellationTokenSource(Timeout);
        try
        {
            await pipe.WaitForConnectionAsync(deadline.Token).ConfigureAwait(false);
            await JsonSerializer.SerializeAsync(pipe, paths, cancellationToken: deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested) { throw new TimeoutException(); }
    }

    public static async Task<string[]> ReceiveAsync(Guid id)
    {
        using var pipe = new NamedPipeClientStream(".", PipeName(id), PipeDirection.In, Options);
        using var deadline = new CancellationTokenSource(Timeout);
        await pipe.ConnectAsync(deadline.Token).ConfigureAwait(false);
        return await JsonSerializer.DeserializeAsync<string[]>(pipe, cancellationToken: deadline.Token).ConfigureAwait(false)
            ?? throw new InvalidDataException();
    }

    private static string PipeName(Guid id) => $"FileScope.Selection.{id:N}";
}
