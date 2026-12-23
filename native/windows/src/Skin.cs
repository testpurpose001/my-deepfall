// Desktop pet on Windows, the plain part (no window; the offline tests compile it): a skin is data only, skin.json and PNG
// pictures (the built-in Bluebell's animated WebP as it ships), read here and checked; which action plays is decided from the panel's own state (Pet.Mood), as on the
// Mac (native/Mascot.swift). Places are in screen pixels, y down.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Deepfall
{
    public sealed class Refusal : Exception { public Refusal(string why) : base(why) { } }

    // One action: a PNG grid read left to right, top to bottom, with one time for every frame or one per frame, or
    // (no columns) a single still PNG; the built-in WebP is decoded into such a grid of six columns.
    public sealed class Clip
    {
        public string File = "";
        public int Columns, Width, Height;
        public double[] Delays = { 0.1 };
        public int Count => Delays.Length;
        public (int x, int y, int w, int h) Cell(int i) => Columns == 0 ? (0, 0, Width, Height) : (i % Columns * Width, i / Columns * Height, Width, Height);
    }

    public sealed class Skin
    {
        // The panel's six, then a task's steps, the gestures and the pet's own pastimes (#589), as on the Mac. A skin may have
        // any of them past idle: a missing step plays working, anything else missing plays idle, and a gesture or pastime it
        // lacks never starts.
        public static readonly string[] Acts = { "idle", "listening", "thinking", "working", "wait", "done", "typing", "pointing", "blackboard", "drawing", "surfing",
            "carrying", "sweating", "picked_up", "petted", "peek_side", "sleep", "night_lamp", "eating", "bubble", "stretch" };
        // A task's step by its kind in the plugin's heartbeat (#586 actionKind).
        public static readonly Dictionary<string, string> Steps = new Dictionary<string, string> { ["type"] = "typing", ["point"] = "pointing", ["code"] = "blackboard",
            ["draw"] = "drawing", ["web"] = "surfing", ["carry"] = "carrying", ["error"] = "sweating" };
        public static string Fallback(string act) => Steps.ContainsValue(act) ? "working" : "idle";
        public readonly Dictionary<string, Clip> Clips;
        // Its size on screen in DIP: idle's cell over the skin's scale (2 by default, so a 256-pixel cell is 128 DIP).
        public readonly double Width, Height;
        Skin(Dictionary<string, Clip> clips, double scale) { Clips = clips; Width = Math.Round(clips["idle"].Width / scale); Height = Math.Round(clips["idle"].Height / scale); }

        public static JObject? Json(string path)
        {
            try { return System.IO.File.Exists(path) && new FileInfo(path).Length <= 64 << 10 ? JObject.Parse(System.IO.File.ReadAllText(path)) : null; }
            catch (Exception e) when (e is JsonException || e is IOException || e is UnauthorizedAccessException) { return null; }
        }
        public static JObject? Manifest(string dir) => Json(Path.Combine(dir, "skin.json"));

        // Every named action is checked; a missing or broken one plays idle, and without a readable idle there is no skin.
        public static Skin? Load(string dir, bool builtin = false)
        {
            if (!(Manifest(dir) is JObject m) || !(m["states"] is JObject states)) return null;
            var clips = new Dictionary<string, Clip>();
            foreach (var act in Acts)
                if (states[act] is JObject s && s["file"]?.Type == JTokenType.String)
                    try { clips[act] = Read(dir, (string)s["file"]!, s, builtin); } catch (Refusal) { }
            if (!clips.ContainsKey("idle")) return null;
            var scale = m["scale"]?.Type == JTokenType.Float || m["scale"]?.Type == JTokenType.Integer ? (double)m["scale"]! : 2;
            return new Skin(clips, Math.Max(1, Math.Min(4, scale)));
        }

        // A plain relative path inside the folder, through no link or junction, to a regular file of at most 8 MB.
        public static string File(string dir, string path, params string[] types)
        {
            var parts = path.Split('/');
            var ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
            if (path.Length == 0 || path.IndexOfAny(new[] { '\\', ':', '*', '?', '"', '<', '>', '|' }) >= 0 || parts.Any(p => p == "" || p == "." || p == "..")
                || !(types.Length == 0 ? new[] { "png" } : types).Contains(ext)) throw new Refusal("\"" + path + "\" is not an image in this folder.");
            var full = dir;
            try
            {
                foreach (var p in parts)
                {
                    full = Path.Combine(full, p);
                    if ((System.IO.File.Exists(full) || Directory.Exists(full)) && new FileInfo(full).Attributes.HasFlag(FileAttributes.ReparsePoint))
                        throw new Refusal("\"" + path + "\" goes through a link and cannot be imported.");
                }
                if (!System.IO.File.Exists(full) || new FileInfo(full).Length > 8 << 20) throw new Refusal("\"" + path + "\" does not exist or is larger than 8 MB.");
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is IOException || e is UnauthorizedAccessException)
            { throw new Refusal("\"" + path + "\" could not be read."); }
            return full;
        }

        // Width and height from a PNG's own header; null when it is not a PNG.
        public static (int w, int h)? Png(string path)
        {
            var b = new byte[24];
            try { using var f = System.IO.File.OpenRead(path); if (f.Read(b, 0, 24) < 24) return null; } catch (IOException) { return null; }
            if (b[0] != 0x89 || b[1] != 'P' || b[2] != 'N' || b[3] != 'G' || b[12] != 'I' || b[13] != 'H' || b[14] != 'D' || b[15] != 'R') return null;
            int Big(int o) => b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3];
            return (Big(16), Big(20));
        }

        // A real PNG: a still picture up to 512 × 512, or a grid up to 2048 × 2048 of at most 240 cells up to 512 × 512 each.
        // Built in only: an animated WebP, its canvas and frame times as the build read them from the file.
        public static Clip Read(string dir, string path, JObject s, bool builtin = false)
        {
            var file = builtin ? File(dir, path, "png", "webp") : File(dir, path);
            int? Int(JToken? t) => t?.Type == JTokenType.Integer ? (int?)(long)t : null;
            var webp = file.EndsWith(".webp", StringComparison.OrdinalIgnoreCase);
            var (w, h) = webp ? (Int(s["width"]) ?? 0, Int(s["height"]) ?? 0) : Png(file) ?? (0, 0);
            if (w <= 0 || h <= 0) throw new Refusal("\"" + path + "\" is not a readable PNG.");
            var columns = webp ? 6 : Int(s["columns"]) ?? 0;
            if (columns <= 0)
            {
                if (w > 512 || h > 512) throw new Refusal("\"" + path + "\" exceeds 512×512.");
                return new Clip { File = file, Width = w, Height = h };
            }
            var count = Int(s["count"]) ?? columns;
            var ms = s["ms"] is JArray a ? a.Select(Int).ToArray() : Enumerable.Repeat(Int(s["ms"]) ?? (int?)100, Math.Max(0, Math.Min(count, 240))).ToArray();
            if (!webp && (w > 2048 || h > 2048) || count < 1 || count > 240 || ms.Length != count || ms.Any(x => x == null)) throw new Refusal("\"" + path + "\" has an invalid grid frame count.");
            int rows = (count + columns - 1) / columns, cw = webp ? w : w / columns, ch = webp ? h : h / rows;
            if (cw < 1 || cw > 512 || ch < 1 || ch > 512) throw new Refusal("\"" + path + "\" has grid cells larger than 512×512.");
            return new Clip { File = file, Columns = columns, Width = cw, Height = ch, Delays = ms.Select(x => Math.Max(x!.Value, 40) / 1000.0).ToArray() };
        }
    }

    // Where the pet was last dropped: per monitor (by its device name), the share of that monitor's work area.
    public sealed class PetPlace
    {
        public string? Screen;
        // Tucked into the left, right or top edge of that monitor (peeking out by half), or null.
        public string? Edge;
        public Dictionary<string, double[]> At = new Dictionary<string, double[]>();
    }

    static class Pet
    {
        // The panel's state, highest first: stopping or blocked, handing back, speech heard, recognising, the task
        // running or sent, then a manual pause, an update waiting, the microphone open and quiet, idle. Urgent ones
        // cut a one-off (a fresh error's wait, a done receipt) short.
        public static (string act, bool urgent) Mood(string phase, bool yielding, bool speaking, bool recognizing, bool submitted, bool holding, bool listening)
        {
            if (phase == "stopping" || phase == "blocked" || yielding) return ("wait", true);
            if (speaking) return ("listening", true);
            if (recognizing) return ("thinking", true);
            if (phase == "active") return ("working", true);
            if (submitted) return ("thinking", true);
            if (phase == "paused") return ("wait", false);
            if (holding) return ("thinking", false);
            return (listening ? "listening" : "idle", false);
        }

        public static bool Night(int hour) => hour >= 23 || hour < 5;
        public static bool Busy(string act) => act == "working" || Skin.Steps.ContainsValue(act);
        // The heartbeat's targetBounds {x, y, w, h}: DSH's Windows helper is per-monitor DPI aware, as this app is, so it is in
        // the same physical screen pixels as GetWindowRect, at any scale; nothing is converted.
        public static Native.Rect? Bounds(JToken? t)
        {
            double? N(string k) => t?[k]?.Type == JTokenType.Integer || t?[k]?.Type == JTokenType.Float ? (double?)t![k] : null;
            if (!(t is JObject) || !(N("x") is double x) || !(N("y") is double y) || !(N("w") is double w) || !(N("h") is double h) || w <= 0 || h <= 0) return null;
            return new Native.Rect { Left = (int)Math.Round(x), Top = (int)Math.Round(y), Right = (int)Math.Round(x + w), Bottom = (int)Math.Round(y + h) };
        }
        // Sharing any area (touching edges do not count), as AppKit's CGRect.intersects.
        public static bool Overlaps(Native.Rect a, Native.Rect b) => a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;
        // A rub: within the samples kept (1.2 s), the pointer turned back at least 3 times over at least 36 DIP of travel.
        public static bool Rubbing(IList<(double t, double x)> s)
        {
            int turns = 0;
            double path = 0, last = 0;
            for (var i = 1; i < s.Count; i++)
            {
                var dx = s[i].x - s[i - 1].x;
                if (Math.Abs(dx) < 1) continue;
                if (last != 0 && dx > 0 != last > 0) turns++;
                (path, last) = (path + Math.Abs(dx), dx);
            }
            return turns >= 3 && path >= 36;
        }
        // What am I up to: the same ready-made line as the Mac (native/main.swift), sent like any typed line; nothing runs until it is chosen.
        public const string Glance = "What am I up to", GlanceLine = "Take a look at what the window in front of me is doing and give me one or two practical suggestions, or ask whether I'd like you to lend a hand.";

        public static (int x, int y) Origin(double[] at, int w, int h, Native.Rect work, int margin)
        {
            double fw = work.Right - work.Left - w - 2 * margin, fh = work.Bottom - work.Top - h - 2 * margin;
            double Clamp(double v) => Math.Min(Math.Max(v, 0), 1);
            return ((int)Math.Round(work.Left + margin + (fw > 0 ? fw * Clamp(at[0]) : fw / 2)), (int)Math.Round(work.Top + margin + (fh > 0 ? fh * Clamp(at[1]) : fh / 2)));
        }
        public static double[] Share(int x, int y, int w, int h, Native.Rect work, int margin)
        {
            double fw = work.Right - work.Left - w - 2 * margin, fh = work.Bottom - work.Top - h - 2 * margin;
            return new[] { fw > 0 ? (x - work.Left - margin) / fw : 0.5, fh > 0 ? (y - work.Top - margin) / fh : 0.5 };
        }
        // Kept inside the work area, and pulled to an edge within `pull` of it.
        public static (int x, int y) Snap(Native.Rect pet, Native.Rect work, int margin, int pull)
        {
            int Axis(int v, int len, int lo, int hi)
            {
                int a = lo + margin, b = hi - len - margin;
                if (b <= a) return (lo + hi - len) / 2;
                var c = Math.Min(Math.Max(v, a), b);
                return c - a < pull ? a : b - c < pull ? b : c;
            }
            return (Axis(pet.Left, pet.Right - pet.Left, work.Left, work.Right), Axis(pet.Top, pet.Bottom - pet.Top, work.Top, work.Bottom));
        }
        // Dropped within `pull` of the work area's left, right or top edge (or past it): that edge, to hide in.
        public static string? Edge(Native.Rect pet, Native.Rect work, int pull) =>
            pet.Left - work.Left <= pull ? "left" : work.Right - pet.Right <= pull ? "right" : pet.Top - work.Top <= pull ? "top" : null;
        // At that edge, half of it out of the work area while hiding (or, `whole`, peeking round the left or right edge, right
        // against it), or wholly in it, `margin` from the edge.
        public static (int x, int y) Tuck(Native.Rect pet, Native.Rect work, string edge, bool hide, int margin, bool whole = false)
        {
            int w = pet.Right - pet.Left, h = pet.Bottom - pet.Top;
            if (edge == "left") return (hide ? work.Left - (whole ? 0 : w / 2) : work.Left + margin, pet.Top);
            if (edge == "right") return (hide ? work.Right - (whole ? w : w / 2) : work.Right - w - margin, pet.Top);
            return (pet.Left, hide ? work.Top - h / 2 : work.Top + margin);
        }
        // A window that covers its whole monitor: a full-screen video, game or remote desktop.
        public static bool Covers(Native.Rect window, Native.Rect monitor) =>
            window.Left <= monitor.Left && window.Top <= monitor.Top && window.Right >= monitor.Right && window.Bottom >= monitor.Bottom;

        // The panel's card (width × height) centred on the pet: above it in the lower half of the screen, below it near
        // the top, the other side when only that one has room; whole inside the work area. Its top left.
        public static (int x, int y) Anchor(int width, int height, Native.Rect pet, Native.Rect work, int margin, int gap)
        {
            var x = Math.Max(work.Left + margin, Math.Min((pet.Left + pet.Right) / 2 - width / 2, work.Right - width - margin));
            bool up = pet.Top - gap - (work.Top + margin) >= height, down = work.Bottom - margin - (pet.Bottom + gap) >= height;
            var above = (pet.Top + pet.Bottom) / 2 > (work.Top + work.Bottom) / 2 ? up || !down : up && !down;
            var top = above ? pet.Top - gap - height : pet.Bottom + gap;
            return (x, Math.Max(work.Top + margin, Math.Min(top, work.Bottom - margin - height)));
        }
    }

    // The looks: "bluebell" (built in, the repository's WebP beside Deepfall.exe),
    // "capsule", or "skin:<id>" for a folder imported into the data folder's skins.
    public static class Shelf
    {
        public static string Dir => Path.Combine(Paths.Data, "skins");
        public static string Builtin => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "skins", "bluebell");
        public static string? Folder(string? look, string? shelf = null, string? builtin = null)
        {
            if (look == null || look == "bluebell") return builtin ?? Builtin;
            return look.StartsWith("skin:") && Guid.TryParseExact(look.Substring(5), "N", out _) ? Path.Combine(shelf ?? Dir, look.Substring(5)) : null;
        }
        // Imported skins: id, name, author, license. A leftover of an unfinished import goes.
        public static List<string[]> List(string? shelf = null, bool importing = false)
        {
            var dir = shelf ?? Dir;
            var list = new List<string[]>();
            if (!Directory.Exists(dir)) return list;
            foreach (var path in Directory.GetDirectories(dir).OrderBy(p => p, StringComparer.Ordinal))
            {
                var id = Path.GetFileName(path);
                if (id.StartsWith(".staging-")) { if (!importing) try { Directory.Delete(path, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } continue; }
                if (!Guid.TryParseExact(id, "N", out _) || !(Skin.Manifest(path) is JObject m)) continue;
                list.Add(new[] { id, (string?)m["name"] ?? id, (string?)m["author"] ?? "Not provided", (string?)m["license"] ?? "Not provided" });
            }
            return list;
        }

        // Rows and frame times of a community pet.json's classic atlas (1536 wide, 192 × 208 cells): idle, jumping,
        // waiting, running, review. The cutter reads the atlas (any picture Windows can read) and writes one PNG strip per row.
        public static readonly (string act, int row, int[] ms)[] Classic = { ("idle", 0, new[] { 280, 110, 110, 140, 140, 320 }), ("done", 4, new[] { 140, 140, 140, 140, 280 }),
            ("wait", 6, new[] { 150, 150, 150, 150, 150, 260 }), ("working", 7, new[] { 120, 120, 120, 120, 120, 220 }), ("thinking", 8, new[] { 150, 150, 150, 150, 150, 280 }) };
        public delegate void Cutter(string atlas, int tall, string stage);

        // Converted into a staging folder beside the skins, which becomes a skin under a new name once everything passed.
        public static string Install(string src, Cutter cut, string? shelf = null)
        {
            var id = Guid.NewGuid().ToString("N");
            var stage = Path.Combine(shelf ?? Dir, ".staging-" + id);
            Directory.CreateDirectory(stage);
            try { Convert(src, stage, cut); Directory.Move(stage, Path.Combine(shelf ?? Dir, id)); return id; }
            catch { try { Directory.Delete(stage, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } throw; }
        }

        // A folder the user picked, with skin.json (the PNGs it names), a community pet.json, or a single PNG as idle, into
        // the staging folder made before. Only the pictures used are read and copied; nothing in the folder runs.
        public static void Convert(string src, string stage, Cutter cut)
        {
            JObject manifest, states = new JObject();
            if (Skin.Manifest(src) is JObject m)
            {
                if (!(m["states"] is JObject named)) throw new Refusal("skin.json has no states.");
                long bytes = 0;
                foreach (var act in Skin.Acts)
                {
                    if (!(named[act] is JObject s) || s["file"]?.Type != JTokenType.String) continue;
                    var clip = Skin.Read(src, (string)s["file"]!, s);
                    if ((bytes += new FileInfo(clip.File).Length) > 24 << 20) throw new Refusal("The images total more than 24 MB.");
                    System.IO.File.Copy(clip.File, Path.Combine(stage, act + ".png"));
                    var state = new JObject { ["file"] = act + ".png" };
                    foreach (var k in new[] { "columns", "count", "ms" }) if (s[k] != null) state[k] = s[k];
                    states[act] = state;
                }
                manifest = new JObject(m.Properties().Where(p => new[] { "name", "author", "license", "attribution", "scale" }.Contains(p.Name)));
            }
            else if (Skin.Json(Path.Combine(src, "pet.json")) is JObject pet)
            {
                var version = pet["spriteVersionNumber"]?.Type == JTokenType.Integer ? (int)pet["spriteVersionNumber"]! : 1;
                var sheet = pet["spritesheetPath"]?.Type == JTokenType.String ? (string)pet["spritesheetPath"]! : "spritesheet.webp";
                cut(Skin.File(src, sheet, "png", "webp"), version == 2 ? 2288 : 1872, stage);
                foreach (var (act, _, ms) in Classic) states[act] = new JObject { ["file"] = act + ".png", ["columns"] = ms.Length, ["count"] = ms.Length, ["ms"] = new JArray(ms) };
                manifest = new JObject { ["name"] = (string?)pet["displayName"] ?? Path.GetFileName(src), ["scale"] = 1.625 };
            }
            else
            {
                var pngs = Directory.EnumerateFiles(src, "*.png").Where(f => !Path.GetFileName(f).StartsWith(".")).Take(2).ToList();
                if (pngs.Count != 1) throw new Refusal("The folder has no skin.json or pet.json and does not contain exactly one PNG.");
                var clip = Skin.Read(src, Path.GetFileName(pngs[0]), new JObject());
                System.IO.File.Copy(clip.File, Path.Combine(stage, "idle.png"));
                states["idle"] = new JObject { ["file"] = "idle.png" };
                manifest = new JObject { ["name"] = Path.GetFileName(src.TrimEnd('\\', '/')) };
            }
            manifest["format"] = "deepfall-skin/1";
            manifest["states"] = states;
            System.IO.File.WriteAllText(Path.Combine(stage, "skin.json"), manifest.ToString(Formatting.Indented));
            if (Skin.Load(stage) == null) throw new Refusal("The skin has no playable idle animation.");
        }
    }
}
