using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace MpcHcVideoEditor.Services;

/// <summary>
/// Holds MPC-HC to one player when its "Allow multiple instances" setting is
/// off, which the player itself only partly does.
/// </summary>
/// <remarks>
/// <para>
/// MPC-HC's own check only catches another copy of the same build. The 64-bit
/// and 32-bit players install side by side, share one set of settings, and do
/// not see each other — so a shortcut to one and a file association to the
/// other end with two players open while the setting says one.
/// </para>
/// <para>
/// That is not cosmetic here. Only one player can hold the Web Interface port,
/// and it is the first one started; the clock and the file are read from it.
/// With a second player in front, every timestamp was read off the one in the
/// background.
/// </para>
/// <para>
/// So this does what the setting promises: the player that was there first
/// stays, and a later one's video is moved into it — at the position it had
/// reached — before the later one is closed.
/// </para>
/// </remarks>
public partial class MpcHcService
{
    private static readonly string[] PlayerProcessNames = { "mpc-hc64", "mpc-hc" };

    /// <summary>Players already dealt with, so each is handled once.</summary>
    private readonly HashSet<int> _handledPlayers = new();

    /// <summary>Set while a hand-over is in progress, so the poll does not start another.</summary>
    private int _consolidating;

    private DateTime _lastInstanceCheck = DateTime.MinValue;

    /// <summary>
    /// Checks for a second player and, if MPC-HC is set to allow only one,
    /// moves its video into the first. Cheap to call on every poll tick.
    /// </summary>
    public void EnforceSingleInstance()
    {
        if (Volatile.Read(ref _consolidating) != 0) return;

        var now = DateTime.UtcNow;
        if ((now - _lastInstanceCheck).TotalMilliseconds < 1000) return;
        _lastInstanceCheck = now;

        var players = new List<Process>();
        foreach (var name in PlayerProcessNames)
        {
            try { players.AddRange(Process.GetProcessesByName(name)); }
            catch { }
        }

        try
        {
            if (players.Count < 2) return;
            if (AllowsMultipleInstances()) return;

            var ordered = players
                .Select(p => (Process: p, Started: StartTimeOf(p)))
                .Where(x => x.Started is not null)
                .OrderBy(x => x.Started)
                .Select(x => x.Process)
                .ToList();
            if (ordered.Count < 2) return;

            var keeper = ordered[0];
            var newcomer = ordered.Skip(1).FirstOrDefault(p => !_handledPlayers.Contains(p.Id));
            if (newcomer is null) return;

            // Not until it has a window. A player that is still starting has
            // nothing to read yet, and the short-lived copy MPC-HC itself
            // starts to pass a file on never gets one at all.
            newcomer.Refresh();
            var hwnd = newcomer.MainWindowHandle;
            if (hwnd == IntPtr.Zero) return;

            var keeperExe = ImagePathOf(keeper.Id);
            if (keeperExe is null) return;

            _handledPlayers.Add(newcomer.Id);

            var file = FileOpenIn(newcomer.Id, hwnd);
            var position = file is null ? 0 : TryReadStatusBar(hwnd).Current;

            Interlocked.Exchange(ref _consolidating, 1);
            var newcomerId = newcomer.Id;
            var keeperId = keeper.Id;
            _ = Task.Run(() => HandOver(newcomerId, hwnd, keeperId, keeperExe, file, position));
        }
        finally
        {
            foreach (var p in players) p.Dispose();
        }
    }

    /// <summary>
    /// Closes the later player, then opens its video in the first.
    /// </summary>
    /// <remarks>
    /// Closed first, not after: the file is passed on by starting the first
    /// player's program, which forwards it to a running player by window
    /// class — and both players have the same class, so while the later one
    /// is open the file could land right back in it.
    /// </remarks>
    private void HandOver(int newcomerId, IntPtr newcomerWindow, int keeperId,
                          string keeperExe, string? file, double positionSeconds)
    {
        try
        {
            const uint WM_CLOSE = 0x0010;
            PostMessage(newcomerWindow, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);

            try
            {
                using var closing = Process.GetProcessById(newcomerId);
                if (!closing.WaitForExit(5000)) return;   // refused to close: leave both alone
            }
            catch (ArgumentException)
            {
                // Already gone.
            }

            if (file is not null)
            {
                var start = new ProcessStartInfo { FileName = keeperExe, UseShellExecute = false };
                start.ArgumentList.Add(file);
                if (positionSeconds > 0)
                {
                    start.ArgumentList.Add("/start");
                    start.ArgumentList.Add(((long)(positionSeconds * 1000)).ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
                Process.Start(start)?.Dispose();
            }

            // A new file is about to be reported; do not wait out a backoff to hear it.
            InvalidatePlayerSnapshot();

            try
            {
                using var keeper = Process.GetProcessById(keeperId);
                var keeperWindow = keeper.MainWindowHandle;
                if (keeperWindow != IntPtr.Zero)
                {
                    if (IsIconic(keeperWindow)) ShowWindow(keeperWindow, 9); // SW_RESTORE
                    SetForegroundWindow(keeperWindow);
                }
            }
            catch
            {
            }
        }
        catch
        {
            // Nothing here is worth interrupting the user over: at worst both
            // players stay open, which is where things started.
        }
        finally
        {
            Interlocked.Exchange(ref _consolidating, 0);
        }
    }

    /// <summary>
    /// MPC-HC's "Allow multiple instances", from its ini when it keeps one
    /// beside the program, otherwise from the registry. Off when unset, which
    /// is the player's own default.
    /// </summary>
    private static bool AllowsMultipleInstances()
    {
        try
        {
            foreach (var name in PlayerProcessNames)
            {
                foreach (var dir in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                                            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
                {
                    var ini = Path.Combine(dir, "MPC-HC", name + ".ini");
                    if (!File.Exists(ini)) continue;

                    foreach (var line in File.ReadLines(ini))
                    {
                        var t = line.Trim();
                        if (t.StartsWith("AllowMultipleInstances=", StringComparison.OrdinalIgnoreCase))
                            return t[(t.IndexOf('=') + 1)..].Trim() == "1";
                    }
                }
            }

            using var key = Registry.CurrentUser.OpenSubKey(@"Software\MPC-HC\MPC-HC\Settings");
            return key?.GetValue("AllowMultipleInstances") is int value && value != 0;
        }
        catch
        {
            // Unreadable: assume the user's setting allows it, and leave the players alone.
            return true;
        }
    }

    private static DateTime? StartTimeOf(Process p)
    {
        try { return p.StartTime; }
        catch { return null; }
    }

    /// <summary>
    /// The video a player has open: from its command line when it was started
    /// with one, otherwise from its title, made whole through the player's own
    /// history when the title holds only the name.
    /// </summary>
    private static string? FileOpenIn(int processId, IntPtr hwnd)
    {
        foreach (var arg in CommandLineArgsOf(processId).Skip(1))
        {
            if (arg.StartsWith('/')) continue;
            try { if (File.Exists(arg)) return Path.GetFullPath(arg); }
            catch { }
        }

        var len = GetWindowTextLength(hwnd);
        if (len <= 0) return null;
        var sb = new StringBuilder(len + 1);
        GetWindowText(hwnd, sb, sb.Capacity);

        var fromTitle = FilePathFromTitle(sb.ToString());
        if (fromTitle is null) return null;
        if (Path.IsPathRooted(fromTitle) && File.Exists(fromTitle)) return fromTitle;

        return FromMediaHistory(Path.GetFileName(fromTitle));
    }

    /// <summary>
    /// The most recently opened file of this name in MPC-HC's history, which
    /// both players share.
    /// </summary>
    private static string? FromMediaHistory(string fileName)
    {
        try
        {
            using var history = Registry.CurrentUser.OpenSubKey(@"Software\MPC-HC\MPC-HC\MediaHistory");
            if (history is null) return null;

            string? best = null;
            var bestWhen = string.Empty;
            foreach (var sub in history.GetSubKeyNames())
            {
                using var entry = history.OpenSubKey(sub);
                if (entry?.GetValue("Filename") is not string path) continue;
                if (!string.Equals(Path.GetFileName(path), fileName, StringComparison.OrdinalIgnoreCase)) continue;

                // ISO 8601, so ordinal order is time order.
                var when = entry.GetValue("LastOpened") as string ?? string.Empty;
                if (best is null || string.CompareOrdinal(when, bestWhen) > 0)
                {
                    best = path;
                    bestWhen = when;
                }
            }

            return best is not null && File.Exists(best) ? best : null;
        }
        catch
        {
            return null;
        }
    }

    #region Process queries

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const int ProcessCommandLineInformation = 60;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int processId);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(IntPtr process, int infoClass, IntPtr info, int length, out int returnLength);

    [DllImport("shell32.dll", SetLastError = true)]
    private static extern IntPtr CommandLineToArgvW([MarshalAs(UnmanagedType.LPWStr)] string commandLine, out int count);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr mem);

    private static string? ImagePathOf(int processId)
    {
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var size = 1024;
            var sb = new StringBuilder(size);
            return QueryFullProcessImageName(handle, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static IReadOnlyList<string> CommandLineArgsOf(int processId)
    {
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (handle == IntPtr.Zero) return Array.Empty<string>();

        var buffer = IntPtr.Zero;
        try
        {
            NtQueryInformationProcess(handle, ProcessCommandLineInformation, IntPtr.Zero, 0, out var needed);
            if (needed <= 0) return Array.Empty<string>();

            buffer = Marshal.AllocHGlobal(needed);
            if (NtQueryInformationProcess(handle, ProcessCommandLineInformation, buffer, needed, out _) != 0)
                return Array.Empty<string>();

            // A UNICODE_STRING: length in bytes, capacity, then a pointer to the text.
            var byteLength = (ushort)Marshal.ReadInt16(buffer);
            var text = Marshal.ReadIntPtr(buffer, IntPtr.Size);
            if (byteLength == 0 || text == IntPtr.Zero) return Array.Empty<string>();

            var commandLine = Marshal.PtrToStringUni(text, byteLength / 2);

            var argv = CommandLineToArgvW(commandLine, out var count);
            if (argv == IntPtr.Zero) return Array.Empty<string>();
            try
            {
                var args = new string[count];
                for (var i = 0; i < count; i++)
                    args[i] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size)) ?? string.Empty;
                return args;
            }
            finally
            {
                LocalFree(argv);
            }
        }
        catch
        {
            return Array.Empty<string>();
        }
        finally
        {
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            CloseHandle(handle);
        }
    }

    #endregion
}
