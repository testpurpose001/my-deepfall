// Desktop pet on Windows: the pet's own small window that the panel opens beside. The capsule look creates none of this: no
// window, no picture read, no timer. One action's PNG grid is held at a time and cut frame by frame; the pet never
// takes the foreground, and while a task runs (DSH clicks with SendInput) it lets every click through, fading only over
// the window being worked in. What plays is decided as on the Mac (native/Mascot.swift), action for action.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Deepfall
{
    sealed class Mascot : Window
    {
        public readonly string Dir;
        readonly Skin skin;
        readonly PetPlace place;
        readonly Func<bool> motion, held;
        // The size chosen in settings (#618): 0.75, 1 or 1.3125 times the skin's own. Its edges, the panel beside it, its head
        // and a rub go by the size it has; the pull to an edge grows with it.
        double zoom;
        readonly Image pic = new Image { Stretch = Stretch.Uniform, RenderTransformOrigin = new Point(0.5, 0.5) };
        // Hidden at the top edge it hangs upside down, so its face and eyes peek out; at the left edge its peek is mirrored.
        readonly RotateTransform turn = new RotateTransform();
        readonly ScaleTransform flip = new ScaleTransform();
        readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Render), glide = new DispatcherTimer(DispatcherPriority.Render),
            watch = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(0.5) };
        static readonly int self = Process.GetCurrentProcess().Id;
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly HashSet<string> off = new HashSet<string>();
        readonly Random random = new Random();
        public event Action? Clicked, Moved, Dropped, Broken;
        Clip? clip;
        BitmapSource? atlas;
        string? atlasFile, cue, work;
        string act = "", mood = "idle";
        int gen, rests, pastime = 4, pastimes;
        bool looped, napping, asleep, running, closed, moved, tucked, fullscreen, shy, lifted;
        double napAt, awayAt, glideAt, cueEnd, began, workFrom, worked, petAfter;
        // The window being worked in (screen pixels) and the pointer's recent passes over the pet, for a rub.
        Native.Rect? spot;
        readonly List<(double t, double x)> rub = new List<(double t, double x)>();
        (int x, int y) from, to;
        Action? then;
        (int x, int y, Native.Rect at)? press;
        IntPtr hwnd;

        public Mascot(string dir, Skin skin, PetPlace place, Func<bool> motion, Func<bool> held, ContextMenu menu, double zoom = 1)
        {
            (Dir, this.skin, this.place, this.motion, this.held, this.zoom) = (dir, skin, place, motion, held, zoom);
            Title = "Deepfall Pet"; Width = Math.Round(skin.Width * zoom); Height = Math.Round(skin.Height * zoom); ContextMenu = menu;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
            Topmost = true; ShowInTaskbar = false; ShowActivated = false;
            RenderOptions.SetBitmapScalingMode(pic, BitmapScalingMode.HighQuality);
            AutomationProperties.SetName(this, "Deepfall desktop pet. Click to type a command.");
            Content = pic;
            pic.RenderTransform = new TransformGroup { Children = { flip, turn } };
            // The tray icon's way: the pet takes the foreground for its menu, so Esc or a click anywhere else closes it.
            // A left click still never activates it; when the menu goes with the pet still in front, the window the
            // user had gets the foreground back.
            var before = IntPtr.Zero;
            ContextMenuOpening += (_, __) => { before = Native.GetForegroundWindow(); if (hwnd != IntPtr.Zero) Native.SetForegroundWindow(hwnd); };
            menu.Closed += (_, __) => Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (before != IntPtr.Zero && before != hwnd && Native.GetForegroundWindow() == hwnd) Native.SetForegroundWindow(before);
                before = IntPtr.Zero;
            }));
            timer.Tick += (_, __) => { timer.Stop(); var next = then; then = null; next?.Invoke(); };
            SourceInitialized += (_, __) => { hwnd = new WindowInteropHelper(this).Handle; Native.ExStyle(hwnd, Native.ExNoActivate | Native.ExToolWindow, 0); };
            // A press moves the pet only past 3 DIP, so a shaky click stays a click; the window follows the pointer until the button is up.
            MouseLeftButtonDown += (_, e) => { var (x, y) = Native.Cursor(); press = (x, y, Bounds); moved = false; CaptureMouse(); e.Handled = true; };
            // Picked up, its legs kick until it is put down; with no button down, the pointer may be rubbing its head.
            MouseMove += (_, e) =>
            {
                if (!(press is (int px, int py, Native.Rect at))) { Felt(e.GetPosition(this)); return; }
                var (x, y) = Native.Cursor();
                if (!moved && Math.Sqrt((x - px) * (x - px) + (y - py) * (y - py)) <= Px(3)) return;
                moved = true;
                if (!lifted) { (lifted, cue, asleep, napAt) = (true, null, false, Now + 180); Retarget(); }
                Move(at.Left + x - px, at.Top + y - py);
                Moved?.Invoke();
            };
            MouseLeftButtonUp += (_, __) =>
            {
                if (press == null) return;
                press = null;
                ReleaseMouseCapture();
                if (moved) { lifted = false; Land(); Retarget(); Moved?.Invoke(); } else { Poke(true); Clicked?.Invoke(); }
            };
            LostMouseCapture += (_, __) => { press = null; if (lifted) { lifted = false; Retarget(); } };
            MouseEnter += (_, __) => Poke();
            MouseLeave += (_, __) => awayAt = Now;
            glide.Interval = TimeSpan.FromMilliseconds(15);
            glide.Tick += (_, __) =>
            {
                var t = Math.Min(1, (Now - glideAt) / 0.18);
                var e = 1 - Math.Pow(1 - t, 3);
                Move((int)Math.Round(from.x + (to.x - from.x) * e), (int)Math.Round(from.y + (to.y - from.y) * e));
                if (t >= 1) glide.Stop();
                Moved?.Invoke();
            };
            watch.Tick += (_, __) => Watch();
            watch.Start();
            IsVisibleChanged += (_, __) => Refresh();
            // A move to a monitor of another scale resizes the window; the saved share puts it back in place.
            DpiChanged += (_, __) => Dispatcher.BeginInvoke(new Action(() => { if (press == null && !closed) Place(); }));
            SystemEvents.SessionSwitch += OnSession;
            SystemEvents.PowerModeChanged += OnPower;
            SystemEvents.DisplaySettingsChanged += OnDisplay;
            napAt = Now + 180;
            Show();
            Place();
            Start(Scene);
        }

        public Native.Rect Bounds { get { Native.GetWindowRect(hwnd, out var r); return r; } }
        // A new size from settings: once the window has it, placed again at its saved share, as after a change of scale.
        public double Zoom
        {
            set
            {
                if (value == zoom || closed) return;
                (zoom, Width, Height) = (value, Math.Round(skin.Width * value), Math.Round(skin.Height * value));
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => { if (press == null && !closed) { Place(); Moved?.Invoke(); } }));
            }
        }
        int Px(double dip) => (int)Math.Round(dip * VisualTreeHelper.GetDpi(this).DpiScaleX);
        void Move(int x, int y) { Native.SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, 0x0001 | 0x0004 | 0x0010); Fade(); }

        public void Dispose()
        {
            if (closed) return;
            closed = true;
            Halt();
            watch.Stop();
            glide.Stop();
            SystemEvents.SessionSwitch -= OnSession;
            SystemEvents.PowerModeChanged -= OnPower;
            SystemEvents.DisplaySettingsChanged -= OnDisplay;
            (pic.Source, atlas, atlasFile, clip) = (null, null, null, null);
            Close();
        }

        // ---- the action: the panel's mood, a task's steps, one-offs for events, gestures, pastimes and sleep ----
        // In a task (`shy`) every click goes through to what is below; the pet fades only while it is over the window being
        // worked in (`over`, screen pixels) and stays clear on an empty part of the desktop.
        public void Update(string act, bool urgent, bool shy, Native.Rect? over)
        {
            if (hwnd != IntPtr.Zero) Native.ExStyle(hwnd, shy ? Native.ExTransparent : 0, shy ? 0 : Native.ExTransparent);
            (this.shy, spot) = (shy, over);
            Fade();
            if (urgent) cue = null;
            if (act != mood)
            {
                if (act == "working") workFrom = Now; else if (mood == "working") (worked, work) = (Now - workFrom, null);
                (mood, asleep, napAt) = (act, false, Now + 180);
            }
            Retarget();
        }
        void Fade() => Opacity = shy && spot is Native.Rect r && Pet.Overlaps(Bounds, r) ? 0.25 : 1;
        // A task's step: typing, the pointer, the blackboard, drawing, the web, carrying files or sweating over an error; one
        // of no kind, or one this skin lacks, is plain working.
        public void Step(string? kind)
        {
            work = kind != null && Skin.Steps.TryGetValue(kind, out var s) && skin.Clips.ContainsKey(s) ? s : null;
            Retarget();
        }
        // A one-off for an event, played once and then back to the mood; a task of 15 s or more that ends well stretches instead.
        public void Flash(string act)
        {
            var longer = act == "done" && (mood == "working" ? Now - workFrom : worked) >= 15 && Has("stretch");
            (worked, napAt) = (0, Now + 180);
            Play(longer ? "stretch" : act);
        }
        // Hover, a click, a drag or the panel opening wakes a sleeping pet, which stretches once it slept, and ends a pastime;
        // all but hover also end being petted. Hiding at an edge, it comes out.
        public void Poke(bool hard = false)
        {
            (napAt, awayAt) = (Now + 180, Now);
            if (asleep) { asleep = false; if (Has("stretch")) Play("stretch"); else Start(Scene); }
            else if (napping) Start(act);
            else if (cue is string c && (c == "eating" || c == "bubble" || hard && c == "petted")) { cue = null; Retarget(); }
            Peek(false);
        }

        double Now => clock.Elapsed.TotalSeconds;
        bool Has(string name) => skin.Clips.ContainsKey(name);
        bool Playing => off.Count == 0 && !napping && IsVisible && motion() && SystemParameters.ClientAreaAnimation;
        // What the mood shows: carried, its legs kick; in a task, the current step; hiding at the left or right edge, peeking
        // round it; at rest, asleep once it fell asleep, the night lamp from 23:00 to 05:00, else idle.
        string Scene
        {
            get
            {
                if (lifted && Has("picked_up")) return "picked_up";
                if (mood == "working") return work ?? "working";
                if (tucked && place.Edge != "top" && Has("peek_side")) return "peek_side";
                if (mood != "idle") return mood;
                if (asleep) return "sleep";
                return Pet.Night(DateTime.Now.Hour) && Has("night_lamp") ? "night_lamp" : "idle";
            }
        }
        // Plays what should show now, except that one step of a task gives way to another only after 1.5 s or a whole round.
        void Retarget()
        {
            var want = cue ?? Scene;
            if (want == act || Pet.Busy(want) && Pet.Busy(act) && Now - began < 1.5 && !looped) return;
            Start(want);
        }
        void Play(string name, double seconds = 0) { (cue, cueEnd) = (name, seconds > 0 ? Now + seconds : 0); Start(name); }
        // A rub over the top half of a pet at rest, out in the open with the panel away: petted for 2.5 s, then 3 s before the next.
        void Felt(Point p)
        {
            var t = Now;
            if (p.Y > ActualHeight / 2 || mood != "idle" || cue != null || held() || tucked || lifted || asleep || t < petAfter || !Has("petted")) { rub.Clear(); return; }
            rub.RemoveAll(s => t - s.t > 1.2);
            rub.Add((t, p.X / zoom));
            if (!Pet.Rubbing(rub)) return;
            rub.Clear();
            (petAfter, napAt) = (t + 2.5 + 3, t + 180);
            Play("petted", 2.5);
        }
        // From the first frame; while it may not move, that frame stands still and a one-off has nothing to play.
        void Start(string name)
        {
            if (closed) return;
            napping = false;
            if (cue == name && !Playing) { cue = null; name = Scene; }
            (act, began, looped) = (name, Now, false);
            Halt();
            running = Playing;
            var c = clip = skin.Clips.TryGetValue(name, out var found) || skin.Clips.TryGetValue(Skin.Fallback(name), out found) ? found : skin.Clips["idle"];
            if (atlasFile == c.File && atlas != null) { Show(0); return; }
            // The action's grid, read off the UI thread; the one before is let go at once.
            (atlas, atlasFile) = (null, null);
            var g = gen;
            Task.Run(() => Decode(c, () => g != gen)).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (closed || g != gen) return;
                if (t.Status != TaskStatus.RanToCompletion) { Failed(); return; }
                (atlas, atlasFile) = (t.Result, c.File);
                Show(0);
            })));
        }
        void Halt() { gen++; timer.Stop(); then = null; }
        // A broken action plays what stands in for it from then on; a broken idle gives up the skin.
        void Failed()
        {
            var shown = Has(act) ? act : Has(Skin.Fallback(act)) ? Skin.Fallback(act) : "idle";
            if (shown == "idle") { Broken?.Invoke(); return; }
            skin.Clips.Remove(shown);
            Start(act);
        }
        void Show(int i)
        {
            if (atlas == null || clip == null) return;
            pic.Source = Cut(atlas, clip, i);
            if (!running) return;
            var last = i == clip.Count - 1;
            if (cue != null && (cueEnd > 0 ? Now >= cueEnd : last)) { Wait(clip.Count > 1 ? clip.Delays[i] : 1, () => { cue = null; Start(Scene); }); return; }
            if (clip.Count <= 1) return;
            // Asleep: still on its last frame, with no timer.
            if (act == "sleep" && last) { napping = true; running = false; return; }
            if (cue == null && Pet.Busy(act) && Scene != act && (Now - began >= 1.5 || looped)) { Start(Scene); return; }
            // A round at rest played: what shows may have changed (the hour, the edge); else rest on its first frame for 12 to
            // 18 seconds, by day now and then a pastime instead, or after three quiet minutes fall asleep (peeking, just stop).
            if (i == 0 && looped && cue == null && (act == "idle" || act == "night_lamp" || act == "peek_side"))
            {
                looped = false;
                if (Now >= napAt)
                {
                    if (act != "peek_side" && Has("sleep")) { asleep = true; Start("sleep"); return; }
                    napping = true; running = false; return;
                }
                if (Scene != act) { Start(Scene); return; }
                var pastime = new[] { "eating", "bubble" }.Where(Has).ToArray();
                if (act == "idle" && pastime.Length > 0 && rests + 1 >= this.pastime)
                {
                    (rests, this.pastime) = (0, random.Next(4, 7));
                    Play(pastime[pastimes++ % pastime.Length]);
                    return;
                }
                rests++;
                Wait(12 + random.NextDouble() * 6, () => Show(1));
                return;
            }
            if (last) looped = true;
            Wait(clip.Delays[i], () => Show(last ? 0 : i + 1));
        }
        void Wait(double seconds, Action next) { then = next; timer.Interval = TimeSpan.FromSeconds(seconds); timer.Start(); }

        // Locked, asleep, disconnected, hidden, Windows' animations off or the user's switch: stop on the frame shown;
        // when all clear, play the current action again.
        public void Refresh()
        {
            if (closed || Playing == running) return;
            if (Playing) { Start(act); return; }
            cue = null;
            Halt();
            running = false;
            if (act != Scene) Start(Scene);
        }
        void OnSession(object? sender, SessionSwitchEventArgs e) => Dispatcher.BeginInvoke(new Action(() =>
        {
            var r = e.Reason;
            Gate("lock", r == SessionSwitchReason.SessionLock, r == SessionSwitchReason.SessionUnlock);
            Gate("console", r == SessionSwitchReason.ConsoleDisconnect || r == SessionSwitchReason.RemoteDisconnect, r == SessionSwitchReason.ConsoleConnect || r == SessionSwitchReason.RemoteConnect);
            Refresh();
        }));
        void OnPower(object? sender, PowerModeChangedEventArgs e) => Dispatcher.BeginInvoke(new Action(() =>
        {
            Gate("sleep", e.Mode == PowerModes.Suspend, e.Mode == PowerModes.Resume);
            Refresh();
        }));
        void OnDisplay(object? sender, EventArgs e) => Dispatcher.BeginInvoke(new Action(() => { if (!closed) Place(); }));
        void Gate(string name, bool on, bool clear) { if (on) off.Add(name); else if (clear) off.Remove(name); }

        // ---- full screen and hiding at an edge, looked at twice a second ----
        // A full-screen video, game or remote desktop in front on the pet's monitor: out of sight, so no frames.
        void Watch()
        {
            var full = FullScreen();
            if (full != fullscreen) { fullscreen = full; if (full) Hide(); else Show(); }
            if (place.Edge != null && !tucked && !full && !IsMouseOver && press == null && !held() && Now - awayAt >= 1.5) Peek(true);
        }
        bool FullScreen()
        {
            var state = Native.NotificationState();
            if (state == 3 || state == 4) return true;
            var front = Native.GetForegroundWindow();
            Native.GetWindowThreadProcessId(front, out var pid);
            if (front == IntPtr.Zero || pid == self || Native.ClassName(front) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;
            Native.GetWindowRect(front, out var r);
            var (screen, _, area, _) = Native.MonitorAt((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
            var pet = Target;
            return Pet.Covers(r, area) && (!Native.Captioned(front) || state == 2) && Native.MonitorAt((pet.Left + pet.Right) / 2, (pet.Top + pet.Bottom) / 2).device == screen;
        }
        // Peeking from its edge: half out of sight, or (hovered, clicked, called or answering) wholly back in view.
        void Peek(bool hide)
        {
            if (place.Edge == null || tucked == hide || hwnd == IntPtr.Zero) return;
            Tuck(hide);
            var (x, y) = Pet.Tuck(Target, Screen().work, place.Edge, hide, Px(4), Has("peek_side"));
            (from, to, glideAt) = ((Bounds.Left, Bounds.Top), (x, y), Now);
            glide.Start();
        }
        void Tuck(bool on)
        {
            tucked = on;
            turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(on && place.Edge == "top" ? 180 : 0, TimeSpan.FromSeconds(0.18)));
            flip.ScaleX = on && place.Edge == "left" && Has("peek_side") ? -1 : 1;
            Retarget();
        }
        // Where it is going: the panel opens beside that, not beside a pet still sliding.
        public Native.Rect Target
        {
            get
            {
                var r = Bounds;
                return glide.IsEnabled ? new Native.Rect { Left = to.x, Top = to.y, Right = to.x + r.Right - r.Left, Bottom = to.y + r.Bottom - r.Top } : r;
            }
        }
        (string device, Native.Rect work, Native.Rect area, bool primary) Screen() =>
            Native.Monitors().FirstOrDefault(s => s.device == place.Screen) is var m && m.device != null ? m : Native.MonitorAt((Bounds.Left + Bounds.Right) / 2, (Bounds.Top + Bounds.Bottom) / 2);

        // ---- the place: the monitor it was last dropped on, at the same share of its work area; with that monitor
        // gone, the main monitor's bottom right above the taskbar, the old place kept for when it comes back ----
        public void Place()
        {
            var r = Bounds;
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            var screens = Native.Monitors();
            var last = screens.FirstOrDefault(s => place.Screen != null && s.device == place.Screen);
            glide.Stop();
            Tuck(false);
            if (last.device != null && place.At.TryGetValue(last.device, out var at) && at?.Length == 2)
            {
                var (x, y) = Pet.Origin(at, w, h, last.work, Px(4));
                Move(x, y);
                if (!held() && !IsMouseOver) Peek(true);
                return;
            }
            var main = screens.FirstOrDefault(s => s.primary);
            if (main.device == null) main = Native.MonitorAt(0, 0);
            Move(main.work.Right - w - Px(16), main.work.Bottom - h - Px(16));
        }
        // Only a drop by the user is remembered, never a placement by the program.
        void Land()
        {
            var r = Bounds;
            var s = Native.MonitorAt((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
            var (x, y) = Pet.Snap(r, s.work, Px(4), Px(24 * zoom));
            Move(x, y);
            place.At[s.device] = Pet.Share(x, y, r.Right - r.Left, r.Bottom - r.Top, s.work, Px(4));
            (place.Screen, place.Edge) = (s.device, Pet.Edge(r, s.work, Px(24 * zoom)));
            Tuck(false);
            Dropped?.Invoke();
            Peek(true);
        }

        // ---- pictures ----
        // The grid, checked to hold every cell, read on a worker thread and shown on the UI thread. A decoder's frame,
        // even frozen, still asks its decoder (bound to the worker thread) whenever it is frozen into a cut frame, so
        // only its pixels leave here: copied once, in the premultiplied BGRA the screen draws, into a frozen bitmap of
        // their own. The built-in WebP goes through libwebp into the same kind of grid; a newer action stops it between frames.
        public static BitmapSource Decode(Clip c, Func<bool>? stale = null)
        {
            if (c.File.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)) return WebP.Grid(c, stale);
            using var f = File.OpenRead(c.File);
            var b = new PngBitmapDecoder(f, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            var (x, y, w, h) = c.Cell(c.Count - 1);
            if (b.PixelWidth < x + w || b.PixelHeight < y + h) throw new Refusal("The grid is larger than the image.");
            var pixels = new byte[b.PixelWidth * b.PixelHeight * 4];
            new FormatConvertedBitmap(b, PixelFormats.Pbgra32, null, 0).CopyPixels(pixels, b.PixelWidth * 4, 0);
            var grid = BitmapSource.Create(b.PixelWidth, b.PixelHeight, b.DpiX, b.DpiY, PixelFormats.Pbgra32, null, pixels, b.PixelWidth * 4);
            grid.Freeze();
            return grid;
        }
        public static BitmapSource Cut(BitmapSource atlas, Clip c, int i)
        {
            var (x, y, w, h) = c.Cell(i);
            var frame = new CroppedBitmap(atlas, new Int32Rect(x, y, w, h));
            frame.Freeze();
            return frame;
        }
        // A community pet.json's atlas, in any format this Windows can read (WebP only with Microsoft's WebP Image Extensions),
        // cut into one PNG strip per action in the staging folder.
        public static void CutClassic(string path, int tall, string stage)
        {
            BitmapSource sheet;
            try { using var f = File.OpenRead(path); sheet = BitmapDecoder.Create(f, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0]; }
            catch (Exception e) when (!(e is Refusal)) { throw new Refusal("This PC cannot read the sprite sheet. Install Microsoft's \"WebP Image Extensions\" from the Microsoft Store to use WebP sprite sheets, or convert the sheet to PNG."); }
            if (sheet.PixelWidth != 1536 || sheet.PixelHeight != tall) throw new Refusal("The sprite sheet in pet.json must be 1536×" + tall + " pixels.");
            foreach (var (act, row, ms) in Shelf.Classic)
            {
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(new CroppedBitmap(sheet, new Int32Rect(0, row * 208, 192 * ms.Length, 208))));
                using var o = File.Create(Path.Combine(stage, act + ".png"));
                png.Save(o);
            }
        }
    }
}
