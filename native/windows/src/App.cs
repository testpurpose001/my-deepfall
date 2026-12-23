// Entry: Velopack's install hooks first, one instance per user session, then the floating panel with
// its tray icon and global shortcut. Settings the panel keeps live in %LOCALAPPDATA%\Deepfall\Data.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Hardcodet.Wpf.TaskbarNotification;
using Microsoft.Win32;
using Velopack;
using Ui = Wpf.Ui.Controls;

namespace Deepfall
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            // Uninstall removes the install folder and this install's sign-in entry only; the data folder stays, as the Mac keeps the
            // user's choices, and so does the runtime another copy may share (the settings say where it is).
            VelopackApp.Build().OnBeforeUninstallFastCallback(_ => Autostart.Release()).Run();
            using var single = new Mutex(true, @"Local\Deepfall.Panel", out var first);
            using var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Deepfall.Show");
            if (!first) { show.Set(); return; }
            Directory.CreateDirectory(Paths.Data);
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Look.Apply(app, Theme.IsDark(Prefs.Load().Theme, Look.AppsUseLightTheme()));
            app.Startup += (_, __) => new PanelWindow(show).Boot();
            app.Run();
        }
    }

    // Start at sign-in through the user's own Run key: no service, no scheduled task, no elevation.
    static class Autostart
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
        static string Exe => Assembly.GetEntryAssembly()!.Location;
        public static bool On { get { using var k = Registry.CurrentUser.OpenSubKey(Key); return k?.GetValue("Deepfall") is string; } }
        // Velopack's install; a portable copy, run from wherever it was unpacked, never adds itself to sign-in.
        public static bool Installed => Paths.Inside(Exe, Paths.InstallRoot);
        public static void Release() { using var k = Registry.CurrentUser.CreateSubKey(Key); if (k.GetValue("Deepfall") as string == "\"" + Exe + "\"") k.DeleteValue("Deepfall", false); }
        public static void Set(bool on)
        {
            using var k = Registry.CurrentUser.CreateSubKey(Key);
            if (on) k.SetValue("Deepfall", "\"" + Exe + "\""); else k.DeleteValue("Deepfall", false);
        }
    }

    // One global shortcut through RegisterHotKey (default Alt+Space): only the key-down message, no polling or hook.
    sealed class Hotkey : IDisposable
    {
        readonly HwndSource window = new HwndSource(new HwndSourceParameters("Deepfall hotkey") { ParentWindow = new IntPtr(-3) });
        public event Action? Pressed;
        public Hotkey() => window.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) => { if (msg == 0x0312 && w == (IntPtr)1) { Pressed?.Invoke(); handled = true; } return IntPtr.Zero; });
        public bool Register(string gesture)
        {
            Native.UnregisterHotKey(window.Handle, 1);
            if (!Valid(gesture) || !(new KeyGestureConverter().ConvertFromInvariantString(gesture) is KeyGesture g)) return false;
            uint mods = Native.ModNoRepeat;
            if (g.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= Native.ModAlt;
            if (g.Modifiers.HasFlag(ModifierKeys.Control)) mods |= Native.ModControl;
            if (g.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= Native.ModShift;
            if (g.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= Native.ModWin;
            return Native.RegisterHotKey(window.Handle, 1, mods, (uint)KeyInterop.VirtualKeyFromKey(g.Key));
        }
        public static bool Valid(string gesture) { try { return new KeyGestureConverter().ConvertFromInvariantString(gesture) is KeyGesture; } catch { return false; } }
        public void Dispose() { Native.UnregisterHotKey(window.Handle, 1); window.Dispose(); }
    }

    // Velopack's own check, download and apply-and-restart. The feed URL is set at build time; none in the source.
    static class Updates
    {
        static readonly string Feed = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "Feed")?.Value ?? "";
        static UpdateInfo? ready;
        public static bool Pending => ready != null;
        public static string Version => Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
        public static async Task<string> Check()
        {
            if (Feed == "") return "No update source is configured for this build.";
            var manager = new UpdateManager(Feed);
            if (!manager.IsInstalled) return "This copy is running directly and cannot update itself. Install it with the installer to receive updates.";
            var info = await manager.CheckForUpdatesAsync();
            if (info == null) return "You're already on the latest version (" + manager.CurrentVersion + ").";
            await manager.DownloadUpdatesAsync(info);
            ready = info;
            return "Version " + info.TargetFullRelease.Version + " has been downloaded. It will install automatically after a restart once no task is running.";
        }
        // Only when no task runs and the panel is down; Velopack ends whatever still runs from the old folder.
        public static void Apply(Host host)
        {
            var target = ready!.TargetFullRelease;
            ready = null;
            host.Stop();
            new UpdateManager(Feed).ApplyUpdatesAndRestart(target);
        }
    }

    // The same short menu from the tray and from a right click on the pet, in the same Fluent style as the rest; tasks'
    // items are grey when no task can use them. Everything else lives in the settings window.
    static class Menus
    {
        public static ContextMenu Build(PanelWindow panel)
        {
            MenuItem Item(string text, Ui.SymbolRegular symbol, Action click)
            {
                var item = new MenuItem { Header = text, Icon = Look.Icon(symbol) };
                item.Click += (_, __) => click();
                return item;
            }
            var resume = Item("Continue Task", Ui.SymbolRegular.Play24, panel.Continue);
            var stop = Item("Stop Current Task", Ui.SymbolRegular.RecordStop24, panel.StopTask);
            var look = Item("", Ui.SymbolRegular.Emoji24, panel.ToggleLook);
            var menu = new ContextMenu { FontFamily = Look.Font, MinWidth = 200 };
            foreach (var i in new object[] { Item("Show or Hide Panel", Ui.SymbolRegular.Window24, () => panel.Toggle(false)), Item(Pet.Glance, Ui.SymbolRegular.Eye24, panel.Glance),
                new Separator(), resume, stop, new Separator(), look,
                Item("Settings…", Ui.SymbolRegular.Settings24, () => panel.OpenSettings(null)), Item("Restart Background", Ui.SymbolRegular.ArrowClockwise24, panel.RestartHost), new Separator(),
                Item("Quit Deepfall", Ui.SymbolRegular.Power24, panel.Quit) })
                menu.Items.Add(i);
            menu.Opened += (_, __) => { resume.IsEnabled = panel.CanContinue; stop.IsEnabled = panel.CanStop; look.Header = panel.PetOn ? "Switch to Compact Capsule" : "Show Bluebell"; };
            return menu;
        }
    }

    sealed class Tray : IDisposable
    {
        readonly TaskbarIcon icon;
        public Tray(PanelWindow panel)
        {
            var menu = Menus.Build(panel);
            System.Drawing.Icon? image;
            try { image = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetEntryAssembly()!.Location); } catch { image = System.Drawing.SystemIcons.Application; }
            icon = new TaskbarIcon { Icon = image, ToolTipText = "Deepfall", ContextMenu = menu, MenuActivation = PopupActivationMode.RightClick, NoLeftClickDelay = true };
            icon.TrayLeftMouseUp += (_, __) => panel.Toggle(false);
        }
        public void Dispose() => icon.Dispose();
    }
}
