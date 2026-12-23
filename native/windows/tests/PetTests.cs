using System;
using System.IO;
using System.Linq;
using Deepfall;
using Newtonsoft.Json.Linq;
using Xunit;

// The pet's plain logic: its state, where it and the panel go (at 100 % and 200 %), skins read and imported safely.
public class PetTests
{
    static Native.Rect R(int l, int t, int r, int b) => new Native.Rect { Left = l, Top = t, Right = r, Bottom = b };
    static string Folder() { var d = Path.Combine(Path.GetTempPath(), "df-pet-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); return d; }
    // A PNG header is all the reader looks at for the size; the WPF test below decodes real pictures.
    static void Png(string path, int w, int h)
    {
        var b = new byte[33];
        new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' }.CopyTo(b, 0);
        for (var i = 0; i < 4; i++) { b[16 + i] = (byte)(w >> (24 - 8 * i)); b[20 + i] = (byte)(h >> (24 - 8 * i)); }
        File.WriteAllBytes(path, b);
    }

    [Fact]
    public void TheMoodKeepsTheMacsOrder()
    {
        Assert.Equal(("wait", true), Pet.Mood("stopping", false, true, true, true, true, true));
        Assert.Equal(("wait", true), Pet.Mood("ready", true, true, false, false, false, true));
        // Speech heard is listening; an open, quiet microphone never covers recognising, working or a sent line.
        Assert.Equal(("listening", true), Pet.Mood("active", false, true, true, false, false, true));
        Assert.Equal(("thinking", true), Pet.Mood("active", false, false, true, false, false, true));
        Assert.Equal(("working", true), Pet.Mood("active", false, false, false, false, false, true));
        Assert.Equal(("thinking", true), Pet.Mood("ready", false, false, false, true, false, true));
        Assert.Equal(("wait", false), Pet.Mood("paused", false, false, false, false, true, true));
        Assert.Equal(("thinking", false), Pet.Mood("ready", false, false, false, false, true, true));
        Assert.Equal(("listening", false), Pet.Mood("ready", false, false, false, false, false, true));
        Assert.Equal(("idle", false), Pet.Mood("off", false, false, false, false, false, false));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ThePanelOpensBesideThePetAndStaysOnItsMonitor(int scale)
    {
        // A 1920 × 1040 work area (taskbar below), in pixels at 100 % or 200 %.
        var work = R(0, 0, 1920 * scale, 1040 * scale);
        int pet = 128 * scale, w = 520 * scale, h = 46 * scale, m = 4 * scale, gap = 8 * scale;
        // Bottom right, where it starts: the card above it, its right edge kept inside, clear of the pet.
        var low = R(work.Right - pet - 16 * scale, work.Bottom - pet - 16 * scale, work.Right - 16 * scale, work.Bottom - 16 * scale);
        var (x, y) = Pet.Anchor(w, h, low, work, m, gap);
        Assert.Equal(work.Right - w - m, x);
        Assert.Equal(low.Top - gap - h, y);
        // Near the top: below it.
        var high = R(800 * scale, 10 * scale, 800 * scale + pet, 10 * scale + pet);
        (x, y) = Pet.Anchor(w, h, high, work, m, gap);
        Assert.Equal(high.Bottom + gap, y);
        Assert.Equal((high.Left + high.Right) / 2 - w / 2, x);
        // At the left edge, the card is pulled inside; a card taller than the room above goes below and is kept whole.
        var left = R(-pet / 2, 500 * scale, pet / 2, 500 * scale + pet);
        Assert.Equal(m, Pet.Anchor(w, h, left, work, m, gap).x);
        var (_, ty) = Pet.Anchor(w, 900 * scale, R(0, 100 * scale, pet, 100 * scale + pet), work, m, gap);
        Assert.InRange(ty, work.Top + m, work.Bottom - m - 900 * scale);
    }

    [Fact]
    public void ADropIsKeptAsAShareOfItsMonitorAndPulledToEdges()
    {
        var work = R(1920, 0, 1920 + 3840, 2100);
        var (x, y) = Pet.Snap(R(1920 + 10, 900, 1920 + 266, 1156), work, 8, 48);
        Assert.Equal((1920 + 8, 900), (x, y));
        var share = Pet.Share(x, y, 256, 256, work, 8);
        Assert.Equal((x, y), Pet.Origin(share, 256, 256, work, 8));
        // The same share on a smaller monitor stays inside it.
        var small = R(0, 0, 1280, 680);
        var (sx, sy) = Pet.Origin(new[] { 1.0, 1.0 }, 128, 128, small, 4);
        Assert.Equal((1280 - 128 - 4, 680 - 128 - 4), (sx, sy));
        Assert.Equal((8, 8), Pet.Origin(new[] { -3.0, -1.0 }, 128, 128, R(4, 4, 1000, 1000), 4));
        // Dragged off the screen, it comes back inside.
        Assert.Equal((4, 680 - 128 - 4), Pet.Snap(R(-500, 900, -372, 1028), small, 4, 24));
    }

    [Fact]
    public void AtTheLeftRightOrTopEdgeItHidesByHalfAndComesOutWhole()
    {
        var work = R(0, 0, 1920, 1040);
        Assert.Equal("left", Pet.Edge(R(10, 400, 138, 528), work, 24));
        Assert.Equal("right", Pet.Edge(R(1920 - 140, 400, 1920 - 12, 528), work, 24));
        Assert.Equal("top", Pet.Edge(R(900, 3, 1028, 131), work, 24));
        Assert.Equal("left", Pet.Edge(R(-60, 400, 68, 528), work, 24));
        Assert.Null(Pet.Edge(R(900, 400, 1028, 528), work, 24));
        // The bottom edge (the taskbar) is no hiding place.
        Assert.Null(Pet.Edge(R(900, 1040 - 130, 1028, 1038), work, 24));
        var pet = R(4, 400, 132, 528);
        Assert.Equal((-64, 400), Pet.Tuck(pet, work, "left", true, 4));
        Assert.Equal((4, 400), Pet.Tuck(R(-64, 400, 64, 528), work, "left", false, 4));
        Assert.Equal((1920 - 64, 400), Pet.Tuck(pet, work, "right", true, 4));
        Assert.Equal((1920 - 128 - 4, 400), Pet.Tuck(pet, work, "right", false, 4));
        Assert.Equal((900, -64), Pet.Tuck(R(900, 4, 1028, 132), work, "top", true, 4));
        // At 200 %: a 256-pixel pet peeks 128 pixels.
        Assert.Equal((3840 - 128, 600), Pet.Tuck(R(3000, 600, 3256, 856), R(0, 0, 3840, 2100), "right", true, 8));
    }

    [Fact]
    public void OnlyAWindowCoveringItsWholeMonitorIsFullScreen()
    {
        var monitor = R(0, 0, 1920, 1080);
        Assert.True(Pet.Covers(R(0, 0, 1920, 1080), monitor));
        // A maximized window's frame reaches 8 pixels past its monitor, which Covers counts; the caption check rules it out.
        Assert.True(Pet.Covers(R(-8, -8, 1928, 1088), monitor));
        Assert.False(Pet.Covers(R(0, 0, 1920, 1040), monitor));
        Assert.False(Pet.Covers(R(1920, 0, 3840, 1080), monitor));
    }

    [Fact]
    public void ASkinReadsPngGridsAndAnActionThatBreaksPlaysIdle()
    {
        var dir = Folder();
        Png(Path.Combine(dir, "idle.png"), 1536, 1536);
        Png(Path.Combine(dir, "done.png"), 1536, 1280);
        Png(Path.Combine(dir, "wait.png"), 4096, 256);
        File.WriteAllText(Path.Combine(dir, "thinking.png"), "not a png");
        File.WriteAllText(Path.Combine(dir, "skin.json"), new JObject { ["scale"] = 2, ["states"] = new JObject {
            ["idle"] = new JObject { ["file"] = "idle.png", ["columns"] = 6, ["count"] = 36, ["ms"] = 100 },
            ["done"] = new JObject { ["file"] = "done.png", ["columns"] = 6, ["count"] = 30, ["ms"] = new JArray(Enumerable.Repeat(60, 30)) },
            ["wait"] = new JObject { ["file"] = "wait.png", ["columns"] = 16, ["count"] = 16 },
            ["thinking"] = new JObject { ["file"] = "thinking.png" },
            ["working"] = new JObject { ["file"] = "../idle.png", ["columns"] = 6 } } }.ToString());
        var skin = Skin.Load(dir)!;
        Assert.Equal(new[] { "done", "idle" }, skin.Clips.Keys.OrderBy(k => k));
        // 256-pixel cells at scale 2: 128 DIP, so 256 sharp pixels at 200 %.
        Assert.Equal((128.0, 128.0), (skin.Width, skin.Height));
        var idle = skin.Clips["idle"];
        Assert.Equal(36, idle.Count);
        Assert.Equal(0.1, idle.Delays[0]);
        Assert.Equal((0, 0, 256, 256), idle.Cell(0));
        Assert.Equal((256 * 5, 0, 256, 256), idle.Cell(5));
        Assert.Equal((0, 256, 256, 256), idle.Cell(6));
        Assert.Equal((256 * 5, 256 * 5, 256, 256), idle.Cell(35));
        Assert.Equal(0.06, skin.Clips["done"].Delays[29]);
        // Frame times never go below 40 ms; a grid count that does not match its times is refused.
        Assert.Equal(0.04, Skin.Read(dir, "idle.png", new JObject { ["columns"] = 6, ["count"] = 36, ["ms"] = 5 }).Delays[0]);
        Assert.Throws<Refusal>(() => Skin.Read(dir, "idle.png", new JObject { ["columns"] = 6, ["count"] = 3, ["ms"] = new JArray(1, 2) }));
        // Without a readable idle there is no skin.
        File.WriteAllText(Path.Combine(dir, "idle.png"), "broken");
        Assert.Null(Skin.Load(dir));
        Assert.Null(Skin.Load(Path.Combine(dir, "missing")));
        Directory.Delete(dir, true);
    }

    [Fact]
    public void OnlyPlainPicturesInsideTheFolderAreRead()
    {
        var dir = Folder();
        Png(Path.Combine(dir, "a.png"), 64, 64);
        Directory.CreateDirectory(Path.Combine(dir, "sub"));
        Png(Path.Combine(dir, "sub", "b.png"), 64, 64);
        Assert.EndsWith("a.png", Skin.File(dir, "a.png"));
        Assert.EndsWith("b.png", Skin.File(dir, "sub/b.png"));
        foreach (var bad in new[] { "../a.png", "sub/../a.png", "/etc/a.png", "C:/a.png", @"sub\b.png", "./a.png", "a.gif", "", "sub//b.png", "missing.png", "a.png:x.png" })
            Assert.Throws<Refusal>(() => Skin.File(dir, bad));
        using (var f = File.Create(Path.Combine(dir, "big.png"))) f.SetLength((8 << 20) + 1);
        Assert.Throws<Refusal>(() => Skin.File(dir, "big.png"));
#if NET
        // A link inside the folder (where this machine may make one) is never followed.
        try { File.CreateSymbolicLink(Path.Combine(dir, "link.png"), Path.Combine(dir, "a.png")); } catch (Exception) { }
        if (File.Exists(Path.Combine(dir, "link.png"))) Assert.Throws<Refusal>(() => Skin.File(dir, "link.png"));
        try { Directory.CreateSymbolicLink(Path.Combine(dir, "out"), Path.Combine(dir, "sub")); } catch (Exception) { }
        if (Directory.Exists(Path.Combine(dir, "out"))) Assert.Throws<Refusal>(() => Skin.File(dir, "out/b.png"));
#endif
        Directory.Delete(dir, true);
    }

    [Fact]
    public void AnImportIsCheckedInStagingAndOnlyThenBecomesASkin()
    {
        var shelf = Folder();
        // skin.json: the pictures it names are copied under action names; other keys and files stay behind.
        var src = Folder();
        Png(Path.Combine(src, "sit.png"), 512, 256);
        File.WriteAllText(Path.Combine(src, "run.exe"), "MZ");
        File.WriteAllText(Path.Combine(src, "skin.json"), new JObject { ["name"] = "Café", ["author"] = "me", ["license"] = "CC0", ["run"] = "run.exe",
            ["states"] = new JObject { ["idle"] = new JObject { ["file"] = "sit.png", ["columns"] = 2, ["count"] = 2, ["ms"] = 200 } } }.ToString());
        var id = Shelf.Install(src, (_, __, ___) => throw new InvalidOperationException(), shelf);
        var dir = Shelf.Folder("skin:" + id, shelf)!;
        Assert.Equal(new[] { "idle.png", "skin.json" }, Directory.GetFiles(dir).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal));
        Assert.Null(Skin.Manifest(dir)!["run"]);
        Assert.Equal(new[] { id, "Café", "me", "CC0" }, Shelf.List(shelf).Single());
        // A single PNG becomes idle.
        var one = Folder();
        Png(Path.Combine(one, "pet.png"), 200, 200);
        var still = Skin.Load(Shelf.Folder("skin:" + Shelf.Install(one, (_, __, ___) => { }, shelf), shelf)!)!;
        Assert.Equal(0, still.Clips["idle"].Columns);
        Assert.Equal(100, still.Width);
        // pet.json: the cutter gets its atlas and size and writes the strips; the manifest names every classic row.
        var pet = Folder();
        Png(Path.Combine(pet, "sheet.png"), 1536, 2288);
        File.WriteAllText(Path.Combine(pet, "pet.json"), "{\"displayName\":\"Dog\",\"spriteVersionNumber\":2,\"spritesheetPath\":\"sheet.png\"}");
        var cut = Shelf.Install(pet, (atlas, tall, stage) =>
        {
            Assert.Equal(2288, tall);
            Assert.EndsWith("sheet.png", atlas);
            foreach (var (act, _, ms) in Shelf.Classic) Png(Path.Combine(stage, act + ".png"), 192 * ms.Length, 208);
        }, shelf);
        var dog = Skin.Load(Shelf.Folder("skin:" + cut, shelf)!)!;
        Assert.Equal(5, dog.Clips.Count);
        Assert.Equal(Math.Round(192 / 1.625), dog.Width);
        // A refused folder leaves nothing behind; a leftover staging folder goes at the next listing, unless an import runs.
        var empty = Folder();
        Assert.Throws<Refusal>(() => Shelf.Install(empty, (_, __, ___) => { }, shelf));
        File.WriteAllText(Path.Combine(empty, "skin.json"), "{\"states\":{\"idle\":{\"file\":\"../sit.png\"}}}");
        Assert.Throws<Refusal>(() => Shelf.Install(empty, (_, __, ___) => { }, shelf));
        Assert.Equal(3, Directory.GetDirectories(shelf).Length);
        Directory.CreateDirectory(Path.Combine(shelf, ".staging-left"));
        Assert.Equal(3, Shelf.List(shelf, importing: true).Count);
        Assert.True(Directory.Exists(Path.Combine(shelf, ".staging-left")));
        Assert.Equal(3, Shelf.List(shelf).Count);
        Assert.False(Directory.Exists(Path.Combine(shelf, ".staging-left")));
        foreach (var d in new[] { shelf, src, one, pet, empty }) Directory.Delete(d, true);
    }

    [Fact]
    public void BluebellIsTheDefaultLookAndOnlyRealSkinIdsAreFolders()
    {
        var folder = Folder();
        var path = Path.Combine(folder, "panel.json");
        File.WriteAllText(path, "{\"Hotkey\":\"Ctrl+Space\",\"Theme\":\"dark\"}");
        var old = Prefs.Load(path);
        Assert.Equal("bluebell", old.Appearance);
        Assert.True(old.MascotAnimate);
        old.MascotPos.Screen = @"\\.\DISPLAY2";
        old.MascotPos.Edge = "left";
        old.MascotPos.At[@"\\.\DISPLAY2"] = new[] { 0.25, 1.0 };
        old.Appearance = "capsule";
        old.Save(path);
        var back = Prefs.Load(path);
        Assert.Equal(("capsule", "left", 0.25), (back.Appearance, back.MascotPos.Edge, back.MascotPos.At[@"\\.\DISPLAY2"][0]));
        Directory.Delete(folder, true);

        Assert.Equal("B", Shelf.Folder("bluebell", "S", "B"));
        Assert.Equal("B", Shelf.Folder(null, "S", "B"));
        Assert.Null(Shelf.Folder("capsule", "S", "B"));
        var id = Guid.NewGuid().ToString("N");
        Assert.Equal(Path.Combine("S", id), Shelf.Folder("skin:" + id, "S", "B"));
        foreach (var bad in new[] { "skin:", "skin:..", "skin:../x", "skin:.staging-" + id, "skin:" + id + "/..", "purple" }) Assert.Null(Shelf.Folder(bad, "S", "B"));
    }

    // ---- #589: 21 actions, a task's steps, keeping out of the window worked in, gestures, pastimes and sleep ----
    static string Repo()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "skins", "bluebell", "skin.json")) && Directory.Exists(Path.Combine(d.FullName, "native", "windows"))) return d.FullName;
        throw new DirectoryNotFoundException("repository root");
    }

    [Fact]
    public void TwentyOneActionsSevenStepsAndWhatStandsInForAMissingOne()
    {
        Assert.Equal(21, Skin.Acts.Distinct().Count());
        Assert.Equal(new[] { "idle", "listening", "thinking", "working", "wait", "done" }, Skin.Acts.Take(6));
        Assert.Equal(new[] { ("carry", "carrying"), ("code", "blackboard"), ("draw", "drawing"), ("error", "sweating"), ("point", "pointing"), ("type", "typing"), ("web", "surfing") },
            Skin.Steps.OrderBy(p => p.Key).Select(p => (p.Key, p.Value)));
        Assert.All(Skin.Steps.Values, v => Assert.Contains(v, Skin.Acts));
        // A step a skin lacks plays working; a gesture, pastime or sleep it lacks plays idle.
        Assert.All(Skin.Steps.Values, v => Assert.Equal("working", Skin.Fallback(v)));
        foreach (var a in new[] { "picked_up", "petted", "peek_side", "sleep", "night_lamp", "eating", "bubble", "stretch", "wait" }) Assert.Equal("idle", Skin.Fallback(a));
        Assert.True(Pet.Busy("working") && Pet.Busy("typing") && Pet.Busy("sweating") && !Pet.Busy("idle") && !Pet.Busy("done"));
        // Bluebell ships all 21, one WebP each, sleep played once.
        var m = Skin.Manifest(Path.Combine(Repo(), "skins", "bluebell"))!;
        var states = (JObject)m["states"]!;
        Assert.Equal(Skin.Acts.OrderBy(a => a), states.Properties().Select(p => p.Name).OrderBy(a => a));
        Assert.All(Skin.Acts, a => Assert.Equal(a + ".webp", (string?)states[a]!["file"]));
        Assert.False((bool)states["sleep"]!["loop"]!);
        Assert.Equal("Deepfall contributors", (string?)m["author"]);
        Assert.StartsWith("MIT", (string?)m["license"]);
        Assert.StartsWith("MIT License", File.ReadAllText(Path.Combine(Repo(), "skins", "bluebell", "LICENSE-ARTWORK")));
    }

    [Fact]
    public void AnOldSixActionSkinStillLoadsAndGetsNoNewAction()
    {
        var dir = Folder();
        var six = new JObject();
        foreach (var a in Skin.Acts.Take(6)) { Png(Path.Combine(dir, a + ".png"), 6 * 64, 64); six[a] = new JObject { ["file"] = a + ".png", ["columns"] = 6, ["count"] = 6, ["ms"] = 100 }; }
        File.WriteAllText(Path.Combine(dir, "skin.json"), new JObject { ["states"] = six }.ToString());
        var skin = Skin.Load(dir)!;
        Assert.Equal(6, skin.Clips.Count);
        Assert.All(Skin.Acts.Skip(6), a => Assert.False(skin.Clips.ContainsKey(a)));
        Directory.Delete(dir, true);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ThePetFadesOnlyOverTheWindowWorkedInAtAnyScale(int scale)
    {
        // DSH's Windows helper and this app are both per-monitor DPI aware: targetBounds and GetWindowRect are the same
        // physical pixels, so at 200 % (a 4K screen) a 128-DIP pet is 256 pixels and the rectangles compare as they are.
        var pet = R(1500 * scale, 300 * scale, 1500 * scale + 128 * scale, 300 * scale + 128 * scale);
        var over = Pet.Bounds(JObject.Parse($"{{\"x\":{1400 * scale},\"y\":{200 * scale},\"w\":{400 * scale},\"h\":{300 * scale}}}"))!.Value;
        Assert.Equal(R(1400 * scale, 200 * scale, 1800 * scale, 500 * scale), over);
        Assert.True(Pet.Overlaps(pet, over));
        // On an empty part of the desktop, or only touching the window's edge, it stays clear.
        Assert.False(Pet.Overlaps(pet, R(0, 0, 1000 * scale, 800 * scale)));
        Assert.False(Pet.Overlaps(pet, R(1628 * scale, 300 * scale, 2000 * scale, 600 * scale)));
        // A second monitor to the left (negative pixels) works the same.
        Assert.True(Pet.Overlaps(R(-300, 100, -44, 356), Pet.Bounds(JObject.Parse("{\"x\":-1920,\"y\":0,\"w\":1800,\"h\":1000}"))!.Value));
        // Anything but four numbers with a size is no rectangle.
        foreach (var bad in new[] { "{}", "{\"x\":1,\"y\":2,\"w\":0,\"h\":5}", "{\"x\":\"1\",\"y\":2,\"w\":3,\"h\":5}", "[1,2,3,4]" }) Assert.Null(Pet.Bounds(JToken.Parse(bad)));
        Assert.Null(Pet.Bounds(null));
        Assert.Equal(R(10, 20, 811, 621), Pet.Bounds(JObject.Parse("{\"x\":10.4,\"y\":20,\"w\":800.6,\"h\":600.6}")));
    }

    [Fact]
    public void ARubIsBackAndForthOverTheHeadNotAPassingPointer()
    {
        (double, double)[] S(params double[] xs) => xs.Select((x, i) => (i * 0.05, x)).ToArray();
        Assert.True(Pet.Rubbing(S(10, 30, 12, 32, 14)));
        Assert.True(Pet.Rubbing(S(50, 40, 52, 41, 53, 40)));
        // Passing over, too small, or too few turns.
        Assert.False(Pet.Rubbing(S(0, 20, 40, 60, 80, 100)));
        Assert.False(Pet.Rubbing(S(10, 14, 10, 14, 10, 14)));
        Assert.False(Pet.Rubbing(S(10, 40, 10, 40)));
        // Jitter under a DIP does not count as a turn.
        Assert.False(Pet.Rubbing(S(10, 40, 40.5, 40, 40.5, 40)));
    }

    [Fact]
    public void PeekingRoundASideEdgeIsWholeAndAgainstItTheTopStaysHalf()
    {
        var work = R(0, 0, 1920, 1040);
        var pet = R(4, 400, 132, 528);
        Assert.Equal((0, 400), Pet.Tuck(pet, work, "left", true, 4, whole: true));
        Assert.Equal((1920 - 128, 400), Pet.Tuck(pet, work, "right", true, 4, whole: true));
        Assert.Equal((900, -64), Pet.Tuck(R(900, 4, 1028, 132), work, "top", true, 4, whole: true));
        // Out again it is margin inside, as before; a skin without the peek hides by half.
        Assert.Equal((4, 400), Pet.Tuck(pet, work, "left", false, 4, whole: true));
        Assert.Equal((-64, 400), Pet.Tuck(pet, work, "left", true, 4));
        Assert.Equal((3840 - 256, 600), Pet.Tuck(R(3000, 600, 3256, 856), R(0, 0, 3840, 2100), "right", true, 8, whole: true));
    }

    [Fact]
    public void TheNightLampIsFrom2300To0500()
    {
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 23 }, Enumerable.Range(0, 24).Where(Pet.Night));
    }

    [Fact]
    public void BothMenusOfferTheMacsReadyMadeLine()
    {
        Assert.Equal("What am I up to", Pet.Glance);
        var repo = Repo();
        Assert.Contains("Item(Pet.Glance, Ui.SymbolRegular.Eye24, panel.Glance)", File.ReadAllText(Path.Combine(repo, "native", "windows", "src", "App.cs")));
        Assert.Contains("Submit(Pet.GlanceLine, true)", File.ReadAllText(Path.Combine(repo, "native", "windows", "src", "Panel.cs")));
        var mac = File.ReadAllText(Path.Combine(repo, "native", "main.swift"));
        Assert.Contains("Act(text: \"" + Pet.GlanceLine + "\"", mac);
        Assert.Contains("look.name = \"" + Pet.Glance + "\"", mac);
    }

#if NETFRAMEWORK
    // WPF's own PNG decoder and cropping, as the pet plays a grid; a community atlas cut into strips.
    static string Grid(string path, int w, int h, int columns, int count)
    {
        var pixels = new byte[w * h * 4];
        for (var i = 0; i < count; i++)
            for (var y = 0; y < h / ((count + columns - 1) / columns); y++)
                for (var x = 0; x < w / columns; x++)
                {
                    var o = ((i / columns * (h / ((count + columns - 1) / columns)) + y) * w + i % columns * (w / columns) + x) * 4;
                    pixels[o] = (byte)i; pixels[o + 3] = 255;
                }
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(w, h, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, w * 4)));
        using (var f = File.Create(path)) png.Save(f);
        return path;
    }

    [Fact]
    public void AGridIsDecodedOnceAndCutFrameByFrame()
    {
        var dir = Folder();
        Grid(Path.Combine(dir, "idle.png"), 6 * 32, 2 * 32, 6, 8);
        var clip = Skin.Read(dir, "idle.png", new JObject { ["columns"] = 6, ["count"] = 8, ["ms"] = 100 });
        var atlas = Mascot.Decode(clip);
        Assert.True(atlas.IsFrozen);
        for (var i = 0; i < clip.Count; i++)
        {
            var frame = Mascot.Cut(atlas, clip, i);
            var px = new byte[4];
            frame.CopyPixels(new System.Windows.Int32Rect(5, 5, 1, 1), px, 4, 0);
            Assert.Equal((32, 32, (byte)i), (frame.PixelWidth, frame.PixelHeight, px[0]));
        }
        // A grid that claims more cells than the picture holds is refused before it plays.
        Assert.Throws<Refusal>(() => Mascot.Decode(new Clip { File = clip.File, Columns = 6, Width = 32, Height = 64, Delays = new double[8] }));
        Directory.Delete(dir, true);
    }

    // As the pet does it: the grid read on a worker thread, then cut, frozen and shown on a UI thread of its own.
    [Fact]
    public async System.Threading.Tasks.Task AGridReadOnAWorkerThreadPlaysOnAnotherUiThread()
    {
        var dir = Folder();
        Grid(Path.Combine(dir, "idle.png"), 6 * 32, 2 * 32, 6, 8);
        var clip = Skin.Read(dir, "idle.png", new JObject { ["columns"] = 6, ["count"] = 8, ["ms"] = 100 });
        var atlas = await System.Threading.Tasks.Task.Run(() => Mascot.Decode(clip));
        Exception? error = null;
        var ui = new System.Threading.Thread(() =>
        {
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    var pic = new System.Windows.Controls.Image();
                    for (var i = 0; i < clip.Count; i++)
                    {
                        pic.Source = Mascot.Cut(atlas, clip, i);
                        var px = new byte[4];
                        ((System.Windows.Media.Imaging.BitmapSource)pic.Source).CopyPixels(new System.Windows.Int32Rect(5, 5, 1, 1), px, 4, 0);
                        Assert.Equal((byte)i, px[0]);
                    }
                }
                catch (Exception e) { error = e; }
                finally { dispatcher.InvokeShutdown(); }
            }));
            System.Windows.Threading.Dispatcher.Run();
        });
        ui.SetApartmentState(System.Threading.ApartmentState.STA);
        ui.Start();
        Assert.True(ui.Join(TimeSpan.FromSeconds(30)));
        Assert.Null(error);
        Directory.Delete(dir, true);
    }

    // ---- #589 on a real pet window (net48, on a UI thread of its own): what plays, when, and that sleep holds still ----
    static readonly System.Reflection.BindingFlags Own = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    static T Get<T>(object o, string name) => (T)o.GetType().GetField(name, Own)!.GetValue(o)!;
    static void Set(object o, string name, object? v) => o.GetType().GetField(name, Own)!.SetValue(o, v);
    static object? Call(object o, string name, params object[] args) => o.GetType().GetMethod(name, Own, null, args.Select(a => a.GetType()).ToArray(), null)!.Invoke(o, args);
    static double Now(object o) => (double)o.GetType().GetProperty("Now", Own)!.GetValue(o)!;
    static void Pump(double seconds)
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        t.Tick += (_, __) => { t.Stop(); frame.Continue = false; };
        t.Start();
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }
    static void OnUi(Action body)
    {
        Exception? error = null;
        var ui = new System.Threading.Thread(() =>
        {
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            dispatcher.BeginInvoke(new Action(() => { try { body(); } catch (Exception e) { error = e; } finally { dispatcher.InvokeShutdown(); } }));
            System.Windows.Threading.Dispatcher.Run();
        });
        ui.SetApartmentState(System.Threading.ApartmentState.STA);
        ui.Start();
        Assert.True(ui.Join(TimeSpan.FromSeconds(60)));
        if (error != null) throw new Exception("on the UI thread", error);
    }
    // A skin of the given actions, each a 6-frame grid of 32-pixel cells.
    static string Pack(params string[] acts)
    {
        var dir = Folder();
        var states = new JObject();
        foreach (var a in acts) { Grid(Path.Combine(dir, a + ".png"), 6 * 32, 32, 6, 6); states[a] = new JObject { ["file"] = a + ".png", ["columns"] = 6, ["count"] = 6, ["ms"] = 60 }; }
        File.WriteAllText(Path.Combine(dir, "skin.json"), new JObject { ["states"] = states }.ToString());
        return dir;
    }

    [Fact]
    public void OnARealPetStepsAreLimitedGesturesPlayAndSleepHoldsItsLastFrame()
    {
        var full = Pack(Skin.Acts);
        OnUi(() =>
        {
            var place = new PetPlace();
            var pet = new Mascot(full, Skin.Load(full)!, place, () => true, () => false, new System.Windows.Controls.ContextMenu());
            string Act() => Get<string>(pet, "act");
            var rest = Pet.Night(DateTime.Now.Hour) ? "night_lamp" : "idle";
            Assert.Equal(rest, Act());
            // A one-off plays only while the pet may move (on a runner with Windows' animations off it may not); else it
            // stays at rest, as it should.
            string Once(string a) => (bool)typeof(Mascot).GetProperty("Playing", Own)!.GetValue(pet)! ? a : rest;
            // A task: every click goes through; clear on an empty desktop, 25 % only over the window worked in.
            pet.Update("working", true, true, null);
            Assert.Equal(("working", 1.0), (Act(), pet.Opacity));
            var b = pet.Bounds;
            pet.Update("working", true, true, R(b.Left - 50, b.Top - 50, b.Right + 50, b.Bottom + 50));
            Assert.Equal(0.25, pet.Opacity);
            pet.Update("working", true, true, R(b.Right + 10, b.Top, b.Right + 400, b.Bottom));
            Assert.Equal(1.0, pet.Opacity);
            // Steps: the first gives way only after 1.5 s (or a whole round); then each in turn, unknown ones as working.
            pet.Step("type");
            Assert.Equal("working", Act());
            Set(pet, "began", Now(pet) - 2);
            pet.Step("type");
            Assert.Equal("typing", Act());
            pet.Step("web");
            Assert.Equal("typing", Act());
            Set(pet, "began", Now(pet) - 2);
            Call(pet, "Retarget");
            Assert.Equal("surfing", Act());
            foreach (var (kind, act) in new[] { ("point", "pointing"), ("code", "blackboard"), ("draw", "drawing"), ("carry", "carrying"), ("error", "sweating"), ("open", "working") })
            {
                Set(pet, "began", Now(pet) - 2);
                pet.Step(kind);
                Assert.Equal(act, Act());
            }
            // Leaving the task is at once; a task of 15 s or more that ends well stretches, a short one cheers.
            Set(pet, "workFrom", Now(pet) - 20);
            pet.Update("idle", false, false, null);
            Assert.Equal((rest, 1.0), (Act(), pet.Opacity));
            pet.Flash("done");
            Assert.Equal(Once("stretch"), Act());
            pet.Update("working", true, false, null);
            pet.Update("idle", false, false, null);
            pet.Flash("done");
            Assert.Equal(Once("done"), Act());
            pet.Update("idle", true, false, null);
            // Picked up, its legs kick; put down, back to rest.
            Set(pet, "lifted", true);
            Call(pet, "Retarget");
            Assert.Equal("picked_up", Act());
            Set(pet, "lifted", false);
            Call(pet, "Retarget");
            Assert.Equal(rest, Act());
            // A rub on the top half: petted, ended by a click; on the bottom half, nothing.
            var top = pet.ActualHeight / 4;
            foreach (var x in new[] { 10.0, 30, 10, 30, 10 }) Call(pet, "Felt", new System.Windows.Point(x, pet.ActualHeight * 0.9));
            Assert.Null(Get<string?>(pet, "cue"));
            foreach (var x in new[] { 10.0, 30, 10, 30, 10 }) Call(pet, "Felt", new System.Windows.Point(x, top));
            Assert.Equal(Once("petted"), Act());
            pet.Poke(true);
            Assert.Equal((null, rest), (Get<string?>(pet, "cue"), Act()));
            // Hiding at the right edge it peeks round it; at the left, mirrored; at the top, upside down as before.
            place.Edge = "right";
            Call(pet, "Tuck", true);
            Assert.Equal(("peek_side", 1.0), (Act(), Get<System.Windows.Media.ScaleTransform>(pet, "flip").ScaleX));
            place.Edge = "left";
            Call(pet, "Tuck", true);
            Assert.Equal(("peek_side", -1.0), (Act(), Get<System.Windows.Media.ScaleTransform>(pet, "flip").ScaleX));
            Call(pet, "Tuck", false);
            Assert.Equal((rest, 1.0), (Act(), Get<System.Windows.Media.ScaleTransform>(pet, "flip").ScaleX));
            place.Edge = "top";
            Call(pet, "Tuck", true);
            Assert.Equal(rest, Act());
            Call(pet, "Tuck", false);
            place.Edge = null;
            // Asleep: sleep plays once and stays on its last frame with no timer; a touch wakes it with a stretch.
            Set(pet, "asleep", true);
            Call(pet, "Retarget");
            Assert.Equal("sleep", Act());
            for (var i = 0; i < 100 && Get<string?>(pet, "atlasFile")?.EndsWith("sleep.png") != true; i++) Pump(0.05);
            Call(pet, "Halt");
            Set(pet, "running", true);
            Call(pet, "Show", 5);
            Assert.True(Get<bool>(pet, "napping"));
            Assert.False(Get<System.Windows.Threading.DispatcherTimer>(pet, "timer").IsEnabled);
            pet.Poke();
            Assert.Equal((Once("stretch"), false), (Act(), Get<bool>(pet, "napping")));
            pet.Dispose();
        });
        // An old six-action skin: no step, gesture, peek or sleep of its own, and never a blank pet.
        var six = Pack("idle", "listening", "thinking", "working", "wait", "done");
        OnUi(() =>
        {
            var place = new PetPlace();
            var pet = new Mascot(six, Skin.Load(six)!, place, () => true, () => false, new System.Windows.Controls.ContextMenu());
            string Act() => Get<string>(pet, "act");
            Assert.Equal("idle", Act());
            pet.Update("working", true, true, null);
            Set(pet, "began", Now(pet) - 2);
            pet.Step("type");
            Assert.Equal("working", Act());
            pet.Update("idle", false, false, null);
            Set(pet, "lifted", true);
            Call(pet, "Retarget");
            Assert.Equal("idle", Act());
            Set(pet, "lifted", false);
            foreach (var x in new[] { 10.0, 30, 10, 30, 10 }) Call(pet, "Felt", new System.Windows.Point(x, 2.0));
            Assert.Null(Get<string?>(pet, "cue"));
            place.Edge = "left";
            Call(pet, "Tuck", true);
            Assert.Equal(("idle", 1.0), (Act(), Get<System.Windows.Media.ScaleTransform>(pet, "flip").ScaleX));
            // A cue the skin lacks still shows idle.
            Set(pet, "cue", "petted");
            Call(pet, "Start", "petted");
            for (var i = 0; i < 100 && Get<string?>(pet, "atlasFile") == null; i++) Pump(0.05);
            Assert.EndsWith("idle.png", Get<string?>(pet, "atlasFile"));
            pet.Dispose();
        });
        Directory.Delete(full, true);
        Directory.Delete(six, true);
    }

    // The installer's own 21 WebP and their metadata (staged by packaging/build-windows.ps1 before these tests run in CI), each
    // decoded by the shipped libwebp on a worker thread and every frame cut on a UI thread, with its colours and soft edges.
    [Fact]
    public void TheShippedTwentyOneGridsDecodeAndPlay()
    {
        var dir = Path.Combine(Repo(), "dist", "windows", "stage", "skins", "bluebell");
        if (!Directory.Exists(dir)) { Assert.Null(Environment.GetEnvironmentVariable("GITHUB_ACTIONS")); return; }
        var skin = Skin.Load(dir, true)!;
        Assert.Equal(Skin.Acts.OrderBy(a => a), skin.Clips.Keys.OrderBy(a => a));
        Assert.Equal(435, skin.Clips.Values.Sum(c => c.Count));
        var grids = skin.Clips.ToDictionary(p => p.Key, p => System.Threading.Tasks.Task.Run(() => Mascot.Decode(p.Value)).Result);
        OnUi(() =>
        {
            foreach (var (act, clip) in skin.Clips.Select(p => (p.Key, p.Value)))
            {
                var soft = 0;
                long blue = 0, red = 0;
                for (var i = 0; i < clip.Count; i++)
                {
                    var frame = Mascot.Cut(grids[act], clip, i);
                    Assert.Equal((256, 256), (frame.PixelWidth, frame.PixelHeight));
                    var px = new byte[256 * 256 * 4];
                    frame.CopyPixels(px, 256 * 4, 0);
                    Assert.Equal(0, px[3]);
                    for (var o = 0; o < px.Length; o += 4)
                    {
                        if (px[o + 3] > 0 && px[o + 3] < 255) soft++;
                        if (px[o + 3] == 255) { blue += px[o]; red += px[o + 2]; }
                    }
                }
                Assert.True(blue > red, act + " is blue, not swapped");
                Assert.True(soft > 0, act + " keeps soft edges");
            }
        });
    }

    [Fact]
    public void ACommunityAtlasIsCutIntoOneStripPerAction()
    {
        var dir = Folder();
        var stage = Directory.CreateDirectory(Path.Combine(dir, "stage")).FullName;
        Grid(Path.Combine(dir, "sheet.png"), 1536, 1872, 8, 72);
        Mascot.CutClassic(Path.Combine(dir, "sheet.png"), 1872, stage);
        foreach (var (act, _, ms) in Shelf.Classic) Assert.Equal((192 * ms.Length, 208), Skin.Png(Path.Combine(stage, act + ".png")));
        Assert.Throws<Refusal>(() => Mascot.CutClassic(Path.Combine(dir, "sheet.png"), 2288, stage));
        File.WriteAllText(Path.Combine(dir, "bad.webp"), "RIFF");
        Assert.Throws<Refusal>(() => Mascot.CutClassic(Path.Combine(dir, "bad.webp"), 1872, stage));
        Directory.Delete(dir, true);
    }
#endif
}
