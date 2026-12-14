using System.IO;
using System.Runtime.InteropServices;

namespace MpcHcVideoEditor.Services;

/// <summary>
/// The Windows "open files" dialog, with the order they were clicked in.
/// </summary>
/// <remarks>
/// <para>
/// <c>Microsoft.Win32.OpenFileDialog</c> hands back an array and says
/// nothing about how it was ordered. It is the shell's selection set, so
/// for a rubber-band or Ctrl+A it follows whatever the folder is sorted
/// by, and for Ctrl+clicking one file at a time it is neither reliably
/// that nor the order of the clicks. For a merge that is the one thing
/// that matters: the files go into the output in the order they arrive.
/// </para>
/// <para>
/// The shell's own dialog does report selection as it changes, which the
/// managed wrapper does not surface. Driving IFileOpenDialog directly and
/// handling OnSelectionChange gives a running answer: each time the
/// selection grows, whatever is new was just clicked, and it takes the
/// next number. Shrinks give the number back.
/// </para>
/// <para>
/// A dialog this does not understand is not worth failing over — see
/// <see cref="Show"/>, which hands the caller null rather than throwing so
/// the ordinary dialog can be used instead.
/// </para>
/// </remarks>
public static class OrderedOpenDialog
{
    /// <summary>
    /// Opens the dialog. Returns the chosen files in the order they were
    /// clicked, or null if the dialog could not be driven this way.
    /// </summary>
    /// <param name="owner">Window handle to own the dialog, or zero.</param>
    /// <param name="title">The dialog's caption.</param>
    /// <param name="filter">Pairs of label and pattern, as the managed
    /// dialog's Filter string is written: "Videos|*.mp4;*.mkv|All|*.*".</param>
    /// <param name="onOrderChanged">
    /// Called as the selection changes, with the files in click order. For
    /// the tip that shows the user what the numbers are.
    /// </param>
    public static IReadOnlyList<string>? Show(IntPtr owner, string title, string filter,
                                              Action<IReadOnlyList<string>>? onOrderChanged = null)
    {
        IFileOpenDialog? dialog = null;
        Events? sink = null;
        uint cookie = 0;

        try
        {
            dialog = (IFileOpenDialog)new FileOpenDialogRcw();

            dialog.SetTitle(title);
            dialog.SetOptions(FosAllowMultiselect | FosForceFileSystem | FosFileMustExist);

            var specs = Filters(filter);
            if (specs.Length > 0) dialog.SetFileTypes((uint)specs.Length, specs);

            sink = new Events(dialog, onOrderChanged);
            dialog.Advise(sink, out cookie);

            // S_OK is a choice; anything else is a cancel, and a cancel is
            // not a failure to be reported to anybody.
            if (dialog.Show(owner) != 0) return Array.Empty<string>();

            return sink.Ordered();
        }
        catch (Exception ex)
        {
            // Including the cast, on a Windows old enough not to have this
            // dialog. The caller falls back; nothing is lost but the
            // numbering.
            Helpers.Diagnostics.Swallowed("OrderedOpenDialog", ex);
            return null;
        }
        finally
        {
            if (dialog is not null)
            {
                if (cookie != 0) { try { dialog.Unadvise(cookie); } catch { } }
                Marshal.ReleaseComObject(dialog);
            }
        }
    }

    /// <summary>
    /// Keeps the running order, and tells the caller when it changes.
    /// </summary>
    /// <remarks>
    /// The dialog reports the selection, never the click. The order is read
    /// out of successive selections instead: anything in this one that was
    /// not in the last was just added, so it goes on the end. Anything that
    /// has gone comes out, and the rest keep the numbers they had — which
    /// is what makes unticking the third of four leave the fourth as third
    /// rather than renumbering everything from scratch.
    /// </remarks>
    private sealed class Events : IFileDialogEvents
    {
        private readonly IFileOpenDialog _dialog;
        private readonly Action<IReadOnlyList<string>>? _changed;
        private readonly List<string> _order = new();

        public Events(IFileOpenDialog dialog, Action<IReadOnlyList<string>>? changed)
        {
            _dialog = dialog;
            _changed = changed;
        }

        public IReadOnlyList<string> Ordered() => _order.ToList();

        public void OnSelectionChange(IFileDialog sender)
        {
            var now = Selected();
            if (now is null) return;

            _order.RemoveAll(p => !now.Contains(p, StringComparer.OrdinalIgnoreCase));

            foreach (var path in now)
                if (!_order.Contains(path, StringComparer.OrdinalIgnoreCase))
                    _order.Add(path);

            _changed?.Invoke(Ordered());
        }

        private List<string>? Selected()
        {
            IShellItemArray? items = null;

            try
            {
                _dialog.GetSelectedItems(out items);
                if (items is null) return null;

                items.GetCount(out var count);

                var paths = new List<string>((int)count);

                for (uint i = 0; i < count; i++)
                {
                    items.GetItemAt(i, out var item);
                    if (item is null) continue;

                    try
                    {
                        item.GetDisplayName(SigdnFileSysPath, out var path);

                        // Folders answer too while one is highlighted on the
                        // way to its contents, and a folder is not a file to
                        // be merged.
                        if (!string.IsNullOrEmpty(path) && File.Exists(path)) paths.Add(path);
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(item);
                    }
                }

                return paths;
            }
            catch
            {
                // Asked between one folder and the next, the dialog answers
                // with an error rather than an empty set. Nothing to do but
                // keep the order we had.
                return null;
            }
            finally
            {
                if (items is not null) Marshal.ReleaseComObject(items);
            }
        }

        public void OnFileOk(IFileDialog sender) { }
        public void OnFolderChanging(IFileDialog sender, IShellItem folder) { }
        public void OnFolderChange(IFileDialog sender) { }
        public void OnShareViolation(IFileDialog sender, IShellItem item, out int response) => response = 0;
        public void OnTypeChange(IFileDialog sender) { }
        public void OnOverwrite(IFileDialog sender, IShellItem item, out int response) => response = 0;
    }

    /// <summary>"Videos|*.mp4;*.mkv|All files|*.*" as the shell wants it.</summary>
    private static FilterSpec[] Filters(string filter)
    {
        var parts = (filter ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries);
        var specs = new List<FilterSpec>();

        for (int i = 0; i + 1 < parts.Length; i += 2)
            specs.Add(new FilterSpec { Name = parts[i], Spec = parts[i + 1] });

        return specs.ToArray();
    }

    private const uint FosForceFileSystem = 0x40;
    private const uint FosAllowMultiselect = 0x200;
    private const uint FosFileMustExist = 0x1000;

    private const uint SigdnFileSysPath = 0x80058000;

    [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
    private class FileOpenDialogRcw { }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FilterSpec
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string Name;
        [MarshalAs(UnmanagedType.LPWStr)] public string Spec;
    }

    // The vtable, in order, and only as far down as this needs. Every entry
    // above the ones called still has to be declared: the order is the
    // interface, and a method left out moves every one below it.
    [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileDialog
    {
        [PreserveSig] int Show(IntPtr parent);
        void SetFileTypes(uint count, [MarshalAs(UnmanagedType.LPArray)] FilterSpec[] types);
        void SetFileTypeIndex(uint index);
        void GetFileTypeIndex(out uint index);
        void Advise(IFileDialogEvents events, out uint cookie);
        void Unadvise(uint cookie);
        void SetOptions(uint options);
        void GetOptions(out uint options);
        void SetDefaultFolder(IShellItem folder);
        void SetFolder(IShellItem folder);
        void GetFolder(out IShellItem folder);
        void GetCurrentSelection(out IShellItem item);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        void GetResult(out IShellItem item);
        void AddPlace(IShellItem place, int where);
        void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string extension);
        void Close([MarshalAs(UnmanagedType.Error)] int result);
        void SetClientGuid(ref Guid guid);
        void ClearClientData();
        void SetFilter(IntPtr filter);
    }

    [ComImport, Guid("d57c7288-d4ad-4768-be02-9d969532d960"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOpenDialog : IFileDialog
    {
        [PreserveSig] new int Show(IntPtr parent);
        new void SetFileTypes(uint count, [MarshalAs(UnmanagedType.LPArray)] FilterSpec[] types);
        new void SetFileTypeIndex(uint index);
        new void GetFileTypeIndex(out uint index);
        new void Advise(IFileDialogEvents events, out uint cookie);
        new void Unadvise(uint cookie);
        new void SetOptions(uint options);
        new void GetOptions(out uint options);
        new void SetDefaultFolder(IShellItem folder);
        new void SetFolder(IShellItem folder);
        new void GetFolder(out IShellItem folder);
        new void GetCurrentSelection(out IShellItem item);
        new void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
        new void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        new void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        new void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
        new void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        new void GetResult(out IShellItem item);
        new void AddPlace(IShellItem place, int where);
        new void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string extension);
        new void Close([MarshalAs(UnmanagedType.Error)] int result);
        new void SetClientGuid(ref Guid guid);
        new void ClearClientData();
        new void SetFilter(IntPtr filter);

        void GetResults(out IShellItemArray items);
        void GetSelectedItems(out IShellItemArray items);
    }

    [ComImport, Guid("973510DB-7D7F-452B-8975-74A85828D354"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileDialogEvents
    {
        void OnFileOk(IFileDialog sender);
        void OnFolderChanging(IFileDialog sender, IShellItem folder);
        void OnFolderChange(IFileDialog sender);
        void OnSelectionChange(IFileDialog sender);
        void OnShareViolation(IFileDialog sender, IShellItem item, out int response);
        void OnTypeChange(IFileDialog sender);
        void OnOverwrite(IFileDialog sender, IShellItem item, out int response);
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(IntPtr bc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem parent);
        void GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        void GetAttributes(uint mask, out uint attributes);
        void Compare(IShellItem other, uint hint, out int order);
    }

    [ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemArray
    {
        void BindToHandler(IntPtr bc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetPropertyStore(uint flags, ref Guid riid, out IntPtr ppv);
        void GetPropertyDescriptionList(IntPtr keyType, ref Guid riid, out IntPtr ppv);
        void GetAttributes(uint attribFlags, uint mask, out uint attributes);
        void GetCount(out uint count);
        void GetItemAt(uint index, out IShellItem item);
        void EnumItems(out IntPtr enumShellItems);
    }
}
