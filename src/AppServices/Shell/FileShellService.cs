using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows;
using System.Windows.Interop;

namespace FileScope.AppServices;

/// <summary>Windows Shell actions requested explicitly from the result menu.</summary>
public sealed partial class FileShellService : IFileShellService
{
    /// <inheritdoc/>
    public Task<bool> TryOpenAsync(string fullPath, bool chooseApplication) =>
        WithOwnerAsync(fullPath, owner => chooseApplication ? OpenWith(owner, fullPath) : OpenDefault(fullPath));

    private static bool OpenDefault(string fullPath)
    {
        try
        {
            // An existing application can accept the file without creating a process.
            using var process = Process.Start(new ProcessStartInfo(fullPath) { UseShellExecute = true });
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return true; } // ERROR_CANCELLED
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException or SecurityException)
        {
            return false;
        }
    }

    private static unsafe bool OpenWith(IntPtr owner, string fullPath)
    {
        // Windows borrows this UTF-16 path for the duration of the modal chooser.
        fixed (char* file = fullPath)
        {
            var info = new Native.OpenAsInfo { File = (IntPtr)file, Class = IntPtr.Zero, Flags = 0x4 }; // OAIF_EXEC
            return AcceptedOpenWithResult(Native.SHOpenWithDialog(owner, in info));
        }
    }

    internal static bool AcceptedOpenWithResult(int result)
    {
        const int cancelled = unchecked((int)0x800704C7); // HRESULT_FROM_WIN32(ERROR_CANCELLED)
        return result is >= 0 or cancelled;
    }

    /// <inheritdoc/>
    public bool TryCopyText(string text)
    {
        try { Clipboard.SetText(text); return true; }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException or SecurityException) { return false; }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The WPF dispatcher owns this UI operation. The main window's HWND is
    /// borrowed for dialog ownership; this service neither creates nor closes it.
    /// Windows chooses the default property page and may read the target file.
    /// </remarks>
    public Task<bool> TryShowPropertiesAsync(string fullPath) =>
        WithOwnerAsync(fullPath, owner => Native.SHObjectProperties(owner, 0x2, fullPath, null));

    private static async Task<bool> WithOwnerAsync(string fullPath, Func<IntPtr, bool> invoke)
    {
        // File checks can block on network paths. Shell dialogs need the owning STA.
        var app = Application.Current;
        if (!await Task.Run(() => IsExistingFile(fullPath)).ConfigureAwait(false)) return false;
        return await app.Dispatcher.InvokeAsync(() =>
        {
            var owner = app.MainWindow;
            if (owner is not { IsVisible: true }) return false;
            return invoke(new WindowInteropHelper(owner).Handle);
        }).Task.ConfigureAwait(false);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The delegate contains no await: COM initialization, path resolution,
    /// selection and cleanup all run on the same worker thread. A negative
    /// HRESULT becomes false; these imports do not use a GetLastError contract.
    /// Shell requests are separate from the analysis stream and may access files.
    /// </remarks>
    public Task<bool> TryShowInExplorerAsync(string fullPath) => Task.Run(() =>
    {
        // Parsing shell paths (especially network paths) can block. Keep both
        // parsing and selection off the dispatcher, on one initialized COM thread.
        if (!IsExistingFile(fullPath)) return false;
        var initialized = Native.CoInitializeEx(IntPtr.Zero, 0); // COINIT_MULTITHREADED
        // Unlike the metadata type lookup, this worker requires successful MTA
        // initialization. RPC_E_CHANGED_MODE also aborts without CoUninitialize.
        if (initialized < 0) return false;
        var item = IntPtr.Zero;
        try
        {
            if (Native.SHParseDisplayName(fullPath, IntPtr.Zero, out item, 0, IntPtr.Zero) < 0
                || item == IntPtr.Zero)
            {
                return false;
            }
            // With cidl == 0 the PIDL identifies the FILE, not its folder.
            // Windows opens its parent and selects this exact item. No command
            // line quoting, /select parsing or file-association execution is involved.
            return Native.SHOpenFolderAndSelectItems(item, 0, IntPtr.Zero, 0) >= 0;
        }
        finally
        {
            // The PIDL belongs to the caller and uses the COM task allocator.
            // Free it after use, including later Shell failures; zero is allowed.
            Marshal.FreeCoTaskMem(item);
            Native.CoUninitialize(); // Balance S_OK and S_FALSE on this same thread.
        }
    });

    private static bool IsExistingFile(string fullPath) =>
        !string.IsNullOrWhiteSpace(fullPath) && Path.IsPathFullyQualified(fullPath) && File.Exists(fullPath);

    /// <summary>Windows Shell ABI declarations; only system DLLs are resolved.</summary>
    /// <remarks>BOOL/DWORD/HRESULT are 32-bit values; HWND and PIDL remain pointer-sized on x64 and ARM64.</remarks>
    private static partial class Native
    {
        /// <summary>OPENASINFO with two borrowed UTF-16 pointers and 32-bit OPEN_AS_INFO_FLAGS.</summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct OpenAsInfo
        {
            internal IntPtr File;
            internal IntPtr Class;
            internal uint Flags;
        }

        /// <summary>Asks Windows to choose an application for one file and returns an HRESULT.</summary>
        /// <param name="owner">Borrowed HWND of the main window.</param>
        /// <param name="info">Borrowed OPENASINFO. A null class uses the file extension.</param>
        /// <returns>S_OK on success or an HRESULT indicating cancellation or failure.</returns>
        /// <seealso href="https://learn.microsoft.com/en-us/windows/win32/api/shlobj_core/nf-shlobj_core-shopenwithdialog"/>
        [LibraryImport("shell32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static partial int SHOpenWithDialog(IntPtr owner, in OpenAsInfo info);

        /// <summary>Invokes a Shell object's Properties command.</summary>
        /// <param name="owner">Borrowed parent HWND, or zero for no owner.</param>
        /// <param name="objectType">SHOP_FILEPATH (0x2) makes name a fully qualified file path.</param>
        /// <param name="name">UTF-16 object name containing the file path.</param>
        /// <param name="page">Initial property-page name; null selects the default page.</param>
        /// <returns>Native BOOL: nonzero means the command was invoked successfully.</returns>
        /// <remarks>The return is marshalled as a 32-bit Windows BOOL, not an HRESULT.</remarks>
        /// <seealso href="https://learn.microsoft.com/en-us/windows/win32/api/shlobj_core/nf-shlobj_core-shobjectproperties"/>
        [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool SHObjectProperties(IntPtr owner, uint objectType, string name, string? page);

        /// <summary>Resolves a Shell display name to an absolute item identifier list (PIDL).</summary>
        /// <param name="name">Fully qualified UTF-16 file path to resolve.</param>
        /// <param name="bindContext">Optional IBindCtx pointer; zero uses the default parsing context.</param>
        /// <param name="item">Receives the PIDL; the caller must release it with Marshal.FreeCoTaskMem.</param>
        /// <param name="requestedAttributes">SFGAO attribute mask; zero requests no attributes.</param>
        /// <param name="attributes">Optional output pointer to a 32-bit SFGAO mask; zero when unused.</param>
        /// <returns>S_OK on success, otherwise an HRESULT error code.</returns>
        /// <remarks>Path resolution can block, so this service calls it on the background worker.</remarks>
        /// <seealso href="https://learn.microsoft.com/en-us/windows/win32/api/shlobj_core/nf-shlobj_core-shparsedisplayname"/>
        [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static partial int SHParseDisplayName(string name, IntPtr bindContext,
            out IntPtr item, uint requestedAttributes, IntPtr attributes);

        /// <summary>Opens Explorer and selects the item identified by a borrowed PIDL.</summary>
        /// <param name="item">Absolute PIDL of the file itself when count is zero.</param>
        /// <param name="count">Zero selects item in its parent folder; otherwise the child-array length.</param>
        /// <param name="children">Optional child-PIDL array; zero for this service's single-file request.</param>
        /// <param name="flags">Zero requests ordinary selection, without rename or desktop-selection mode.</param>
        /// <returns>S_OK on success, otherwise an HRESULT error code.</returns>
        /// <remarks>COM must be initialized on this thread. PIDL ownership remains with the caller.</remarks>
        /// <seealso href="https://learn.microsoft.com/en-us/windows/win32/api/shlobj_core/nf-shlobj_core-shopenfolderandselectitems"/>
        [LibraryImport("shell32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static partial int SHOpenFolderAndSelectItems(IntPtr item, uint count, IntPtr children, uint flags);

        /// <summary>Initializes COM for the calling worker thread.</summary>
        /// <param name="reserved">Reserved by Windows; must be zero.</param>
        /// <param name="apartment">COINIT flags; this service passes zero for COINIT_MULTITHREADED (MTA).</param>
        /// <returns>S_OK for a new initialization, S_FALSE for an existing compatible one, or a failing HRESULT.</returns>
        /// <remarks>Both success codes need a matching CoUninitialize on this thread. Failed calls acquire no such obligation.</remarks>
        /// <seealso href="https://learn.microsoft.com/en-us/windows/win32/api/combaseapi/nf-combaseapi-coinitializeex"/>
        [LibraryImport("ole32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static partial int CoInitializeEx(IntPtr reserved, uint apartment);

        /// <summary>Balances one successful COM initialization on the calling thread.</summary>
        /// <remarks>Called in finally after PIDL cleanup, including when parsing or selection failed; never after failed initialization.</remarks>
        /// <seealso href="https://learn.microsoft.com/en-us/windows/win32/api/combaseapi/nf-combaseapi-couninitialize"/>
        [LibraryImport("ole32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static partial void CoUninitialize();
    }
}
