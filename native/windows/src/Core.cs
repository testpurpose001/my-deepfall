// Plain logic with no window or device: paths, the panel's preferences and theme choice, clearing the way
// for the plugin install, the recording format, speech segmentation, the pipe's lines and the yield target.
// The offline tests compile this file alone.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Deepfall
{
    public static class Paths
    {
        // Velopack installs to %LOCALAPPDATA%\<PackId> and removes that whole folder on uninstall; user data
        // lives beside it, so upgrades and reinstalls keep the key choice, notebook, actions and block list.
        public const string PackId = "DeepfallApp";
        public static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        public static string Data => Path.Combine(Local, "Deepfall", "Data");
        public static string InstallRoot => Path.Combine(Local, PackId);
        public static string Home => Path.Combine(Data, "home");
        public static string Voice => Path.Combine(Data, "tmp-voice");
        public static string Pnpm => Path.Combine(Data, "pnpm");
        public static string Prefs => Path.Combine(Data, "panel.json");
        public static string Log => Path.Combine(Home, "logs", "host.log");
        public static bool Inside(string path, string root) =>
            Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar).StartsWith(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    // What the panel keeps in panel.json. A file from an older version lacks newer keys: they take these defaults.
    public sealed class Prefs
    {
        public string Hotkey = "Alt+Space";
        public bool Onboarded;
        public List<string> History = new List<string>();
        public string Theme = Deepfall.Theme.Follow;
        // Which model service Deepfall uses: "deepseek" (official Flash) or "ninerouter" (9router's local gateway).
        public string Provider = "deepseek", RouterUrl = "http://127.0.0.1:20128/v1", RouterModelId = "";
        public List<RouterModel> RouterModels = new List<RouterModel>();
        public JObject? RouterProfile;
        // The look on the desktop: "bluebell" (the default, for upgrades too), "capsule" or "skin:<id>"; whether the pet moves; where it was put.
        public string Appearance = "bluebell";
        public bool MascotAnimate = true;
        public PetPlace MascotPos = new PetPlace();
        // The sizes chosen in settings (#618), the same values as on the Mac: the pet "small", "standard" or "large" (Bluebell 96, 128
        // or 168 DIP) and the panel "compact", "standard" or "large"; missing in older files, or anything else, is standard.
        public string MascotSize = "standard", BarSize = "standard";
        public static readonly Dictionary<string, double> PetSizes = new Dictionary<string, double> { ["small"] = 0.75, ["standard"] = 1, ["large"] = 1.3125 },
            BarSizes = new Dictionary<string, double> { ["compact"] = 0.88, ["standard"] = 1, ["large"] = 1.18 };
        public static double Zoom(Dictionary<string, double> sizes, string? size) => size != null && sizes.TryGetValue(size, out var z) ? z : 1;
        // Start at sign-in as the user last chose in the installed app: on from the first start, off only by its switch.
        // Kept through an uninstall, which removes the Run entry, so an install again puts it back. Unknown in older files.
        public bool? StartAtSignIn;
        public static Prefs Load(string? path = null) { try { return JsonConvert.DeserializeObject<Prefs>(File.ReadAllText(path ?? Paths.Prefs)) ?? new Prefs(); } catch { return new Prefs(); } }
        public void Save(string? path = null) { try { File.WriteAllText(path ?? Paths.Prefs, JsonConvert.SerializeObject(this, Formatting.Indented)); } catch (IOException) { } }
    }

    // The appearance: follow Windows (the default), or always light or always dark. Windows' own switch for apps
    // is AppsUseLightTheme under HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize: 0 is dark,
    // 1 or no value is light.
    public static class Theme
    {
        public const string Follow = "system", Light = "light", Dark = "dark";
        public static string Normalize(string? choice) => choice == Light || choice == Dark ? choice! : Follow;
        public static bool IsDark(string? choice, object? appsUseLightTheme) =>
            Normalize(choice) == Dark || Normalize(choice) == Follow && appsUseLightTheme is int light && light == 0;
    }

    // The profile's plugin install, which pnpm rebuilds from scratch whenever the plugin has to go in again: a
    // different or missing version, a node_modules linked from another pnpm store (pnpm records that store in
    // node_modules\.modules.yaml, JSON since pnpm 9, and refuses to link from another: ERR_PNPM_UNEXPECTED_STORE),
    // or a dependency on a local package that is gone, or a copy without its entry. An upgrade replaces the folder holding the old .tgz while
    // package.json and pnpm-lock.yaml still name it, and pnpm resolves those first and fails with ENOENT. So the
    // node_modules, the lockfile and those dependencies go before the new package is added; the rest of
    // package.json, and the profile's settings, block list, notebook, logs and key, stay.
    public static class Modules
    {
        public const string Plugin = "dsh-flash-control";
        static readonly string[] Sections = { "dependencies", "devDependencies", "optionalDependencies" };

        // The package's SHA-256 (first 16), written beside the install once it is in: a repair at the same version
        // with a changed package reinstalls too. Gone with node_modules whenever that is cleared.
        public const string Stamp = ".deepfall-plugin.sha";

        // True when the plugin has to be installed, with the way already cleared.
        public static bool Prepare(string profile, string store, string version, string? sha = null)
        {
            var modules = Path.Combine(profile, "node_modules");
            var stamp = Path.Combine(modules, Stamp);
            if (Installed(modules) == version && (sha == null || File.Exists(stamp) && File.ReadAllText(stamp) == sha) && File.Exists(Path.Combine(modules, Plugin, "lib", "index.js")) && !FromOtherStore(modules, store) && Stale(profile, false).Count == 0) return false;
            if (Directory.Exists(modules)) Directory.Delete(modules, true);
            var lockfile = Path.Combine(profile, "pnpm-lock.yaml");
            if (File.Exists(lockfile)) File.Delete(lockfile);
            var stale = Stale(profile, true);
            var json = stale.FirstOrDefault()?.Root;
            foreach (var p in stale) p.Remove();
            if (json != null) File.WriteAllText(Path.Combine(profile, "package.json"), json.ToString(Formatting.Indented) + "\n");
            return true;
        }

        public static string? Installed(string modules)
        {
            var manifest = Path.Combine(modules, Plugin, "package.json");
            try { return File.Exists(manifest) ? (string?)Read(manifest)["version"] : null; } catch (JsonException) { return null; }
        }

        public static bool FromOtherStore(string modules, string store)
        {
            var manifest = Path.Combine(modules, ".modules.yaml");
            if (!File.Exists(manifest)) return false;
            try { var linked = (string?)JObject.Parse(File.ReadAllText(manifest))["storeDir"]; return linked != null && !Paths.Inside(linked, store); }
            catch (Exception e) when (e is JsonException || e is ArgumentException || e is NotSupportedException) { return true; }
        }

        // The package.json dependencies on a local file: or link: package that no longer exists, and with plugin the
        // plugin's own entry; none when package.json is missing or unreadable.
        static List<JProperty> Stale(string profile, bool plugin)
        {
            var manifest = Path.Combine(profile, "package.json");
            JObject json;
            try { if (!File.Exists(manifest)) return new List<JProperty>(); json = Read(manifest); } catch (JsonException) { return new List<JProperty>(); }
            return Sections.Select(s => json[s]).OfType<JObject>().SelectMany(d => d.Properties())
                .Where(p => plugin && p.Name == Plugin || p.Value.Type == JTokenType.String && Missing(profile, (string)p.Value!)).ToList();
        }

        static bool Missing(string profile, string spec)
        {
            if (!spec.StartsWith("file:") && !spec.StartsWith("link:")) return false;
            try { var target = Path.GetFullPath(Path.Combine(profile, spec.Substring(5))); return !File.Exists(target) && !Directory.Exists(target); }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException) { return true; }
        }

        static JObject Read(string path) => JObject.Load(new JsonTextReader(new StringReader(File.ReadAllText(path))) { DateParseHandling = DateParseHandling.None });
    }

    // The canonical WAV DSH's speech service accepts: a 44-byte header, 16 kHz mono PCM16.
    // NAudio's WaveFileWriter writes an 18-byte fmt chunk (46-byte header), which DSH rejects.
    public static class Wav
    {
        public static byte[] Encode(byte[] pcm)
        {
            var o = new MemoryStream(44 + pcm.Length);
            var w = new BinaryWriter(o);
            w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + pcm.Length); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(16000); w.Write(32000); w.Write((short)2); w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data")); w.Write(pcm.Length); w.Write(pcm);
            return o.ToArray();
        }
        // deepfall-voice-<uuid>.wav in the one folder the host accepts, readable by this user only (inherited ACL).
        public static string Save(byte[] pcm, string folder)
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "deepfall-voice-" + Guid.NewGuid().ToString("D") + ".wav");
            File.WriteAllBytes(path, Encode(pcm));
            return path;
        }
    }

    // Splits 16 kHz mono PCM16 into utterances like the Mac panel: speech starts after ~150 ms of voiced
    // 30 ms frames, ends after 1.5 s of quiet, keeps 0.25 s after the last speech and 1.25 s before the first,
    // and hands over everything at 115 s rather than drop it. Voiced: frame energy well above an adaptive floor.
    public sealed class Segmenter
    {
        public const int Rate = 16000, Frame = 480, Limit = 115 * Rate;
        readonly List<short> pcm = new List<short>();
        readonly List<short> pending = new List<short>();
        long frames, lastSpeech;
        int hits;
        double floor = 0.002;
        bool speaking;
        public bool Speaking => speaking;
        public event Action<byte[]>? Utterance;
        public event Action<bool>? SpeakingChanged;

        public void Feed(short[] samples)
        {
            pending.AddRange(samples);
            while (pending.Count >= Frame)
            {
                var frame = pending.GetRange(0, Frame);
                pending.RemoveRange(0, Frame);
                pcm.AddRange(frame);
                frames += Frame;
                if (pcm.Count > Limit) { Emit(pcm.Count); continue; }
                Observe(Voiced(frame));
            }
        }

        bool Voiced(List<short> frame)
        {
            double sum = 0;
            foreach (var s in frame) sum += (double)s * s;
            var rms = Math.Sqrt(sum / frame.Count) / 32768;
            var voiced = rms > 0.008 && rms > floor * 3;
            // The floor follows the room while nobody speaks, slowly, and never below silence.
            if (!voiced) floor = Math.Max(0.0005, floor * 0.95 + rms * 0.05);
            return voiced;
        }

        void Observe(bool voiced)
        {
            if (voiced) { lastSpeech = frames; hits++; if (hits >= 5) Set(true); }
            else if (!speaking) hits = Math.Max(0, hits - 1);
            if (speaking && frames - lastSpeech >= 24000)
            {
                var cut = pcm.Count - (int)Math.Max(0, frames - lastSpeech - 4000);
                if (cut > 0) Emit(cut);
            }
            if (!speaking && pcm.Count > 20000) pcm.RemoveRange(0, pcm.Count - 20000);
        }

        void Emit(int count)
        {
            var bytes = new byte[count * 2];
            for (var i = 0; i < count; i++) { bytes[2 * i] = (byte)pcm[i]; bytes[2 * i + 1] = (byte)(pcm[i] >> 8); }
            pcm.RemoveRange(0, count);
            hits = 0;
            Set(false);
            Utterance?.Invoke(bytes);
        }

        void Set(bool value) { if (speaking == value) return; speaking = value; SpeakingChanged?.Invoke(value); }
    }

    // One JSON object per line, both ways. Each host start has its own generation: lines that arrive
    // from an older host are dropped, as are late answers to a recording the panel already gave up.
    public static class Lines
    {
        public static string Encode(object message) => JObject.FromObject(message).ToString(Newtonsoft.Json.Formatting.None) + "\n";
        public static JObject? Decode(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return null;
            try { var o = JObject.Parse(line!); return o["type"]?.Type == JTokenType.String ? o : null; } catch { return null; }
        }
        public static string PipeName() => "deepfall-" + Guid.NewGuid().ToString("N");
    }

    // The host names this step's target by what DSH's helper selected (its display name, else the selector).
    // The user's own input counts only in that app's foreground window.
    public static class Target
    {
        public static bool Matches(string? target, params string?[] front) =>
            !string.IsNullOrWhiteSpace(target) && front.Any(f => !string.IsNullOrEmpty(f) && string.Equals(f!.Trim(), target!.Trim(), StringComparison.OrdinalIgnoreCase));
    }
}
