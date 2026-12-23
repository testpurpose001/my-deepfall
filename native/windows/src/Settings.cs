// Settings and the first-start guide in one window: shortcut and start at sign-in, the DeepSeek key,
// the block list picked from DSH's own app catalog, the theme and pointer animations, and about/update/uninstall.
// Windows 11's own window (Mica, round corners, a title bar in the theme) with a side list of pages and cards, as on the Mac.
using System;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Newtonsoft.Json.Linq;
using Ui = Wpf.Ui.Controls;

namespace Deepfall
{
    sealed class Settings : Ui.FluentWindow
    {
        readonly PanelWindow panel;
        readonly ListBox nav = new ListBox { Margin = new Thickness(12, 4, 8, 12), BorderThickness = new Thickness(0), Background = Brushes.Transparent, ItemContainerStyle = Pill(typeof(ListBoxItem), ListBoxItem.IsSelectedProperty, 8) };
        readonly ContentControl page = new ContentControl();
        readonly Ui.TextBox hotkey = new Ui.TextBox { IsReadOnly = true, Width = 180, ClearButtonEnabled = false, TextAlignment = TextAlignment.Center, Cursor = Cursors.Hand };
        readonly Ui.ToggleSwitch autostart = new Ui.ToggleSwitch(), animations = new Ui.ToggleSwitch();
        readonly TextBlock account = Note("");
        readonly Ui.InfoBar welcome = new Ui.InfoBar { Title = "Welcome to Deepfall", Message = "Connect DeepSeek first: enter your API key and select Verify and Save. Then press the wake shortcut to bring up the panel and speak or type.",
            IsOpen = true, IsClosable = false, Severity = Ui.InfoBarSeverity.Informational, Margin = new Thickness(0, 0, 0, 12) };
        readonly Ui.PasswordBox key = new Ui.PasswordBox { PlaceholderText = "sk-…", Margin = new Thickness(0, 12, 0, 12) };
        // The runtime's preparation (or a failure to start) as the status line has it, with cancel and retry.
        readonly TextBlock prep = Note("");
        readonly Ui.CardControl prepCard;
        readonly StackPanel blocked = new StackPanel(), found = new StackPanel();
        readonly Ui.TextBox search = new Ui.TextBox { PlaceholderText = "Enter an app name, such as Calculator or Notepad", Icon = Look.Icon(Ui.SymbolRegular.Search24), Height = 36, VerticalContentAlignment = VerticalAlignment.Center };
        readonly Ui.InfoBar note = new Ui.InfoBar { IsOpen = false, IsClosable = true, Severity = Ui.InfoBarSeverity.Informational, Margin = new Thickness(28, 0, 28, 16) };
        // The theme as three segments in one track: follow Windows, light, dark; the pet's and the panel's sizes the same way (#618).
        readonly (string choice, RadioButton button)[] themes = Segments("theme", (Theme.Follow, "Follow System"), (Theme.Light, "Light"), (Theme.Dark, "Dark")),
            petSizes = Segments("pet", ("small", "Small"), ("standard", "Standard"), ("large", "Large")), barSizes = Segments("bar", ("compact", "Compact"), ("standard", "Standard"), ("large", "Large"));
        string? asked;
        // The look: which one, whether it moves, where its pictures come from; an import running keeps its staging folder.
        readonly ComboBox looks = new ComboBox { MinWidth = 200 };
        readonly Ui.ToggleSwitch motion = new Ui.ToggleSwitch();
        readonly TextBlock source = new TextBlock { FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 12, 0) };
        readonly Ui.Button drop;
        bool importing, filling;
        // The office extension's card. An install runs on when this window closes, one per panel; the timer redraws it.
        readonly TextBlock officeNote = Note("");
        readonly Ui.Button officeAct;
        readonly System.Windows.Threading.DispatcherTimer officeTick = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        static System.Threading.CancellationTokenSource? officeStop;
        static string officeLine = "";
        // The first start's optional office step on the account page: the same install as that card, or skip it.
        readonly TextBlock guideNote = Note("");
        readonly Ui.Button guideAct, guideSkip;
        readonly Ui.Card guide;

        public Settings(PanelWindow panel)
        {
            this.panel = panel;
            Title = "Deepfall Settings"; Width = 840; Height = 520; MinWidth = 720; MinHeight = 480;
            WindowStartupLocation = WindowStartupLocation.CenterScreen; ResizeMode = ResizeMode.CanMinimize;
            ExtendsContentIntoTitleBar = true; WindowBackdropType = Ui.WindowBackdropType.Mica; WindowCornerPreference = Ui.WindowCornerPreference.Round;
            FontFamily = Look.Font;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            hotkey.PreviewKeyDown += (_, e) =>
            {
                var k = e.Key == Key.System ? e.SystemKey : e.Key;
                e.Handled = true;
                if (k is Key.LeftAlt or Key.RightAlt or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
                var gesture = string.Join("+", new[] { (ModifierKeys.Control, "Ctrl"), (ModifierKeys.Alt, "Alt"), (ModifierKeys.Shift, "Shift"), (ModifierKeys.Windows, "Windows") }
                    .Where(m => Keyboard.Modifiers.HasFlag(m.Item1)).Select(m => m.Item2).Concat(new[] { k.ToString() }));
                Say(Hotkey.Valid(gesture) && panel.SetHotkey(gesture) ? "Wake shortcut changed to " + gesture + "." : gesture + " can't be used. Include Ctrl or Alt, and make sure no other app is using it.");
                hotkey.Text = panel.HotkeyText;
            };
            autostart.Click += (_, __) => panel.SetAutostart(autostart.IsChecked == true);
            autostart.IsEnabled = Autostart.Installed;   // the Run entry is the installed app's: a portable copy never writes it
            animations.Click += (_, __) => panel.Send(new { action = animations.IsChecked == true ? "animations-on" : "animations-off" });
            search.KeyDown += (_, e) => { if (e.Key == Key.Enter) Find(); };
            looks.SelectionChanged += (_, __) => { if (!filling && looks.SelectedItem is ComboBoxItem { Tag: string look } && look != panel.Appearance) panel.SetLook(look); };
            motion.Click += (_, __) => panel.Motion = motion.IsChecked == true;
            drop = Act("Remove This Skin", DropSkin);
            officeAct = Act("Install Now", Office, true);
            officeTick.Tick += (_, __) => OfficeState();
            Closed += (_, __) => officeTick.Stop();
            var officeCard = Card(Ui.SymbolRegular.DocumentEdit24, "Direct Office Editing (Word / Excel / PPT)", "Optional extension: once installed, it can edit the Word documents, spreadsheets, and presentations you name directly in place in a single batch for more accurate results. Downloads about 35 MB and uses about 110 MB. Shared by installed and portable builds, kept when Deepfall is uninstalled, and removable only here.", officeAct);
            ((StackPanel)officeCard.Header!).Children.Add(officeNote);
            guideAct = Act("Install Now", Office, true);
            guideSkip = Act("Skip for Now", () => { guide!.Visibility = Visibility.Collapsed; Say("You can install Direct Office Editing anytime from the Experience page."); });
            // The buttons a little apart from the line above them, with the note shown or not.
            var guideRow = Row(guideAct, guideSkip);
            guideRow.Margin = new Thickness(0, 8, 0, 0);
            guide = new Ui.Card { Margin = new Thickness(0, 0, 0, 4), Visibility = Visibility.Collapsed, Content = Stack(Header("Optional: Direct Office Editing (Word / Excel / PPT)",
                "Once installed, you can precisely format Word documents, build Excel sheets with formulas, and edit PowerPoint slides. Installation takes about 30 seconds, and you can add or remove it anytime on the Experience page. Once runtime setup finishes, click Install Now, or skip it and start using Deepfall right away."), guideNote, guideRow) };
            foreach (var (choice, button) in themes) button.Checked += (_, __) => { if (choice != panel.ThemeChoice) panel.SetTheme(choice); };
            foreach (var (choice, button) in petSizes) button.Checked += (_, __) => { if (choice != panel.PetSize) panel.PetSize = choice; };
            foreach (var (choice, button) in barSizes) button.Checked += (_, __) => { if (choice != panel.BarSize) panel.BarSize = choice; };

            Page("general", "General", Ui.SymbolRegular.Settings24,
                Card(Ui.SymbolRegular.Keyboard24, "Wake Shortcut", "Click the box on the right, then press the new combination. It must include Ctrl or Alt.", hotkey),
                Card(Ui.SymbolRegular.Power24, "Start When I Sign In to Windows", Autostart.Installed ? "After sign-in, Deepfall waits in the tray. Press the shortcut to open the panel." : "Portable copies don't add a startup entry. Use the installed version to start at sign-in.", autostart));
            var keyCard = new Ui.Card { Margin = new Thickness(0, 0, 0, 4), Content = Stack(
                Header("API Key", "Stored only in Windows Credential Manager, never written to a file"), key,
                Row(Act("Verify and Save", async () => await SaveKey(), true),
                    Act("Delete Key", () => { Native.DeleteSecret(Native.KeyTarget); Say("Key deleted."); panel.RestartHost(); }),
                    new Ui.HyperlinkButton { Content = "Get a Key from DeepSeek", NavigateUri = "https://platform.deepseek.com/api_keys" })) };
            prepCard = Card(Ui.SymbolRegular.ArrowDownload24, "Runtime & Background Service", "On first launch, Deepfall downloads about 173 MB (the runtime and the official DeepSeek background engine) and reuses it from then on. You can enter your key while it downloads.",
                Row(Act("Cancel", panel.CancelPrepare), Act("Retry", panel.RestartHost)));
            ((StackPanel)prepCard.Header!).Children.Add(prep);
            Page("account", "DeepSeek Account", Ui.SymbolRegular.PersonCircle24, welcome, prepCard, Card(Ui.SymbolRegular.PlugConnected24, "Connection Status", null, account), keyCard, guide);
            var find = Act("Search", Find, true);
            find.Height = 36;
            find.Margin = new Thickness(8, 0, 0, 0);
            var searchRow = new DockPanel { Margin = new Thickness(0, 4, 0, 8) };
            DockPanel.SetDock(find, Dock.Right);
            searchRow.Children.Add(find);
            searchRow.Children.Add(search);
            Page("blocklist", "Block List", Ui.SymbolRegular.HandLeft24,
                Subtitle("Deepfall never interacts with apps on this list"), new Ui.Card { Content = blocked, Padding = new Thickness(16, 8, 16, 8) },
                Subtitle("Add an App"), Note("Choose from apps installed on this PC. Names match what Windows displays."), searchRow, found);
            Page("experience", "Experience", Ui.SymbolRegular.Sparkle24,
                Card(Ui.SymbolRegular.Emoji24, "Desktop Character", "Bluebell sits in the bottom-right corner of the desktop. Click to type or drag to move; drag to the left, right, or top edge to tuck it away and let it peek out. Right-click for the menu. The input bar and replies open beside it.", looks),
                Card(Ui.SymbolRegular.ResizeLarge24, "Pet Size", "Takes effect immediately. When you switch back from the compact capsule to Bluebell or another skin, it appears at this size.", Track(petSizes)),
                Card(Ui.SymbolRegular.TextFontSize24, "Panel Size", "Scales the input bar and replies up or down together. Takes effect immediately.", Track(barSizes)),
                Card(Ui.SymbolRegular.Play24, "Animation", "Turn off to show only a single still frame. Animation also pauses automatically when you lock the screen, sleep, use a full-screen app, or turn off animations in Windows.", motion),
                new Ui.CardControl { Icon = Look.Icon(Ui.SymbolRegular.FolderAdd24, 20), Header = Stack(new TextBlock { Text = "Skin", FontSize = 14 }, source), Content = Row(drop, Act("Import Skin Folder…", ImportSkin)),
                    Margin = new Thickness(0, 0, 0, 4), Padding = new Thickness(16, 14, 16, 14) },
                Card(Ui.SymbolRegular.DarkTheme24, "Appearance Theme", "Follow Windows to switch automatically with your system setting.", Track(themes)),
                Card(Ui.SymbolRegular.CursorClick24, "Window Borders and Cursor Animation", "While controlling an app, the active window lights up at its border and the cursor animates to where it will click. When off, the target is marked with a static outline.", animations),
                Card(Ui.SymbolRegular.Mic24, "Voice", "Click the microphone or press the wake shortcut to start continuous listening. About 1.5 seconds of silence sends automatically. If no microphone is available, just type.", null), officeCard);
            var about = new Ui.Card { Margin = new Thickness(0, 0, 0, 4), Content = Row(Look.Whale(28), Stack(
                new TextBlock { Text = "Deepfall " + Updates.Version + " for Windows", FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(14, 0, 0, 2) },
                new TextBlock { Text = "Use DeepSeek Flash to control the computer in front of you", Opacity = 0.7, Margin = new Thickness(14, 0, 0, 0) })) };
            Page("about", "About", Ui.SymbolRegular.Info24, about,
                Card(Ui.SymbolRegular.ArrowSync24, "Check for Updates", null, Act("Check for Updates", async () => { Say("Checking for updates…"); try { Say(await Updates.Check()); } catch (Exception e) { Say("Couldn't check for updates: " + e.Message); } })),
                Card(Ui.SymbolRegular.Folder24, "Data Folder", "Your settings, block list, and notebook live here.", Act("Open", () => Open(Paths.Data))),
                Card(Ui.SymbolRegular.Delete24, "Uninstall", "Uninstalling removes only the app. Your settings, block list, notebook, and imported skins stay in the data folder, and the runtime (about 600 MB, shared by portable copies too) stays in the Runtime folder beside it. To remove everything, delete both folders after uninstalling.", Act("Uninstall…", () => Open("ms-settings:appsfeatures"))));

            nav.SelectionChanged += (_, __) => { if (nav.SelectedItem is ListBoxItem { Tag: UIElement p }) { page.Content = p; Say(""); } };
            var side = new DockPanel();
            var brand = Row(Look.Whale(18), new TextBlock { Text = "Deepfall", FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            brand.Margin = new Thickness(26, 6, 0, 14);
            DockPanel.SetDock(brand, Dock.Top);
            side.Children.Add(brand);
            side.Children.Add(nav);
            var right = new DockPanel();
            DockPanel.SetDock(note, Dock.Bottom);
            right.Children.Add(note);
            right.Children.Add(new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(28, 0, 28, 20) });
            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(232) });
            body.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(right, 1);
            body.Children.Add(side);
            body.Children.Add(right);
            var title = new Ui.TitleBar { Title = "Deepfall Settings", ShowMaximize = false, CanMaximize = false };
            var root = new DockPanel();
            DockPanel.SetDock(title, Dock.Top);
            root.Children.Add(title);
            root.Children.Add(body);
            Content = root;
        }

        public void Show(string? tab)
        {
            welcome.Visibility = tab == "account" && Native.ReadSecret(Native.KeyTarget) == null ? Visibility.Visible : Visibility.Collapsed;
            if (welcome.Visibility == Visibility.Visible) guide.Visibility = Visibility.Visible;
            if (tab != null || nav.SelectedItem == null) nav.SelectedItem = nav.Items.Cast<ListBoxItem>().First(t => (string)((FrameworkElement)t.Tag).Tag == (tab ?? "general"));
            Refresh();
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        }

        public void Prep() { prep.Text = panel.Prep ?? ""; prepCard.Visibility = panel.Prep == null ? Visibility.Collapsed : Visibility.Visible; OfficeState(); }

        public void Refresh()
        {
            Prep();
            hotkey.Text = panel.HotkeyText;
            autostart.IsChecked = Autostart.Installed && Autostart.On;
            animations.IsChecked = panel.Animations;
            foreach (var (choice, button) in themes) button.IsChecked = choice == panel.ThemeChoice;
            foreach (var (choice, button) in petSizes) button.IsChecked = choice == panel.PetSize;
            foreach (var (choice, button) in barSizes) button.IsChecked = choice == panel.BarSize;
            var stored = Native.ReadSecret(Native.KeyTarget) != null;
            var provider = (string?)panel.State["provider"];
            account.Text = stored ? "Connected: dedicated API key (stored in Windows Credential Manager)" : provider != null ? "Connected: " + provider : "Not connected to DeepSeek yet.";
            filling = true;
            looks.Items.Clear();
            foreach (var (tag, label) in new[] { ("bluebell", "Bluebell (Default)"), ("capsule", "Compact Capsule") }.Concat(Shelf.List(importing: importing).Select(s => ("skin:" + s[0], s[1]))))
                looks.Items.Add(new ComboBoxItem { Content = label, Tag = tag });
            looks.SelectedItem = looks.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == panel.Appearance) ?? looks.Items[1];
            filling = false;
            motion.IsChecked = panel.Motion;
            var m = Shelf.Folder(panel.Appearance) is string dir ? Skin.Manifest(dir) : null;
            source.Text = m == null ? "The compact capsule doesn't read any images. Import a folder containing skin.json, a community pet.json, or a single PNG. Only images are read; nothing is executed."
                : "Source: " + ((string?)m["author"] ?? "Not provided") + "    License: " + ((string?)m["license"] ?? "Not provided");
            drop.Visibility = panel.Appearance.StartsWith("skin:") ? Visibility.Visible : Visibility.Collapsed;
            OfficeState();
            Apps(blocked, panel.Blocked, "Remove", a => panel.Send(new { action = "unblock", text = a.ToString() }), "The list is empty. Deepfall can control any app except its own windows.");
            Rows();
        }

        // Opened from the panel: below it when they would overlap, so the title bar stays in reach, and never off the screen.
        public void Below(Window above)
        {
            var me = new WindowInteropHelper(this).Handle;
            if (!Native.GetWindowRect(new WindowInteropHelper(above).Handle, out var p) || !Native.GetWindowRect(me, out var s)) return;
            // The panel's card sits 18 px (at 100 %) inside its transparent window; the gap below it is half that.
            var edge = (int)(18 * VisualTreeHelper.GetDpi(above).DpiScaleY);
            var top = p.Bottom - edge / 2;
            if (s.Top >= top || s.Right <= p.Left + edge || s.Left >= p.Right - edge) return;
            var area = Native.WorkAreaUnderPointer();
            Native.SetWindowPos(me, IntPtr.Zero, s.Left, Math.Max(area.Top, Math.Min(top, area.Bottom - (s.Bottom - s.Top))), 0, 0, 0x0001 | 0x0004 | 0x0010);
        }

        void Find() { asked = Guid.NewGuid().ToString(); shown = null; found.Children.Clear(); Say("Searching…"); panel.Send(new { action = "find", text = search.Text, id = asked }); }
        public void Found(JArray items)
        {
            shown = items;
            Rows();
            var count = items.Count;
            Say(count == 0 ? "No matches. Try another name."
                : items.OfType<JObject>().All(OnList) ? (count == 1 ? "Found 1 app, already on the block list." : "Found " + count + " apps, all already on the block list.")
                : "Found " + count + (count == 1 ? " app. Click Add to put it on the block list." : " apps. Click Add to put one on the block list."));
        }
        // The last search's rows, drawn again whenever the list changes: an app taken off it can be added again.
        JArray? shown;
        bool OnList(JObject a) => (string?)a["id"] is string id && panel.Blocked.OfType<JObject>().Any(b => (string?)b["id"] == id);
        void Rows()
        {
            if (shown != null) Apps(found, shown, "Add", a => panel.Send(new { action = "block", text = a.ToString() }), null, OnList, a => Say("Added \"" + (string?)a["name"] + "\" to the block list."));
        }

        // One row per app: its name, its path or id on hover, and one action at the right; a found app already on
        // the list, or just added, shows a greyed "Added" button.
        static void Apps(Panel list, JArray apps, string verb, Action<JObject> act, string? empty, Func<JObject, bool>? added = null, Action<JObject>? done = null)
        {
            list.Children.Clear();
            foreach (var a in apps.OfType<JObject>())
            {
                var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4), ToolTip = (string?)a["id"] };
                Ui.Button? button = null;
                void Added() { button!.Content = "Added"; button.IsEnabled = false; }
                button = Act(verb, () => { act(a); if (added != null) Added(); done?.Invoke(a); });
                if (added?.Invoke(a) == true) Added();
                DockPanel.SetDock(button, Dock.Right);
                row.Children.Add(button);
                row.Children.Add(new TextBlock { Text = (string?)a["name"], FontSize = 14, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                list.Children.Add(list is StackPanel { Parent: Ui.Card } ? row : new Ui.Card { Content = row, Padding = new Thickness(16, 6, 12, 6), Margin = new Thickness(0, 0, 0, 4) });
            }
            if (apps.Count == 0 && empty != null) list.Children.Add(Note(empty));
        }

        // Windows' own folder picker; the folder is only read, then converted and checked in a staging folder beside the skins.
        async Task ImportSkin()
        {
            if (importing) return;
            var folder = Native.PickFolder(new WindowInteropHelper(this).Handle, "Choose a skin folder containing skin.json, a community pet.json, or a single PNG");
            if (folder == null) return;
            importing = true;
            Say("Importing…");
            try { var id = await Task.Run(() => Shelf.Install(folder, Mascot.CutClassic)); importing = false; panel.SetLook("skin:" + id); Say("Imported."); }
            catch (Exception e) { Say("Import failed: " + (e is Refusal ? e.Message : "This folder could not be read.")); }
            finally { importing = false; }
        }
        // The skin in use: the capsule first, then its copy goes; the folder picked at import is never touched.
        void DropSkin()
        {
            if (!(Shelf.Folder(panel.Appearance) is string dir) || !panel.Appearance.StartsWith("skin:")) return;
            panel.SetLook("capsule");
            try { System.IO.Directory.Delete(dir, true); Say("Deleted."); } catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException) { Say("Couldn't delete it. Try again in a moment."); }
            Refresh();
        }

        // Install, cancel or remove; either way the host restarts to take the extension up or drop it. Not while the engine
        // is still being prepared: the plugin carries the list of packages, and the two would download at once.
        static string OfficePython => System.IO.Path.Combine(Runtime.Office, "python.exe");
        async Task Office()
        {
            if (officeStop != null) { officeStop.Cancel(); return; }
            if (System.IO.File.Exists(OfficePython))
            {
                panel.RestartHost();   // its commands, which may hold the files, end with it
                officeLine = Runtime.RemoveOffice() ? "" : "Some files are still in use, so the extension couldn't be removed. Try again in a moment.";
                OfficeState();
                return;
            }
            var list = System.IO.Path.Combine(Paths.Home, "profiles", "deepfall", "node_modules", Modules.Plugin, "src", "office.txt");
            if (panel.Prep != null || !System.IO.File.Exists(list)) { Say("The background service is still preparing the runtime. Wait for it to finish before installing the Office extension."); return; }
            var stop = officeStop = new System.Threading.CancellationTokenSource();
            officeLine = "Installing: choosing a download source…";
            OfficeState();
            try { await Task.Run(() => Runtime.InstallOffice(list, t => officeLine = t, stop.Token)); officeLine = ""; Say("Direct Office Editing is installed. Restarting the background service to apply it."); panel.RestartHost(); }
            catch (Exception e) { officeLine = stop.IsCancellationRequested ? "Cancelled." : "Installation failed: " + e.Message + ". Log: " + Paths.Log; }
            finally { officeStop = null; stop.Dispose(); OfficeState(); }
        }
        void OfficeState()
        {
            var installed = System.IO.File.Exists(OfficePython);
            officeNote.Text = officeStop != null || officeLine != "" ? officeLine : installed ? $"Installed, about {Runtime.Size(Runtime.Office) / 1e6:0} MB" : "Not installed";
            officeAct.Content = officeStop != null ? "Cancel" : installed ? "Uninstall" : "Install Now";
            officeAct.Appearance = officeStop == null && !installed ? Ui.ControlAppearance.Primary : Ui.ControlAppearance.Secondary;
            if (officeStop == null) officeTick.Stop(); else officeTick.Start();
            guideNote.Text = officeStop != null || officeLine != "" ? officeLine : installed ? "Ready to use; no need to install again." : panel.Prep != null ? "The runtime is still being prepared. The install option will be available when it's ready." : "";
            guideNote.Visibility = guideNote.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            guideAct.Content = officeStop != null ? "Cancel" : "Install Now";
            guideAct.IsEnabled = officeStop != null || panel.Prep == null;
            guideAct.Visibility = installed && officeStop == null ? Visibility.Collapsed : Visibility.Visible;
            guideSkip.Visibility = officeStop == null && !installed ? Visibility.Visible : Visibility.Collapsed;
        }

        // A free model-list call checks the key before it is stored, as the Mac does.
        async Task SaveKey()
        {
            var value = key.Password.Trim();
            if (value.Length == 0) { Say("Enter an API key first."); return; }
            Say("Verifying…");
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", value);
            HttpStatusCode code;
            try { code = (await http.GetAsync("https://api.deepseek.com/models")).StatusCode; }
            catch { Say("Can't connect to DeepSeek. Check your network connection and try again."); return; }
            if (code == HttpStatusCode.Unauthorized || code == HttpStatusCode.Forbidden) { Say("This API key is invalid. Check it and try again."); return; }
            if (code != HttpStatusCode.OK) { Say("DeepSeek is temporarily not responding (" + (int)code + "). Try again in a moment."); return; }
            Native.SaveSecret(Native.KeyTarget, value);
            key.Password = "";
            Say("Verified and saved. Restarting the background service with the new key.");
            welcome.Visibility = Visibility.Collapsed;
            panel.RestartHost();
            Refresh();
        }

        void Say(string text) { note.Message = text; note.IsOpen = text.Length > 0; }
        static void Open(string target) { try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { } }

        // ---- the pieces: pages in the side list, cards, rows and buttons ----
        void Page(string tag, string header, Ui.SymbolRegular symbol, params UIElement[] items)
        {
            var p = Stack(new TextBlock { Text = header, FontSize = 26, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 18) });
            p.Tag = tag;
            foreach (var i in items) p.Children.Add(i);
            var icon = Look.Icon(symbol, 18);
            icon.Margin = new Thickness(0, 0, 12, 0);
            nav.Items.Add(new ListBoxItem { Tag = p, Margin = new Thickness(0, 1, 0, 1),
                Content = Row(icon, new TextBlock { Text = header, FontSize = 14, VerticalAlignment = VerticalAlignment.Center }) });
        }
        // The side list's rows and the theme's segments as on the Mac: Deepfall blue with white text when chosen, the theme's
        // faint fill on hover, the theme's text colour otherwise.
        static Style Pill(Type type, DependencyProperty chosenWhen, double radius)
        {
            var fill = new FrameworkElementFactory(typeof(Border), "fill");
            fill.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            fill.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            fill.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
            fill.AppendChild(content);
            var template = new ControlTemplate(type) { VisualTree = fill };
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("SubtleFillColorSecondaryBrush"), "fill"));
            var chosen = new Trigger { Property = chosenWhen, Value = true };
            chosen.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Look.Deep), "fill"));
            chosen.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
            template.Triggers.Add(hover);
            template.Triggers.Add(chosen);
            var style = new Style(type);
            var segment = type == typeof(RadioButton);
            foreach (var (p, v) in new (DependencyProperty, object?)[] { (Control.TemplateProperty, template), (Control.ForegroundProperty, new DynamicResourceExtension("TextFillColorPrimaryBrush")),
                (FrameworkElement.FocusVisualStyleProperty, null), (FrameworkElement.CursorProperty, Cursors.Hand),
                (Control.HorizontalContentAlignmentProperty, segment ? HorizontalAlignment.Center : HorizontalAlignment.Left),
                (Control.PaddingProperty, segment ? new Thickness(14, 5, 14, 5) : new Thickness(12, 9, 12, 9)) })
                style.Setters.Add(new Setter(p, v));
            return style;
        }
        static (string choice, RadioButton button)[] Segments(string group, params (string choice, string label)[] items) =>
            items.Select(t => (t.choice, new RadioButton { Content = t.label, GroupName = group, Style = Pill(typeof(RadioButton), ToggleButton.IsCheckedProperty, 6), MinWidth = 76 })).ToArray();
        static Border Track((string choice, RadioButton button)[] segments)
        {
            var track = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(3), BorderThickness = new Thickness(1), Child = Row(segments.Select(t => (UIElement)t.button).ToArray()) };
            track.SetResourceReference(Border.BackgroundProperty, "ControlFillColorDefaultBrush");
            track.SetResourceReference(Border.BorderBrushProperty, "ControlStrokeColorDefaultBrush");
            return track;
        }
        static Ui.CardControl Card(Ui.SymbolRegular symbol, string header, string? detail, UIElement? right) =>
            new Ui.CardControl { Icon = Look.Icon(symbol, 20), Header = Header(header, detail), Content = right, Margin = new Thickness(0, 0, 0, 4), Padding = new Thickness(16, 14, 16, 14) };
        static StackPanel Header(string header, string? detail)
        {
            var p = Stack(new TextBlock { Text = header, FontSize = 14, TextWrapping = TextWrapping.Wrap });
            if (detail != null) p.Children.Add(new TextBlock { Text = detail, FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 12, 0) });
            return p;
        }
        static TextBlock Subtitle(string text) => new TextBlock { Text = text, FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 8) };
        static TextBlock Note(string text) => new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.75, Margin = new Thickness(0, 2, 0, 6) };
        static StackPanel Stack(params UIElement[] items) { var p = new StackPanel(); foreach (var i in items) p.Children.Add(i); return p; }
        static StackPanel Row(params UIElement[] items)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var i in items) { if (i is FrameworkElement f) f.VerticalAlignment = VerticalAlignment.Center; p.Children.Add(i); }
            return p;
        }
        static Ui.Button Act(string text, Action click, bool primary = false) => Act(text, () => { click(); return Task.CompletedTask; }, primary);
        static Ui.Button Act(string text, Func<Task> click, bool primary = false)
        {
            var b = new Ui.Button { Content = text, Appearance = primary ? Ui.ControlAppearance.Primary : Ui.ControlAppearance.Secondary, Padding = new Thickness(16, 6, 16, 6),
                MinWidth = 72, Margin = new Thickness(0, 0, 8, 0) };
            b.Click += async (_, __) => await click();
            return b;
        }
    }
}
