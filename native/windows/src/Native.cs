// The few Win32 calls WPF and .NET Framework do not wrap.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace Deepfall
{
    static class Native
    {
        // A job that ends Deepfall's own Node host with the panel, yet lets DSH's shared Windows helper break
        // away (it starts with CREATE_BREAKAWAY_FROM_JOB and outlives any one client).
        const int JobObjectExtendedLimitInformation = 9, KillOnJobClose = 0x2000, BreakawayOk = 0x800;
        [StructLayout(LayoutKind.Sequential)]
        struct BasicLimit { public long PerProcessUserTimeLimit, PerJobUserTimeLimit; public int LimitFlags; public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize; public int ActiveProcessLimit; public UIntPtr Affinity; public int PriorityClass, SchedulingClass; }
        [StructLayout(LayoutKind.Sequential)]
        struct IoCounters { public ulong a, b, c, d, e, f; }
        [StructLayout(LayoutKind.Sequential)]
        struct ExtendedLimit { public BasicLimit Basic; public IoCounters Io; public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed; }
        [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr attributes, string? name);
        [DllImport("kernel32", SetLastError = true)] static extern bool SetInformationJobObject(IntPtr job, int type, ref ExtendedLimit info, int size);
        [DllImport("kernel32", SetLastError = true)] public static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32", SetLastError = true)] public static extern bool TerminateJobObject(IntPtr job, uint exitCode);
        public const int JobFlags = KillOnJobClose | BreakawayOk;
        public static IntPtr CreateKillOnCloseJob()
        {
            var job = CreateJobObject(IntPtr.Zero, null);
            var info = new ExtendedLimit { Basic = new BasicLimit { LimitFlags = JobFlags } };
            if (job == IntPtr.Zero || !SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref info, Marshal.SizeOf(info)))
                throw new Win32Exception();
            return job;
        }

        [DllImport("user32", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);
        [DllImport("user32")] public static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        public const uint ModAlt = 1, ModControl = 2, ModShift = 4, ModWin = 8, ModNoRepeat = 0x4000;

        [StructLayout(LayoutKind.Sequential)] struct LastInput { public int Size; public uint Time; }
        [DllImport("user32")] static extern bool GetLastInputInfo(ref LastInput info);
        public static uint LastInputTick() { var i = new LastInput { Size = 8 }; return GetLastInputInfo(ref i) ? i.Time : 0; }
        [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr hwnd);
        [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
        [DllImport("user32")] public static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
        [DllImport("user32")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
        // ASFW_ANY: the next foreground request of any process (DSH's helper) is honored.
        [DllImport("user32")] public static extern bool AllowSetForegroundWindow(int pid);
        public const int AsfwAny = -1;

        // The work area of the monitor under the pointer, in its own pixels (the app is per-monitor DPI aware).
        [StructLayout(LayoutKind.Sequential)] struct Point { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct MonitorInfo { public int Size; public Rect Monitor, Work; public int Flags; }
        [DllImport("user32")] static extern bool GetCursorPos(out Point point);
        [DllImport("user32")] static extern IntPtr MonitorFromPoint(Point point, int flags);
        [DllImport("user32")] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        public static Rect WorkAreaUnderPointer()
        {
            GetCursorPos(out var p);
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            GetMonitorInfo(MonitorFromPoint(p, 2), ref info);
            return info.Work;
        }

        // The pet's monitors: each one's device name (as \\.\DISPLAY1), work area and whole area, in pixels.
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct MonitorInfoEx { public int Size; public Rect Monitor, Work; public int Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; }
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);
        delegate bool MonitorProc(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);
        [DllImport("user32")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc proc, IntPtr data);
        public static (string device, Rect work, Rect area, bool primary) Info(IntPtr monitor)
        {
            var info = new MonitorInfoEx { Size = Marshal.SizeOf(typeof(MonitorInfoEx)) };
            GetMonitorInfo(monitor, ref info);
            return (info.Device ?? "", info.Work, info.Monitor, (info.Flags & 1) != 0);
        }
        public static List<(string device, Rect work, Rect area, bool primary)> Monitors()
        {
            var list = new List<(string, Rect, Rect, bool)>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (m, _, __, ___) => { list.Add(Info(m)); return true; }, IntPtr.Zero);
            return list;
        }
        // The monitor holding (or nearest to) a point.
        public static (string device, Rect work, Rect area, bool primary) MonitorAt(int x, int y) => Info(MonitorFromPoint(new Point { X = x, Y = y }, 2));
        public static (int x, int y) Cursor() { GetCursorPos(out var p); return (p.X, p.Y); }

        // A window that never takes the foreground or a taskbar or Alt+Tab place, and (while a task runs) lets every
        // click and wheel through to what is below it.
        [DllImport("user32")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
        public const int ExTransparent = 0x20, ExToolWindow = 0x80, ExNoActivate = 0x8000000;
        public static void ExStyle(IntPtr hwnd, int add, int remove) => SetWindowLong(hwnd, -20, GetWindowLong(hwnd, -20) & ~remove | add);
        public static bool Captioned(IntPtr hwnd) => (GetWindowLong(hwnd, -16) & 0xC00000) == 0xC00000;
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int size);
        public static string ClassName(IntPtr hwnd) { var b = new StringBuilder(64); GetClassName(hwnd, b, 64); return b.ToString(); }
        // The shell's own view: 2 a full-screen app, 3 Direct3D exclusive full screen, 4 presentation mode.
        [DllImport("shell32")] static extern int SHQueryUserNotificationState(out int state);
        public static int NotificationState() => SHQueryUserNotificationState(out var state) == 0 ? state : 0;

        // Windows' own folder picker (IFileOpenDialog with FOS_PICKFOLDERS); null when cancelled.
        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")] class FileOpenDialog { }
        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem { void BindToHandler(); void GetParent(); void GetDisplayName(uint sigdn, [MarshalAs(UnmanagedType.LPWStr)] out string name); }
        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes(); void SetFileTypeIndex(); void GetFileTypeIndex(); void Advise(); void Unadvise();
            void SetOptions(uint options); void GetOptions(out uint options); void SetDefaultFolder(); void SetFolder(); void GetFolder(); void GetCurrentSelection();
            void SetFileName(); void GetFileName();
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title); void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void SetFileNameLabel(); void GetResult(out IShellItem item);
        }
        public static string? PickFolder(IntPtr owner, string title)
        {
            var dialog = (IFileDialog)new FileOpenDialog();
            try
            {
                dialog.GetOptions(out var options);
                // FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_NOCHANGEDIR
                dialog.SetOptions(options | 0x20 | 0x40 | 0x8);
                dialog.SetTitle(title);
                dialog.SetOkButtonLabel("Import");
                if (dialog.Show(owner) != 0) return null;
                dialog.GetResult(out var item);
                // SIGDN_FILESYSPATH
                item.GetDisplayName(0x80058000, out var path);
                return path;
            }
            finally { Marshal.ReleaseComObject(dialog); }
        }

        // Credential Manager: a generic credential of this user, encrypted by Windows (DPAPI); never a plain file.
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Credential { public int Flags, Type; public string TargetName; public string? Comment; public long LastWritten; public int BlobSize; public IntPtr Blob; public int Persist, AttributeCount; public IntPtr Attributes; public string? TargetAlias, UserName; }
        [DllImport("advapi32", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CredWrite(ref Credential credential, int flags);
        [DllImport("advapi32", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CredRead(string target, int type, int flags, out IntPtr credential);
        [DllImport("advapi32", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CredDelete(string target, int type, int flags);
        [DllImport("advapi32")] static extern void CredFree(IntPtr buffer);
        const int Generic = 1, LocalMachine = 2;
        public const string KeyTarget = "Deepfall/DeepSeekApiKey", RouterKeyTarget = "Deepfall/NineRouterApiKey";
        public static void SaveSecret(string target, string secret)
        {
            var bytes = Encoding.UTF8.GetBytes(secret);
            var blob = Marshal.AllocHGlobal(bytes.Length);
            try
            {
                Marshal.Copy(bytes, 0, blob, bytes.Length);
                var c = new Credential { Type = Generic, TargetName = target, BlobSize = bytes.Length, Blob = blob, Persist = LocalMachine, UserName = "Deepfall" };
                if (!CredWrite(ref c, 0)) throw new Win32Exception();
            }
            finally { Marshal.FreeHGlobal(blob); }
        }
        public static string? ReadSecret(string target)
        {
            if (!CredRead(target, Generic, 0, out var p)) return null;
            try
            {
                var c = Marshal.PtrToStructure<Credential>(p);
                var bytes = new byte[c.BlobSize];
                Marshal.Copy(c.Blob, bytes, 0, c.BlobSize);
                return Encoding.UTF8.GetString(bytes);
            }
            finally { CredFree(p); }
        }
        public static void DeleteSecret(string target) => CredDelete(target, Generic, 0);
    }
}
