using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Deepfall;
using Xunit;

public class CoreTests
{
    // The same checks as DSH's validateWave (dsh-experimental-speech-to-text/src/wave.ts).
    static bool Canonical(byte[] d) =>
        d.Length >= 46 && Encoding.ASCII.GetString(d, 0, 4) == "RIFF" && Encoding.ASCII.GetString(d, 8, 4) == "WAVE" && Encoding.ASCII.GetString(d, 12, 4) == "fmt "
        && BitConverter.ToUInt32(d, 16) == 16 && BitConverter.ToUInt16(d, 20) == 1 && BitConverter.ToUInt16(d, 22) == 1
        && BitConverter.ToUInt32(d, 24) == 16000 && BitConverter.ToUInt32(d, 28) == 32000 && BitConverter.ToUInt16(d, 32) == 2 && BitConverter.ToUInt16(d, 34) == 16
        && Encoding.ASCII.GetString(d, 36, 4) == "data" && BitConverter.ToUInt32(d, 4) == d.Length - 8 && BitConverter.ToUInt32(d, 40) == d.Length - 44 && (d.Length - 44) % 2 == 0;

    [Fact]
    public void WavHasTheCanonical44ByteHeader()
    {
        var pcm = new byte[32000];
        var wav = Wav.Encode(pcm);
        Assert.Equal(44 + pcm.Length, wav.Length);
        Assert.True(Canonical(wav));
        var folder = Path.Combine(Path.GetTempPath(), "df-wav-" + Guid.NewGuid().ToString("N"));
        var path = Wav.Save(pcm, folder);
        Assert.Matches(new Regex(@"^deepfall-voice-[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\.wav$"), Path.GetFileName(path));
        Assert.True(Canonical(File.ReadAllBytes(path)));
        Directory.Delete(folder, true);
    }

    static short[] Tone(double seconds, double amplitude, int seed = 1)
    {
        var random = new Random(seed);
        return Enumerable.Range(0, (int)(seconds * 16000)).Select(i => (short)(32767 * (amplitude * Math.Sin(2 * Math.PI * 220 * i / 16000) + 0.0008 * (random.NextDouble() - 0.5)))).ToArray();
    }

    static (int count, int[] lengths, string events) Run(params short[][] parts)
    {
        var gate = new Segmenter();
        var lengths = new System.Collections.Generic.List<int>();
        var events = new StringBuilder();
        gate.Utterance += b => lengths.Add(b.Length / 2);
        gate.SpeakingChanged += s => events.Append(s ? "+" : "-");
        foreach (var p in parts) for (var i = 0; i < p.Length; i += 1600) gate.Feed(p.Skip(i).Take(1600).ToArray());
        return (lengths.Count, lengths.ToArray(), events.ToString());
    }

    [Fact]
    public void OneUtteranceAfterAPauseWithLeadInAndTail()
    {
        var (count, lengths, events) = Run(Tone(2, 0), Tone(1, 0.2), Tone(2, 0));
        Assert.Equal(1, count);
        Assert.Equal("+-", events);
        // 1 s of speech, the lead-in kept before the first voiced frames (up to 1.25 s) and 0.25 s after the last.
        Assert.InRange(lengths[0], (int)(1.2 * 16000), (int)(2.6 * 16000));
    }

    [Fact]
    public void QuietRoomAndShortClicksSendNothing()
    {
        var click = Tone(0.06, 0.3);
        Assert.Equal(0, Run(Tone(3, 0), click, Tone(3, 0)).count);
        Assert.Equal(0, Run(Tone(5, 0)).count);
    }

    [Fact]
    public void A115SecondMonologueIsSentNotDropped()
    {
        var (count, lengths, _) = Run(Tone(117, 0.2));
        Assert.True(count >= 1);
        Assert.InRange(lengths[0], Segmenter.Limit, Segmenter.Limit + Segmenter.Frame);
    }

    [Fact]
    public void OneLinePerMessage()
    {
        var line = Lines.Encode(new { action = "submit", text = "First line\nSecond line" });
        Assert.EndsWith("\n", line);
        Assert.Equal(1, line.Count(c => c == '\n'));
        Assert.Equal("status", (string?)Lines.Decode("{\"type\":\"status\",\"phase\":\"active\"}")!["type"]);
        Assert.Null(Lines.Decode("{\"phase\":\"active\"}"));
        Assert.Null(Lines.Decode("not json"));
        Assert.Null(Lines.Decode(""));
        Assert.Matches(new Regex("^deepfall-[0-9a-f]{32}$"), Lines.PipeName());
        Assert.NotEqual(Lines.PipeName(), Lines.PipeName());
    }

    [Fact]
    public void YieldOnlyToTheTargetApp()
    {
        Assert.True(Target.Matches("WPS Office", "wps", "wps.exe", @"C:\Program Files\WPS\wps.exe", "wps office"));
        Assert.True(Target.Matches(@"C:\Windows\notepad.exe", "notepad", null, @"c:\windows\NOTEPAD.EXE"));
        Assert.False(Target.Matches("Notepad", "chrome", "chrome.exe", null, "Google Chrome"));
        Assert.False(Target.Matches(null, "notepad"));
    }

    [Fact]
    public void DataStaysOutsideTheInstallFolder()
    {
        Assert.NotEqual("Deepfall", Paths.PackId);
        Assert.False(Paths.Inside(Paths.Data, Paths.InstallRoot));
        Assert.True(Paths.Inside(Paths.Voice, Paths.Data));
        Assert.True(Paths.Inside(Paths.Home, Paths.Data));
        Assert.True(Paths.Inside(Paths.Pnpm, Paths.Data));
        Assert.EndsWith(Path.Combine("Deepfall", "Data"), Paths.Data);
    }

    // Before the plugin goes in again, the profile's node_modules, lockfile and dependencies on a package that is
    // gone are cleared; the rest of package.json and the user's data beside it stay.
    [Fact]
    public void AnUpgradeClearsWhatPnpmRebuildsAndNothingElse()
    {
        var root = Path.Combine(Path.GetTempPath(), "df-pnpm-" + Guid.NewGuid().ToString("N"));
        var data = Path.Combine(root, "Deepfall", "Data");
        var store = Path.Combine(data, "pnpm");
        var profile = Path.Combine(data, "home", "profiles", "deepfall");
        var modules = Path.Combine(profile, "node_modules");
        var manifest = Path.Combine(profile, "package.json");
        var lockfile = Path.Combine(profile, "pnpm-lock.yaml");
        var oldTgz = Path.Combine(root, "DeepfallApp", "current", "plugin", "dsh-flash-control-0.18.1.tgz");
        var kept = new[] { Path.Combine(profile, "dsh.config.yml"), Path.Combine(profile, "pnpm-workspace.yaml"), Path.Combine(data, "home", "storage", "deepfall_blocklist.json"),
            Path.Combine(data, "home", "logs", "host.log"), Path.Combine(data, "panel.json"), Path.Combine(data, "memo.json") };
        void Installed(string version, string? storeDir, bool gone = true)
        {
            Directory.CreateDirectory(Path.Combine(modules, "dsh-flash-control", "lib"));
            File.WriteAllText(Path.Combine(modules, "dsh-flash-control", "package.json"), "{\"version\":\"" + version + "\"}");
            File.WriteAllText(Path.Combine(modules, "dsh-flash-control", "lib", "index.js"), "");
            File.WriteAllText(Path.Combine(modules, ".modules.yaml"), storeDir == null ? "storeDir: [unreadable" : new Newtonsoft.Json.Linq.JObject { ["layoutVersion"] = 5, ["storeDir"] = storeDir, ["virtualStoreDir"] = ".pnpm" }.ToString());
            File.WriteAllText(lockfile, "lockfileVersion: '9.0'\n");
            var dependencies = new Newtonsoft.Json.Linq.JObject { ["dsh-flash-control"] = "file:" + oldTgz, ["left-pad"] = "^1.3.0" };
            if (gone) dependencies["gone"] = "link:../missing";
            File.WriteAllText(manifest, new Newtonsoft.Json.Linq.JObject
            {
                ["name"] = "dsh-profile-deepfall", ["private"] = true,
                ["dependencies"] = dependencies,
                ["optionalDependencies"] = new Newtonsoft.Json.Linq.JObject { ["here"] = "file:" + Path.GetDirectoryName(oldTgz) },
                ["dsh"] = new Newtonsoft.Json.Linq.JObject { ["profile"] = new Newtonsoft.Json.Linq.JObject { ["bundles"] = new Newtonsoft.Json.Linq.JArray("dsh-base", "dsh-flash-control"), ["since"] = "2026-12-20T00:00:00Z" } },
            }.ToString());
        }
        void Cleared()
        {
            Assert.False(Directory.Exists(modules));
            Assert.False(File.Exists(lockfile));
            var json = Newtonsoft.Json.Linq.JObject.Load(new Newtonsoft.Json.JsonTextReader(new StringReader(File.ReadAllText(manifest))) { DateParseHandling = Newtonsoft.Json.DateParseHandling.None });
            Assert.Equal(new[] { "left-pad" }, ((Newtonsoft.Json.Linq.JObject)json["dependencies"]!).Properties().Select(p => p.Name));
            Assert.Equal("^1.3.0", (string?)json["dependencies"]!["left-pad"]);
            Assert.NotNull(json["optionalDependencies"]!["here"]);
            Assert.Equal(new[] { "dsh-base", "dsh-flash-control" }, json["dsh"]!["profile"]!["bundles"]!.Select(b => (string?)b));
            Assert.Equal("2026-12-20T00:00:00Z", (string?)json["dsh"]!["profile"]!["since"]);
            Assert.All(kept, f => Assert.Equal("keep", File.ReadAllText(f)));
        }
        foreach (var f in kept.Append(oldTgz)) { Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, "keep"); }

        // The same version from this store, its package still there: nothing to do, nothing touched.
        Installed("0.18.1", Path.Combine(store, "store", "v11"), gone: false);
        Assert.False(Modules.Prepare(profile, store, "0.18.1"));
        Assert.True(File.Exists(lockfile));
        Assert.Equal("0.18.1", Modules.Installed(modules));

        // The upgrade replaced the folder with the old package: package.json and the lockfile still name it.
        Installed("0.18.1", Path.Combine(store, "store", "v11"));
        File.Delete(oldTgz);
        Assert.True(Modules.Prepare(profile, store, "0.18.2"));
        Cleared();
        // Nothing installed is installed next, and clearing again changes nothing.
        Assert.True(Modules.Prepare(profile, store, "0.18.2"));
        Cleared();

        // The old package missing at the same version still means a reinstall.
        Installed("0.18.1", Path.Combine(store, "store", "v11"), gone: false);
        Assert.True(Modules.Prepare(profile, store, "0.18.1"));
        Cleared();

        // A node_modules linked from the shared %LOCALAPPDATA%\pnpm store, or with an unreadable record, is rebuilt.
        foreach (var other in new[] { Path.Combine(root, "pnpm", "store", "v11"), null })
        {
            Installed("0.18.2", other);
            Assert.True(Modules.FromOtherStore(modules, store));
            Assert.True(Modules.Prepare(profile, store, "0.18.2"));
            Cleared();
        }
        Directory.Delete(root, true);
    }

    [Fact]
    public void ThemeFollowsWindowsByDefaultAndTheChoiceIsKept()
    {
        Assert.Equal(Theme.Follow, new Prefs().Theme);
        Assert.Equal("system", Theme.Follow);
        var folder = Path.Combine(Path.GetTempPath(), "df-prefs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "panel.json");
        File.WriteAllText(path, "{\"Hotkey\":\"Ctrl+Space\",\"Onboarded\":true}");
        var old = Prefs.Load(path);
        Assert.Equal(Theme.Follow, old.Theme);
        Assert.Equal("Ctrl+Space", old.Hotkey);
        old.Theme = Theme.Light;
        old.Save(path);
        Assert.Equal(Theme.Light, Prefs.Load(path).Theme);
        Assert.Equal(Theme.Follow, Prefs.Load(Path.Combine(folder, "missing.json")).Theme);
        Directory.Delete(folder, true);

        Assert.Equal(Theme.Follow, Theme.Normalize(null));
        Assert.Equal(Theme.Follow, Theme.Normalize("purple"));
        Assert.Equal(Theme.Dark, Theme.Normalize("dark"));
        Assert.True(Theme.IsDark(Theme.Follow, 0));
        Assert.False(Theme.IsDark(Theme.Follow, 1));
        Assert.False(Theme.IsDark(Theme.Follow, null));
        Assert.False(Theme.IsDark("purple", 1));
        Assert.True(Theme.IsDark(Theme.Dark, 1));
        Assert.False(Theme.IsDark(Theme.Light, 0));
    }

    [Fact]
    public void TheJobEndsTheHostButLetsDshsHelperBreakAway()
    {
        Assert.Equal(0x2000 | 0x800, Native.JobFlags);
        Assert.Equal(0, Native.JobFlags & 0x1000);
    }
}
