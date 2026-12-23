// The floating panel, a glass capsule like the Mac's (charcoal in the dark theme, frosted white in the light one):
// the whale, one to four lines of input with history, then voice, stop, settings and fold. Status and the reply open
// below it in the same card. The capsule's round ends and soft shadow need a transparent window; it is small, so
// drawing it costs little. Its colours are the theme's resources (Look), so a theme switch repaints it in place.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Newtonsoft.Json.Linq;
using Ui = Wpf.Ui.Controls;

namespace Deepfall
{
    sealed class PanelWindow : Window
    {
        readonly EventWaitHandle showSignal;
        readonly Prefs prefs = Prefs.Load();
        readonly Host host;
        readonly Hotkey hotkey = new Hotkey();
        readonly TextBlock status = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap, LineHeight = 20 };
        readonly TextBlock hint = new TextBlock { FontSize = 14.5, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        readonly Ellipse dot = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(1, 6, 10, 0), VerticalAlignment = VerticalAlignment.Top };
        readonly DropShadowEffect glow = new DropShadowEffect { ShadowDepth = 0, BlurRadius = 10, Opacity = 0.9 };
        // The theme's own text box template stays out: a bare caret and text on the capsule.
        readonly TextBox input = new TextBox { Style = new Style(typeof(TextBox)), MinLines = 1, MaxLines = 4, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, FontSize = 14.5,
            Padding = new Thickness(0), Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, SelectionBrush = new SolidColorBrush(Look.Accent) };
        readonly TextBox reply = new TextBox { Style = new Style(typeof(TextBox)), IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontSize = 14.5, Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), Padding = new Thickness(0), MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0), SelectionBrush = new SolidColorBrush(Look.Accent) };
        readonly StackPanel more = new StackPanel { Margin = new Thickness(4, 0, 10, 14), Visibility = Visibility.Collapsed };
        readonly DockPanel statusRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        readonly Ui.Button mic, stop;
        // The card with its shadow margin, scaled whole by the panel's size (#618): WPF lays text and icons out again at that size.
        readonly Grid shell = new Grid();
        string breath = "";
        bool warned;
        Tray? tray;
        Settings? settings;
        Voice? voice;
        readonly Queue<byte[]> heard = new Queue<byte[]>();
        string? pending, notice;
        int pendingBytes, browsing = -1;
        // The host's view: phase, detail, the step's target app, and a handoff to the user's own input.
        string phase = "off", detail = "Ready when you are";
        string? target, yieldId;
        int yields;
        bool speech, waiting, hostUp;
        uint lastInput;
        double lastActivity;
        IntPtr previous;
        readonly Stopwatch clock = Stopwatch.StartNew();
        public JObject State = new JObject();
        public Prefs Prefs => prefs;
        public JArray Blocked = new JArray();
        public bool Animations = true;
        // The runtime's preparation or a failure to start, until the host answers: shown with cancel and retry on the account page.
        public string? Prep;
        bool Working => phase == "active" || phase == "stopping" || phase == "blocked" || yieldId != null;
        // The pet, when the look is not the capsule; a line sent with no answer yet; whether the panel had nothing to show.
        Mascot? pet;
        bool submitted, wasEmpty = true, wasWorking;
        // The window being worked in, while the heartbeat knows it (#586 targetBounds), for the pet to keep out of its way.
        Native.Rect? spot;
        readonly HashSet<string> unreadable = new HashSet<string>();
        readonly DispatcherTimer finished = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        // While a task runs: its step and start, and a once-a-second redraw of the time in the input's hint; stopped when idle.
        readonly DispatcherTimer tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        int steps;
        double? started;

        public PanelWindow(EventWaitHandle showSignal)
        {
            this.showSignal = showSignal;
            host = new Host(SynchronizationContext.Current!);
            Title = "Deepfall";
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize; Topmost = true; ShowInTaskbar = false;
            FontFamily = Look.Font;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            Look.Use(status, TextBlock.ForegroundProperty, Look.Dim);
            Look.Use(hint, TextBlock.ForegroundProperty, Look.Quiet);
            Look.Use(Look.Use(input, Control.ForegroundProperty, Look.Text), TextBoxBase.CaretBrushProperty, Look.Listen);
            Look.Use(reply, Control.ForegroundProperty, Look.Text);
            mic = Look.Round(Ui.SymbolRegular.Mic24, "Voice (continuous listening; sends after a pause)", ToggleVoice);
            stop = Look.Round(Ui.SymbolRegular.RecordStop24, "Stop Current Task", StopTask);
            // One row: whale, name, input (its hint behind it when empty), then the buttons.
            var field = new Grid { Margin = new Thickness(0, 11, 6, 11) };
            field.Children.Add(hint);
            field.Children.Add(input);
            var bar = new DockPanel { LastChildFill = true, MinHeight = 46 };
            var whale = Look.Whale(17);
            whale.Margin = new Thickness(4, 0, 10, 0);
            var name = Look.Use(new TextBlock { Text = "Deepfall", FontSize = 14.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) }, TextBlock.ForegroundProperty, Look.Text);
            foreach (var e in new UIElement[] { whale, name }) { DockPanel.SetDock(e, Dock.Left); bar.Children.Add(e); }
            foreach (var b in new[] { Look.Round(Ui.SymbolRegular.ChevronUp24, "Collapse", Collapse), Look.Round(Ui.SymbolRegular.Settings24, "Settings", FromGear), stop, mic })
            { b.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(b, Dock.Right); bar.Children.Add(b); }
            bar.Children.Add(field);
            // Below the capsule, in the same card: a status line with its coloured dot, then the reply.
            DockPanel.SetDock(dot, Dock.Left);
            statusRow.Children.Add(dot);
            statusRow.Children.Add(status);
            more.Children.Add(Look.Use(new Border { Height = 1 }, Border.BackgroundProperty, Look.Line));
            more.Children.Add(statusRow);
            more.Children.Add(reply);
            var root = new StackPanel();
            root.Children.Add(bar);
            root.Children.Add(more);
            // The shadow sits on its own layer behind the card, so the text never goes through the effect.
            var radius = new CornerRadius(23);
            shell.Children.Add(Look.Use(Look.Use(new Border { CornerRadius = radius }, Border.BackgroundProperty, Look.Base), UIElement.EffectProperty, Look.Shadow));
            var card = new Border { Child = root, Padding = new Thickness(12, 0, 7, 0), CornerRadius = radius, BorderThickness = new Thickness(1) };
            shell.Children.Add(Look.Use(Look.Use(card, Border.BackgroundProperty, Look.Card), Border.BorderBrushProperty, Look.Edge));
            shell.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed && pet == null) DragMove(); };
            Content = shell;
            Resize();
            input.TextChanged += (_, __) => hint.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
            input.PreviewKeyDown += OnKey;
            Closing += (_, e) => { e.Cancel = true; Collapse(); };
            // Beside the pet, a card that grows or moves to another monitor's scale is placed again; one with nothing left to show goes.
            SizeChanged += (_, __) => Anchor();
            Deactivated += (_, __) => Render();
            finished.Tick += (_, __) => { finished.Stop(); if (notice == "Done") { notice = null; Render(); } };
            tick.Tick += (_, __) => Render();
            host.Message += OnMessage;
            host.Failed += text => { hostUp = false; phase = "off"; Say(text + " You can click Restart Background in the tray menu.", true); Prep = text; settings?.Prep(); };
            host.Progress += text => { Say(text); Prep = text; settings?.Prep(); };
            hotkey.Pressed += OnHotkey;
            // Locking the screen pauses a running task, as on the Mac.
            SystemEvents.SessionSwitch += (_, e) => { if (e.Reason == SessionSwitchReason.SessionLock && Working) host.Send(new { action = "pause" }); };
            // Following Windows: its light or dark switch for apps arrives as a general preference change.
            SystemEvents.UserPreferenceChanged += (_, e) => { if (e.Category == UserPreferenceCategory.General) Dispatcher.BeginInvoke(new Action(ApplyTheme)); };
            new DispatcherTimer(TimeSpan.FromMilliseconds(80), DispatcherPriority.Background, (_, __) => WatchInput(), Dispatcher).Start();
            // Not while the runtime or the plugin is being prepared.
            new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.Background, (_, __) => { if (Updates.Pending && hostUp && !Working && !IsVisible) Updates.Apply(host); }, Dispatcher).Start();
        }

        public void Boot()
        {
            tray = new Tray(this);
            Dress();
            if (!hotkey.Register(prefs.Hotkey)) Say("The shortcut " + prefs.Hotkey + " is already in use by another app. Choose a different one in Settings.", true);
            var signal = new Thread(() => { while (true) { showSignal.WaitOne(); Dispatcher.BeginInvoke(new Action(() => Toggle(true))); } }) { IsBackground = true };
            signal.Start();
            Say("Preparing…"); Prep = "Preparing…";
            host.Start();
            Toggle(true);
            // Start at sign-in in the installed app as last chosen; a file from before the choice was kept takes what is set now.
            if (Autostart.Installed)
            {
                prefs.StartAtSignIn ??= !prefs.Onboarded || Autostart.On;
                if (prefs.StartAtSignIn == true && !Autostart.On) Autostart.Set(true);
            }
            // The first start: connect the account, then the shortcut.
            if (!prefs.Onboarded) { prefs.Onboarded = true; OpenSettings("account"); }
            prefs.Save();
            var later = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            later.Tick += async (_, __) => { later.Interval = TimeSpan.FromHours(6); try { await Updates.Check(); } catch { } };
            later.Start();
        }

        // ---- showing and hiding ----
        public void Toggle(bool show)
        {
            if (IsVisible && !show) { Collapse(); return; }
            var front = Native.GetForegroundWindow();
            if (front != new WindowInteropHelper(this).Handle) previous = front;
            if (!IsVisible) { Show(); if (pet == null) PlaceTop(); }
            pet?.Poke(true);
            Anchor();
            Activate();
            input.Focus();
            if (hostUp) host.Send(new { action = "shown" });
        }
        // Top centre of the screen under the pointer, in that monitor's own pixels.
        void PlaceTop()
        {
            var area = Native.WorkAreaUnderPointer();
            var hwnd = new WindowInteropHelper(this).Handle;
            Native.GetWindowRect(hwnd, out var r);
            Native.SetWindowPos(hwnd, IntPtr.Zero, area.Left + (area.Right - area.Left - (r.Right - r.Left)) / 2, area.Top + (area.Bottom - area.Top) / 12, 0, 0, 0x0001 | 0x0004 | 0x0010);
        }
        void Collapse() { CancelVoice(); Hide(); }
        void OnHotkey()
        {
            if (IsVisible && IsActive && voice != null) { Collapse(); return; }
            if (IsVisible && IsActive) { ToggleVoice(); return; }
            Toggle(true);
            if (speech && voice == null) StartVoice();
        }

        // ---- typing ----
        void OnKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { Collapse(); e.Handled = true; }
            else if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) { Submit(input.Text, false); e.Handled = true; }
            else if ((e.Key == Key.Up && input.GetLineIndexFromCharacterIndex(input.CaretIndex) == 0 || e.Key == Key.Down && input.GetLineIndexFromCharacterIndex(input.CaretIndex) == input.LineCount - 1)
                && prefs.History.Count > 0 && (input.Text.Length == 0 || browsing >= 0))
            {
                browsing = e.Key == Key.Up ? (browsing < 0 ? prefs.History.Count - 1 : Math.Max(0, browsing - 1)) : browsing + 1;
                if (browsing >= prefs.History.Count) { browsing = -1; input.Text = ""; } else input.Text = prefs.History[browsing];
                input.CaretIndex = input.Text.Length;
                e.Handled = true;
            }
            else if (e.Key != Key.Up && e.Key != Key.Down) browsing = -1;
        }

        void Submit(string text, bool spoken)
        {
            text = text.Trim();
            if (text.Length == 0) return;
            if (!hostUp) { Say("The background service isn't ready yet. Wait a moment and try again.", true); return; }
            if (!spoken) { input.Clear(); browsing = -1; }
            prefs.History.Remove(text);
            prefs.History.Add(text);
            if (prefs.History.Count > 50) prefs.History.RemoveAt(0);
            prefs.Save();
            reply.Visibility = Visibility.Collapsed;
            submitted = true;
            host.Send(new { action = "submit", text });
            // Hand the foreground back: DSH's helper may need it, and the user's window is the default target.
            Native.AllowSetForegroundWindow(Native.AsfwAny);
            if (previous != IntPtr.Zero && voice == null) Native.SetForegroundWindow(previous);
        }
        public void StopTask() { CancelVoice(); host.Send(new { action = "stop" }); }
        public void Continue() { if (yieldId != null) host.Send(new { action = "idle", id = yieldId }); }

        // ---- voice: tap once, speak, pauses send ----
        void ToggleVoice() { if (voice != null) { CancelVoice(); Render(); } else StartVoice(); }
        void StartVoice()
        {
            if (!speech) { Say("Voice isn't ready yet. Try the microphone again in a moment."); return; }
            if (!Voice.HasMicrophone()) { input.Focus(); Say("No microphone found. You can type to me instead."); return; }
            var v = new Voice(SynchronizationContext.Current!);
            v.Gate.Utterance += audio =>
            {
                if (voice != v || !IsVisible) return;
                if (heard.Count >= 2) { CancelVoice(); Say("That was too fast for me to follow, so I turned off the microphone. The remaining phrases were not processed."); return; }
                heard.Enqueue(audio);
                TranscribeNext();
            };
            v.Lost += () => { if (voice == v) { CancelVoice(); Say("Your headphones or microphone disconnected, so I turned off the microphone. Reconnect it and press the shortcut again."); } };
            v.Silent += () => { if (voice == v) { CancelVoice(); Say("The microphone isn't picking up any sound, so I turned it off. Check that your headset is on, or choose a different default microphone in Windows sound settings.", true); } };
            v.Changed += Render;
            v.Gate.SpeakingChanged += _ => Render();
            try { v.Start(); }
            catch (Exception e) when (e is UnauthorizedAccessException || (e as COMException)?.ErrorCode == unchecked((int)0x80070005))
            { v.Dispose(); Say("Microphone access is off. Go to Settings › Privacy & security › Microphone, turn on \"Let desktop apps access your microphone\", or just type instead.", true); return; }
            catch { v.Dispose(); Say("Couldn't open the microphone. You can type to me instead."); return; }
            voice = v;
            notice = null;
            host.Send(new { action = "shown" });
            Render();
        }
        void TranscribeNext()
        {
            if (voice == null || pending != null || heard.Count == 0) return;
            var audio = heard.Dequeue();
            string path;
            try { path = Wav.Save(audio, Paths.Voice); } catch { CancelVoice(); Say("The recording wasn't ready, so I turned off the microphone."); return; }
            pendingBytes = audio.Length;
            pending = Guid.NewGuid().ToString();
            Render();
            host.Send(new { action = "voice", text = path, id = pending });
        }
        void CancelVoice()
        {
            voice?.Dispose();
            voice = null;
            heard.Clear();
            if (pending != null) { pending = null; host.Send(new { action = "voiceCancel" }); }
        }

        // ---- the host's messages ----
        void OnMessage(JObject m)
        {
            var text = (string?)m["text"] ?? "";
            var type = (string?)m["type"];
            // A line counts as sent until the host answers it, as on the Mac.
            if (m["stopped"]?.Value<bool>() == true || type == "done" || type == "unsent" || (type == "reply" || type == "error") && text.Length > 0) submitted = false;
            else if (type == "status") submitted = m["next"]?.Value<bool>() == true || submitted && (string?)m["phase"] != "active";
            // Beside the pet, a task starting, any answer, a problem or a done receipt opens the panel without taking the keyboard.
            if (pet != null && (type == "reply" || type == "error") && text.Length > 0) Pop();
            if (type == "error" && text.Length > 0) pet?.Flash("wait");
            if (type == "done" && pet != null) { pet.Flash("done"); Pop(); finished.Stop(); finished.Start(); }
            // A task that ran and ended well cheers with its answer too, as on the Mac.
            if (type == "reply" && m["cheer"]?.Value<bool>() == true) pet?.Flash("done");
            switch (type)
            {
                case "status":
                    hostUp = true;
                    if (Prep != null) { Prep = null; settings?.Prep(); }
                    waiting = false;
                    var id = (string?)m["yieldId"];
                    if (id != yieldId) { yieldId = id; lastActivity = clock.Elapsed.TotalSeconds; }
                    phase = (string?)m["phase"] ?? phase; detail = (string?)m["detail"] ?? detail; target = (string?)m["target"] ?? target; yields = (int?)m["yields"] ?? 0;
                    if (!Working) target = null;
                    if (phase != "active") { tick.Stop(); started = null; } else if (!tick.IsEnabled) { started ??= clock.Elapsed.TotalSeconds; tick.Start(); }
                    notice = null;
                    if (pet != null && Working && !wasWorking) Pop();
                    wasWorking = Working;
                    Render();
                    break;
                case "reply": if (text.Length > 0) ShowReply(text, false); else if (m["stopped"]?.Value<bool>() == true) Say("Stopped."); break;
                case "done": Say("Done"); break;
                // A session that never opened (no key, no account) leaves nothing running, as the Mac panel takes it.
                case "error": if (detail.StartsWith("Connecting to ", StringComparison.Ordinal)) phase = "off"; ShowReply(text, true); break;
                case "unsent": if (input.Text.Length == 0) input.Text = text; Say("That message wasn't sent and is still in the input box.", true); break;
                case "voice":
                    if ((string?)m["id"] != pending || voice == null || !IsVisible) return;
                    pending = null;
                    if (m["error"]?.Value<bool>() == true) { CancelVoice(); ShowReply(text, true); return; }
                    // At least 0.8 s of speech that came back empty: say so; a cough stays quiet.
                    if (text.Length == 0) { if (pendingBytes >= 25600) Say("I didn't catch that. Try again."); else Render(); }
                    else { Submit(text, true); Say("Heard: " + text); }
                    TranscribeNext();
                    break;
                case "state": State = m; hostUp = true; Prep = null; settings?.Refresh(); break;
                case "blocklist": Blocked = m["apps"] as JArray ?? new JArray(); settings?.Refresh(); break;
                case "found": settings?.Found(m["items"] as JArray ?? new JArray()); break;
                case "animations": Animations = m["on"]?.Value<bool>() ?? true; settings?.Refresh(); break;
                case "speech": speech = m["on"]?.Value<bool>() == true; hostUp = true; Render(); break;
                case "trace":
                    var beat = (string?)m["beat"];
                    var was = spot;
                    if (m["reset"]?.Value<bool>() == true) { spot = null; steps = 0; started = clock.Elapsed.TotalSeconds; }
                    steps = (int?)m["step"] ?? steps;
                    if (Pet.Bounds(m["targetBounds"]) is Native.Rect bounds) spot = bounds;
                    // For the pet (#586): the step's kind.
                    if ((string?)m["kind"] == "step" || m["actionKind"] != null) pet?.Step((string?)m["actionKind"]);
                    var beating = !string.IsNullOrEmpty(beat) && phase == "active";
                    if (beating) detail = beat!;
                    if (beating || !Equals(was, spot)) Render();
                    break;
                case "restart": host.Restart(); break;
            }
        }

        void Say(string text, bool warn = false) { notice = text; warned = warn; Render(); }
        void ShowReply(string text, bool warn) { reply.Text = text; Look.Use(reply, Control.ForegroundProperty, warn ? Look.Warm : Look.Text); reply.Visibility = Visibility.Visible; Render(); }
        void Render()
        {
            if (pet != null)
            {
                var (act, urgent) = Pet.Mood(phase, yieldId != null, voice?.Gate.Speaking == true, pending != null || heard.Count > 0, submitted, Updates.Pending, voice != null);
                pet.Update(act, urgent, Working, spot);
            }
            stop.Visibility = Working ? Visibility.Visible : Visibility.Collapsed;
            Look.Use(mic, Control.ForegroundProperty, voice != null ? Look.Listen : Look.Dim);
            var listening = pending != null ? "Transcribing" : voice == null ? null : !voice.Ready ? "Preparing…" : voice.Gate.Speaking ? "Listening to you…" : "Listening";
            var aside = yieldId != null ? (yields >= 4 ? "Waiting until you're free — click Continue Task in the tray" : "You're busy — I'll resume after a few seconds without input") : null;
            var busy = Working || phase == "paused";
            var t = (int)(clock.Elapsed.TotalSeconds - (started ?? 0));
            hint.Text = phase == "active" && started != null ? (steps > 0 ? "Step " + steps + " · " : "") + "Elapsed " + (t < 60 ? t + "s" : t / 60 + "m " + (t % 60).ToString("00") + "s")
                : "Click to type, or press " + prefs.Hotkey + " to talk";
            status.Text = listening ?? aside ?? notice ?? (busy ? detail : "");
            // The dot speaks the Mac's language: cyan listening, blue breathing at work, amber aside, warm on a problem.
            var warn = listening == null && aside == null && notice != null && warned;
            Look.Use(status, TextBlock.ForegroundProperty, warn ? Look.Warm : Look.Dim);
            var fill = listening != null ? (pending != null ? Look.Busy : voice!.Ready ? Look.Listen : Look.Quiet) : aside != null ? Look.Aside : warn ? Look.Warm : busy && notice == null ? Look.Busy : Look.Quiet;
            Look.Use(dot, Shape.FillProperty, fill);
            dot.Effect = fill == Look.Listen ? glow : null;
            glow.Color = Look.Of(Look.Listen);
            var mode = listening == "Preparing…" ? "ready" : pending != null || (busy && listening == null && aside == null && notice == null && phase == "active") ? "busy" : voice?.Gate.Speaking == true ? "voice" : "";
            if (mode != breath) { breath = mode; Look.Breathe(dot, mode == "ready" ? 1.2 : mode == "busy" ? 0.9 : mode == "voice" ? 0.45 : 0); }
            statusRow.Visibility = status.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            more.Visibility = statusRow.Visibility == Visibility.Visible || reply.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
            // With the pet on screen, a panel that has just run out of things to show goes away and the pet stays alone.
            var empty = pet != null && !IsActive && input.Text.Length == 0 && voice == null && !Working && !submitted && more.Visibility == Visibility.Collapsed;
            if (empty && !wasEmpty && IsVisible) Hide();
            wasEmpty = empty;
        }

        // ---- the look: Bluebell by default, the capsule, or an imported skin ----
        // The capsule creates nothing and reads nothing. A skin that cannot show even its idle leaves the capsule, said once.
        void Dress()
        {
            var dir = Shelf.Folder(prefs.Appearance);
            if (pet != null && pet.Dir == dir) return;
            pet?.Dispose();
            pet = null;
            var skin = dir == null ? null : Skin.Load(dir, dir == Shelf.Builtin);
            if (dir != null && skin == null) Unreadable(dir);
            else if (skin != null)
            {
                var p = pet = new Mascot(dir!, skin, prefs.MascotPos, () => prefs.MascotAnimate, () => IsVisible, Menus.Build(this), Prefs.Zoom(Prefs.PetSizes, prefs.MascotSize));
                p.Clicked += () => Toggle(true);
                p.Moved += Anchor;
                p.Dropped += () => prefs.Save();
                p.Broken += () => { if (pet != p) return; pet = null; p.Dispose(); Unreadable(p.Dir); };
                wasEmpty = false;
            }
            else if (IsVisible) PlaceTop();
            Render();
        }
        void Unreadable(string dir) { if (unreadable.Add(dir)) Say("This desktop pet could not be read. Using the compact capsule for now.", true); else Render(); }
        // Beside the pet without taking the keyboard.
        void Pop()
        {
            pet!.Poke(true);
            if (!IsVisible) { ShowActivated = false; Show(); ShowActivated = true; }
            Anchor();
        }
        // The card (18 DIP inside its window, for the shadow) above or below the pet, whole on its monitor and clear of it.
        void Anchor()
        {
            if (pet == null || !IsVisible) return;
            var hwnd = new WindowInteropHelper(this).Handle;
            Native.GetWindowRect(hwnd, out var r);
            var p = pet.Target;
            var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            var inset = (int)Math.Round(18 * Prefs.Zoom(Prefs.BarSizes, prefs.BarSize) * scale);
            var (x, y) = Pet.Anchor(r.Right - r.Left - 2 * inset, r.Bottom - r.Top - 2 * inset, p, Native.MonitorAt((p.Left + p.Right) / 2, (p.Top + p.Bottom) / 2).work,
                (int)Math.Round(4 * scale), (int)Math.Round(8 * scale));
            if (x - inset != r.Left || y - inset != r.Top) Native.SetWindowPos(hwnd, IntPtr.Zero, x - inset, y - inset, 0, 0, 0x0001 | 0x0004 | 0x0010);
        }
        public bool PetOn => prefs.Appearance != "capsule";
        public string Appearance => prefs.Appearance;
        public void SetLook(string look) { prefs.Appearance = look; prefs.Save(); Dress(); settings?.Refresh(); }
        public void ToggleLook() => SetLook(PetOn ? "capsule" : "bluebell");
        public bool Motion { get => prefs.MascotAnimate; set { prefs.MascotAnimate = value; prefs.Save(); pet?.Refresh(); } }
        // The sizes from settings (#618), at once: the pet's window, and the panel scaled whole, 520 DIP wide at standard.
        public string PetSize { get => prefs.MascotSize is string v && Prefs.PetSizes.ContainsKey(v) ? v : "standard"; set { prefs.MascotSize = value; prefs.Save(); if (pet != null) pet.Zoom = Prefs.Zoom(Prefs.PetSizes, value); } }
        public string BarSize { get => prefs.BarSize is string v && Prefs.BarSizes.ContainsKey(v) ? v : "standard"; set { prefs.BarSize = value; prefs.Save(); Resize(); } }
        void Resize()
        {
            var z = Prefs.Zoom(Prefs.BarSizes, prefs.BarSize);
            // The margin sits outside the transform, so it is scaled here with the window, as the anchor's inset is.
            (shell.LayoutTransform, shell.Margin) = (z == 1 ? Transform.Identity : new ScaleTransform(z, z), new Thickness(18 * z));
            // The capsule on screen keeps its centre, wherever it was put; beside the pet, Anchor places it again.
            var w = (520 + 2 * 18) * z;
            if (pet == null && IsVisible) Left -= (w - Width) / 2;
            Width = w;
        }
        // What am I up to from the menu: sent like a typed line, leaving any draft in the box.
        public void Glance() => Submit(Pet.GlanceLine, true);
        public bool CanContinue => yieldId != null;
        public bool CanStop => Working || phase == "paused";

        // ---- yielding to the user's own keyboard and mouse ----
        // GetLastInputInfo says some input came; it counts only in the step's target app in front.
        void WatchInput()
        {
            if (!Working) { waiting = false; return; }
            var tick = Native.LastInputTick();
            var fresh = tick != lastInput;
            lastInput = tick;
            var now = clock.Elapsed.TotalSeconds;
            if (waiting || IsActive || pending != null) { if (fresh) lastActivity = now; return; }
            var mine = target == null ? (bool?)null : Target.Matches(target, FrontNames());
            if (yieldId != null)
            {
                if (fresh && mine != false) lastActivity = now;
                var quiet = 3 * (1 << Math.Max(0, Math.Min(yields, 3) - 1));
                if (yields < 4 && now - lastActivity >= quiet) { waiting = true; host.Send(new { action = "idle", id = yieldId }); }
            }
            else if (fresh && mine == true && phase == "active") { waiting = true; host.Send(new { action = "activity" }); }
        }
        static int frontPid;
        static string?[] frontNames = new string?[0];
        static string?[] FrontNames()
        {
            Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out var pid);
            if (pid == frontPid) return frontNames;
            frontPid = pid;
            try
            {
                using var p = Process.GetProcessById(pid);
                var path = p.MainModule?.FileName;
                return frontNames = new[] { p.ProcessName, p.ProcessName + ".exe", path, path == null ? null : FileVersionInfo.GetVersionInfo(path).FileDescription };
            }
            catch { return frontNames = new string?[0]; }
        }

        // ---- settings, restart, quit ----
        public void OpenSettings(string? tab)
        {
            var fresh = settings == null;
            if (settings == null) { settings = new Settings(this); settings.Closed += (_, __) => settings = null; }
            settings.Show(tab);
            if (fresh && IsVisible) settings.Below(this);
            if (hostUp) host.Send(new { action = "settings" });
        }
        // The gear: an old hint or answer folds away first, so the panel stays one capsule above the settings window.
        void FromGear()
        {
            if (!Working && voice == null) { notice = null; reply.Visibility = Visibility.Collapsed; Render(); UpdateLayout(); }
            OpenSettings(null);
        }

        // ---- the theme: follow Windows (the default), light or dark, switched in place ----
        public string ThemeChoice => Theme.Normalize(prefs.Theme);
        public void SetTheme(string choice) { prefs.Theme = Theme.Normalize(choice); prefs.Save(); ApplyTheme(); }
        void ApplyTheme() { Look.Theme(Theme.IsDark(prefs.Theme, Look.AppsUseLightTheme()), settings); Render(); }
        public void Send(object message) => host.Send(message);
        public bool SetHotkey(string gesture)
        {
            if (!hotkey.Register(gesture)) { hotkey.Register(prefs.Hotkey); return false; }
            prefs.Hotkey = gesture; prefs.Save(); Render();
            return true;
        }
        public string HotkeyText => prefs.Hotkey;
        public void SetAutostart(bool on) { Autostart.Set(on); prefs.StartAtSignIn = on; prefs.Save(); }
        public void RestartHost() { hostUp = false; phase = "off"; State = new JObject(); Say("Restarting the background service…"); host.Restart(); }
        // The plugin reads this small file from DSH_HOME; the API key itself never enters the file.
        public void WriteModelConfig()
        {
            System.IO.Directory.CreateDirectory(Paths.Home);
            var router = Prefs.Provider == "ninerouter";
            var config = new JObject
            {
                ["provider"] = router ? "ninerouter" : "deepseek",
                ["model"] = router ? Prefs.RouterModelId : "deepseek-flash",
                ["baseURL"] = Prefs.RouterUrl,
            };
            if (router && Prefs.RouterProfile != null) config["profile"] = Prefs.RouterProfile;
            System.IO.File.WriteAllText(System.IO.Path.Combine(Paths.Home, "deepfall-model.json"), config.ToString(Newtonsoft.Json.Formatting.Indented));
        }
        public void CancelPrepare() => host.Cancel();
        public void Quit()
        {
            pet?.Dispose();
            CancelVoice();
            host.Stop();
            hotkey.Dispose();
            tray?.Dispose();
            Application.Current.Shutdown();
        }
    }
}
