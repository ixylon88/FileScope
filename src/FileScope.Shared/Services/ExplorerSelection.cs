using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows.Threading;

namespace FileScope.Shared.Services;

/// <summary>Accepts one Explorer invocation as a whole selection, outside the Explorer process.</summary>
[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public sealed partial class ExplorerSelection : IExplorerClassFactory, IExplorerDropTarget
{
    public const string Argument = "--explorer-selection";
    private readonly TaskCompletionSource<string[]> _paths = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private ExplorerSelection() { }

    // The COM service may append -Embedding to the registered LocalServer32 command.
    public static bool IsRequested(string[] args) => args.Length > 0 && args[0] == Argument;

    public static Task<string[]> ReceiveAsync(Guid classId) => ReceiveAsync(classId, null);

    internal static Task<string[]> ReceiveAsync(Guid classId, Action? registered)
    {
        var completed = new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            _ = dispatcher.InvokeAsync(() => { _ = ReceiveAndStopAsync(dispatcher); });
            Dispatcher.Run();
        })
        { IsBackground = true, Name = "Explorer selection" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completed.Task;

        async Task ReceiveAndStopAsync(Dispatcher dispatcher)
        {
            try { completed.SetResult(await ReceiveOnStaAsync(classId, registered).ConfigureAwait(true)); }
            catch (Exception ex) { completed.SetException(ex); }
            finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
        }
    }

    // OLE registration, IDataObject calls and cleanup share a pumping STA outside the main window.
    private static async Task<string[]> ReceiveOnStaAsync(Guid classId, Action? registered)
    {
        var receiver = new ExplorerSelection();
        uint cookie = 0;
        Marshal.ThrowExceptionForHR(OleInitialize(0));
        try
        {
            var factory = Marshal.GetComInterfaceForObject(receiver, typeof(IExplorerClassFactory));
            try
            {
                // CLSCTX_LOCAL_SERVER, REGCLS_SINGLEUSE. Simultaneous selections get independent windows.
                Marshal.ThrowExceptionForHR(CoRegisterClassObject(in classId, factory, 4, 0, out cookie));
            }
            finally { Marshal.Release(factory); }

            registered?.Invoke();
            return await receiver._paths.Task.WaitAsync(TimeSpan.FromSeconds(60)).ConfigureAwait(true);
        }
        finally
        {
            if (cookie != 0) _ = CoRevokeClassObject(cookie);
            OleUninitialize();
        }
    }

    int IExplorerClassFactory.CreateInstance(nint outer, in Guid iid, out nint result)
    {
        result = 0;
        if (outer != 0) return unchecked((int)0x80040110); // CLASS_E_NOAGGREGATION
        var target = Marshal.GetComInterfaceForObject(this, typeof(IExplorerDropTarget));
        try { return Marshal.QueryInterface(target, in iid, out result); }
        finally { Marshal.Release(target); }
    }

    int IExplorerClassFactory.LockServer(bool locked) => 0;

    int IExplorerDropTarget.DragEnter(IDataObject data, uint keys, long point, ref uint effect)
    {
        var format = FileDropFormat();
        effect = data.QueryGetData(ref format) == 0 ? effect & 1u : 0;
        return 0;
    }

    int IExplorerDropTarget.DragOver(uint keys, long point, ref uint effect) { effect &= 1; return 0; }
    int IExplorerDropTarget.DragLeave() => 0;

    int IExplorerDropTarget.Drop(IDataObject data, uint keys, long point, ref uint effect)
    {
        effect &= 1; // Inspection never requests a shell move.
        try
        {
            var format = FileDropFormat();
            data.GetData(ref format, out var medium);
            try { _paths.TrySetResult(ReadPaths(medium)); }
            finally { ReleaseStgMedium(ref medium); }
            return 0;
        }
        catch (Exception ex) when (ex is COMException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            effect = 0;
            _paths.TrySetException(ex);
            return ex.HResult;
        }
    }

    private static FORMATETC FileDropFormat() =>
        new() { cfFormat = 15, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = TYMED.TYMED_HGLOBAL };

    private static unsafe string[] ReadPaths(STGMEDIUM medium)
    {
        if (medium.tymed != TYMED.TYMED_HGLOBAL || medium.unionmember == 0) throw new InvalidDataException();
        var drop = medium.unionmember;
        var count = DragQueryFile(drop, uint.MaxValue, null, 0);
        if (count == 0) throw new InvalidDataException();
        var paths = new string[count];
        for (uint i = 0; i < count; i++)
        {
            var length = DragQueryFile(drop, i, null, 0);
            if (length == 0) throw new InvalidDataException();
            var buffer = new char[length + 1];
            fixed (char* name = buffer)
            {
                if (DragQueryFile(drop, i, name, (uint)buffer.Length) != length) throw new InvalidDataException();
                paths[i] = new string(name, 0, (int)length);
            }
            if (!Path.IsPathFullyQualified(paths[i])) throw new InvalidDataException();
        }
        return paths;
    }

    [LibraryImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int OleInitialize(nint reserved);
    [LibraryImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial void OleUninitialize();
    [LibraryImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CoRegisterClassObject(in Guid clsid, nint factory, uint context, uint flags, out uint cookie);
    [LibraryImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CoRevokeClassObject(uint cookie);
    [LibraryImport("shell32.dll", EntryPoint = "DragQueryFileW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static unsafe partial uint DragQueryFile(nint drop, uint index, char* path, uint capacity);
#pragma warning disable SYSLIB1054 // STGMEDIUM includes the releasing IUnknown and needs runtime COM marshalling.
    [DllImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void ReleaseStgMedium(ref STGMEDIUM medium);
#pragma warning restore SYSLIB1054
}

#pragma warning disable SYSLIB1096 // The Windows shell and WPF use the runtime COM marshaller for ComTypes.IDataObject.
[ComImport, ComVisible(true), Guid("00000001-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IExplorerClassFactory
{
    [PreserveSig] int CreateInstance(nint outer, in Guid iid, out nint result);
    [PreserveSig] int LockServer([MarshalAs(UnmanagedType.Bool)] bool locked);
}

[ComImport, ComVisible(true), Guid("00000122-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IExplorerDropTarget
{
    [PreserveSig] int DragEnter([MarshalAs(UnmanagedType.Interface)] IDataObject data, uint keys, long point, ref uint effect);
    [PreserveSig] int DragOver(uint keys, long point, ref uint effect);
    [PreserveSig] int DragLeave();
    [PreserveSig] int Drop([MarshalAs(UnmanagedType.Interface)] IDataObject data, uint keys, long point, ref uint effect);
}
#pragma warning restore SYSLIB1096
