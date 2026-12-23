// The engine the host runs on, fetched on first start instead of shipped: Node 26.15.1, checked against the SHA-256
// nodejs.org publishes, and the DSH host from the lockfile this release carries, each package checked by npm against
// its sha512 there. It lives in %LOCALAPPDATA%\Deepfall\Runtime beside the data folder, outside Velopack's install
// folder, which an upgrade or a repair replaces whole: fetched once (about 173 MB), kept while the lockfile is the same.
// Each piece comes from whichever of the official source and npmmirror's public copy answers first, the other on failure.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Deepfall
{
    public static class Runtime
    {
        public const string Node = "26.15.1";
        const string NodeSha = "d2547f11d5f9b9d227c73ae32ce7c47ea9acfdf1fe77421268909c5e0c37de1e";   // SHASUMS256.txt, node-v26.15.1-win-x64.zip
        static readonly string[] NodeSources = { "https://nodejs.org/dist/", "https://npmmirror.com/mirrors/node/" };
        static readonly string[] Registries = { "https://registry.npmjs.org/", "https://registry.npmmirror.com/" };
        const string Animator = @"@deepseek-ai\dsh-cua-animations\native\bin\win32-x64";
        public static string Root => Path.Combine(Paths.Local, "Deepfall", "Runtime");
        static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        // npm and its install scripts, in a job of their own: restarting the host does not end them, quitting does.
        static readonly IntPtr job = Native.CreateKillOnCloseJob(), officeJob = Native.CreateKillOnCloseJob();
        static Runtime() => ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;

        // node.exe and the DSH folder, ready; `app` holds runtime\package.json, package-lock.json and the animator CI built.
        public static async Task<string[]> Ensure(string app, string root, Action<string>? say, CancellationToken stop)
        {
            Directory.CreateDirectory(root);
            // A run cut short leaves its staging folders, which go, and the download part, which resumes.
            Discard(Directory.GetDirectories(root, ".s-*").Concat(Directory.GetDirectories(root, ".x-*")).ToArray());
            var node = Path.Combine(root, "node-" + Node);
            if (!File.Exists(Path.Combine(node, "node.exe")) || !File.Exists(Path.Combine(node, @"node_modules\npm\bin\npm-cli.js"))) await FetchNode(root, node, say, stop);
            var source = Path.Combine(app, "runtime");
            var animator = Path.Combine(source, "animator");
            var dsh = Path.Combine(root, "dsh-" + Sha256(Path.Combine(source, "package-lock.json")).Substring(0, 8));
            // The same lockfile with a newer animator in the app: only the animator is copied again.
            Animate(animator, dsh);
            if (Missing(dsh, animator).Count > 0) await InstallDsh(node, source, animator, dsh, root, say, stop);
            // Both ready: an engine update's earlier node-* and dsh-* go aside at once (a rename) and away in the background, best
            // effort, so the first start after it does not wait the half minute their 600 MB take; one still locked stays for next time.
            var old = new List<string>();
            foreach (var d in Directory.GetDirectories(root, "node-*").Concat(Directory.GetDirectories(root, "dsh-*")))
                if (!string.Equals(d, node, StringComparison.OrdinalIgnoreCase) && !string.Equals(d, dsh, StringComparison.OrdinalIgnoreCase))
                    try { var aside = Path.Combine(root, ".x-" + Id()); Directory.Move(d, aside); old.Add(aside); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            Discard(old.ToArray());
            return new[] { Path.Combine(node, "node.exe"), dsh };
        }

        // What the host needs, checked after every install and before every start: npm can end well without an optional
        // package that failed to download, and a folder can lose files later.
        public static List<string> Missing(string dsh, string animator)
        {
            var need = new List<string> { @"@deepseek-ai\dsh\lib\bin.js", @".bin\dsh.cmd", @".bin\pnpm.cmd", @"pnpm\bin\pnpm.mjs",
                @"@deepseek-ai\dsh-cua-windows\native\bin\win-x64\dsh-cua-windows.exe", @"@deepseek-ai\dsh-speech-to-text-deepseek\package.json",
                @"@koromix\koffi-win32-x64\win32_x64", @"node-pty\prebuilds\win32-x64\conpty.node" };
            if (File.Exists(Path.Combine(animator, "dsh-cua-animator.exe"))) need.Add(Animator + @"\dsh-cua-animator.exe");
            return need.Where(f => { var p = Path.Combine(dsh, "node_modules", f); return !File.Exists(p) && !Directory.Exists(p); }).ToList();
        }

        static async Task FetchNode(string root, string node, Action<string>? say, CancellationToken stop)
        {
            var name = "node-v" + Node + "-win-x64";
            var part = Path.Combine(root, name + ".zip.part");
            var path = "v" + Node + "/" + name + ".zip";
            var sources = await Order(NodeSources, path, stop);
            var clock = Stopwatch.StartNew();
            var why = "";
            // Each source at most twice, resuming what the attempt before left; a file that fails the check goes, and the
            // next attempt starts from zero.
            foreach (var s in sources.Concat(sources))
            {
                var mirror = s == NodeSources[0] ? "" : " (China mirror)";
                try { await Fetch(s + path, part, got => say?.Invoke($"Preparing 1/3: Downloading Node.js {Node}{mirror} — {got / 1e6:0.0} / 41.2 MB downloaded, {clock.Elapsed.TotalSeconds:0}s elapsed"), stop); }
                catch (Exception e) when (!stop.IsCancellationRequested) { why = e.Message; continue; }
                if (Sha256(part) == NodeSha) { why = ""; break; }
                File.Delete(part);
                why = "checksum mismatch";
            }
            if (why != "") throw new Exception("Could not download Node.js (" + why + "). Check your network connection and click Retry. Log: " + Paths.Log);
            say?.Invoke("Preparing 1/3: Extracting Node.js…");
            var stage = Path.Combine(root, ".s-" + Id());
            ZipFile.ExtractToDirectory(part, stage);
            stop.ThrowIfCancellationRequested();
            Swap(Path.Combine(stage, name), node);   // the zip's own folder, under its final name in one step
            Remove(stage);
            File.Delete(part);
        }

        static async Task InstallDsh(string node, string source, string animator, string dsh, string root, Action<string>? say, CancellationToken stop)
        {
            var stage = Path.Combine(root, ".s-" + Id());
            Directory.CreateDirectory(stage);
            foreach (var f in new[] { "package.json", "package-lock.json" }) File.Copy(Path.Combine(source, f), Path.Combine(stage, f));
            // npm reads none of the user's settings: empty user and global files of its own (npm refuses one file for both).
            foreach (var f in new[] { "npmrc", "npmrc-global" }) File.WriteAllText(Path.Combine(root, f), "");
            var cache = Path.Combine(root, "npm-cache");
            var clock = Stopwatch.StartNew();
            var why = "";
            long seen = 0;   // what npm's cache holds so far, the downloaded part kept across retries; never shown going back
            // Each source once, with one short retry; the second reuses from the cache what the first downloaded, by its sha512.
            foreach (var registry in await Order(Registries, "pnpm/-/pnpm-11.29.1.tgz", stop))
            {
                var mirror = registry == Registries[0] ? "" : " (China mirror)";
                var code = await Npm(node, registry, stage, cache, root, () => say?.Invoke($"Preparing 2/3: Installing the official DeepSeek background engine{mirror} — {(seen = Math.Max(seen, Size(cache))) / 1e6:0} MB / about 132 MB downloaded, {clock.Elapsed.TotalSeconds:0}s elapsed"), stop);
                Animate(animator, stage);
                var lacking = Missing(stage, animator);
                if (code == 0 && lacking.Count == 0) { why = ""; break; }
                why = code != 0 ? "npm exited with code " + code : "missing " + string.Join(", ", lacking);
            }
            if (why != "") { Remove(stage); throw new Exception("The background engine could not be installed (" + why + "). The downloaded portion remains in the cache. Check your network connection and click Retry. Log: " + Paths.Log); }
            stop.ThrowIfCancellationRequested();
            Swap(stage, dsh);
            Remove(cache);
        }

        // The optional office extension (Settings › Experience): its own Python 3.14 from python-build-standalone, checked against
        // the SHA-256 that project publishes, and the packages pinned in the plugin's src/office.txt, each checked by pip
        // against PyPI's; wheels only. Beside Runtime, shared by the installed and the portable app; uninstalling the app keeps it.
        public static string Office => Environment.GetEnvironmentVariable("DEEPFALL_OFFICE_VENV") is string v && v != "" ? v : Path.Combine(Paths.Local, "Deepfall", "office-venv");
        const string Python = "20261215/cpython-3.14.11%2B20261215-x86_64-pc-windows-msvc-install_only_stripped.tar.gz";
        const string PythonSha = "2f672c11688b2da2978d8cdad544ae6b8260e015a913f0890b57855da0d7a69d";
        static readonly string[] PythonSources = { "https://github.com/astral-sh/python-build-standalone/releases/download/",
            "https://registry.npmmirror.com/-/binary/python-build-standalone/", "https://mirror.nju.edu.cn/github-release/astral-sh/python-build-standalone/" };
        static readonly string[] Indexes = { "https://pypi.org/simple/", "https://pypi.tuna.tsinghua.edu.cn/simple/", "https://mirrors.ustc.edu.cn/pypi/simple/" };

        public static async Task InstallOffice(string requirements, Action<string> say, CancellationToken stop)
        {
            var part = Office + ".part";
            Remove(part);
            Directory.CreateDirectory(part);
            try
            {
                var clock = Stopwatch.StartNew();
                var tgz = Path.Combine(part, "python.tar.gz");
                var why = "";
                foreach (var s in await Order(PythonSources, Python, stop))
                {
                    try { await Fetch(s + Python, tgz, got => say($"Installing: Downloading Python 3.14 from {new Uri(s).Host} — {got / 1e6:0.0} / 23.8 MB downloaded, {clock.Elapsed.TotalSeconds:0}s elapsed"), stop); }
                    catch (Exception e) when (!stop.IsCancellationRequested) { why = e.Message; continue; }
                    if (Sha256(tgz) == PythonSha) { why = ""; break; }
                    File.Delete(tgz);
                    why = "checksum mismatch";
                }
                if (why != "") throw new Exception("Could not download Python (" + why + "). Both the official source and the China mirror failed.");
                say("Installing: Extracting Python…");
                if (await Exec(Path.Combine(Environment.SystemDirectory, "tar.exe"), new[] { "-xzf", tgz, "-C", part }, () => { }, stop) != 0) throw new Exception("Failed to extract Python.");
                var python = Path.Combine(part, "python", "python.exe");
                why = "the official source and the China mirror both failed";
                foreach (var index in await Order(Indexes, "lxml/", stop))
                    if (await Exec(python, new[] { "-I", "-m", "pip", "--isolated", "install", "--disable-pip-version-check", "--no-input", "--only-binary", ":all:", "--require-hashes",
                        "--no-warn-script-location", "--progress-bar", "off", "--timeout", "15", "--retries", "1", "--cache-dir", Path.Combine(part, "cache"), "-i", index, "-r", requirements },
                        () => say($"Installing: Word, Excel, and PowerPoint components from {new Uri(index).Host} — {clock.Elapsed.TotalSeconds:0}s elapsed"), stop) == 0) { why = ""; break; }
                if (why != "") throw new Exception("The components could not be installed (" + why + ").");
                if (await Exec(python, new[] { "-I", "-c", "import docx, openpyxl, pptx, lxml" }, () => { }, stop) != 0) throw new Exception("The installed components failed to load.");
                Swap(Path.Combine(part, "python"), Office);
            }
            finally { Remove(part); }
        }

        // Removed through a rename, so a host starting meanwhile never sees half of it; false while its files are in use.
        public static bool RemoveOffice()
        {
            var aside = Office + ".x";
            Remove(aside);
            try { if (Directory.Exists(Office)) Directory.Move(Office, aside); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
            Remove(aside);
            return true;
        }

        // A child of a job of its own (cancelling ends it and its children, never the engine's npm), without the key, its output in the host log.
        static async Task<int> Exec(string exe, string[] args, Action tick, CancellationToken stop)
        {
            var start = new ProcessStartInfo(exe, string.Join(" ", args.Select(Host.Quote))) { WorkingDirectory = Path.GetDirectoryName(exe)! };
            start.EnvironmentVariables.Remove("DEEPSEEK_API_KEY");
            return await Exec(start, officeJob, tick, stop);
        }
        static async Task<int> Exec(ProcessStartInfo start, IntPtr job, Action tick, CancellationToken stop)
        {
            using var p = Host.Spawn(start, job);
            using (stop.Register(() => Native.TerminateJobObject(job, 1)))
                while (!p.WaitForExit(0)) { tick(); await Task.Delay(1000); }
            p.WaitForExit();
            stop.ThrowIfCancellationRequested();
            return p.ExitCode;
        }

        static async Task<int> Npm(string node, string registry, string stage, string cache, string root, Action tick, CancellationToken stop)
        {
            var args = new[] { Path.Combine(node, @"node_modules\npm\bin\npm-cli.js"), "ci", "--prefix", stage, "--cache", cache, "--registry", registry,
                "--replace-registry-host=always", "--fetch-retries=1", "--fetch-retry-mintimeout=2000", "--fetch-retry-maxtimeout=5000", "--no-audit", "--no-fund", "--no-update-notifier", "--loglevel=error",
                "--userconfig", Path.Combine(root, "npmrc"), "--globalconfig", Path.Combine(root, "npmrc-global") };
            var start = new ProcessStartInfo(Path.Combine(node, "node.exe"), string.Join(" ", args.Select(Host.Quote))) { WorkingDirectory = root };
            var env = start.EnvironmentVariables;
            env.Remove("DEEPSEEK_API_KEY");
            env["PATH"] = node + ";" + env["PATH"];
            // .NET downloads through the system proxy, npm only through its own setting: the system's proxy for this
            // registry goes to this one npm, unless the user set one; a direct connection passes nothing.
            var target = new Uri(registry);
            var proxy = WebRequest.GetSystemWebProxy().GetProxy(target);
            if (!new[] { "HTTPS_PROXY", "npm_config_https_proxy", "npm_config_proxy" }.Any(k => !string.IsNullOrEmpty(env[k])) && proxy != null && proxy != target)
                env["npm_config_https_proxy"] = env["npm_config_proxy"] = proxy.ToString();
            return await Exec(start, job, tick, stop);
        }

        // The source that starts sending the first 64 KB of a real file first; neither within 4 s keeps the given order.
        // Only an order: a failed download still tries the other. DEEPFALL_MIRROR=official or npmmirror names the first.
        static async Task<string[]> Order(string[] sources, string path, CancellationToken stop)
        {
            var pick = Environment.GetEnvironmentVariable("DEEPFALL_MIRROR");
            if (pick == "official" || pick == "npmmirror") return pick == "official" ? sources : new[] { sources[1], sources[0] };
            using var race = CancellationTokenSource.CreateLinkedTokenSource(stop);
            var probes = sources.Select(async s =>
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, s + path);
                req.Headers.Range = new RangeHeaderValue(0, 65535);
                using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, race.Token);
                res.EnsureSuccessStatusCode();
                using var body = await res.Content.ReadAsStreamAsync();
                if (await body.ReadAsync(new byte[4096], 0, 4096, race.Token) <= 0) throw new IOException();
                return s;
            }).ToList();
            var timeout = Task.Delay(4000, stop);
            try
            {
                while (probes.Count > 0)
                {
                    var done = await Task.WhenAny(probes.Cast<Task>().Append(timeout));
                    if (done == timeout) break;
                    var probe = (Task<string>)done;
                    probes.Remove(probe);
                    if (probe.Status == TaskStatus.RanToCompletion) return new[] { probe.Result }.Concat(sources.Where(s => s != probe.Result)).ToArray();
                }
            }
            finally { race.Cancel(); }
            stop.ThrowIfCancellationRequested();
            return sources;
        }

        // Resumed from the part already there when the source sends that range; a 200 starts over, a 416 means it is whole
        // (the hash decides). A source that sends nothing for 30 s is given up for the next.
        static async Task Fetch(string url, string file, Action<long> got, CancellationToken stop)
        {
            var have = File.Exists(file) ? new FileInfo(file).Length : 0;
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (have > 0) req.Headers.Range = new RangeHeaderValue(have, null);
            using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, stop);
            if ((int)res.StatusCode == 416) return;
            res.EnsureSuccessStatusCode();
            var resume = res.StatusCode == HttpStatusCode.PartialContent && res.Content.Headers.ContentRange?.From == have;
            using var body = await res.Content.ReadAsStreamAsync();
            using var part = new FileStream(file, resume ? FileMode.Append : FileMode.Create, FileAccess.Write);
            var buffer = new byte[1 << 16];
            var shown = Stopwatch.StartNew();
            while (true)
            {
                var read = body.ReadAsync(buffer, 0, buffer.Length, stop);
                if (await Task.WhenAny(read, Task.Delay(30_000, stop)) != read) { stop.ThrowIfCancellationRequested(); throw new TimeoutException("No data received for 30 seconds."); }
                var n = await read;
                if (n == 0) return;
                await part.WriteAsync(buffer, 0, n, stop);
                if (shown.ElapsedMilliseconds >= 500) { shown.Restart(); got(part.Length); }
            }
        }

        // The window border animator CI built with the .NET SDK, which users do not have: copied into the host, and again
        // only when the app carries another build (its record names the executable's SHA-256). One in use stays until next time.
        static void Animate(string animator, string dsh)
        {
            var record = Path.Combine(animator, "dsh-cua-animator.json");
            var to = Path.Combine(dsh, "node_modules", Animator);
            if (!File.Exists(record) || !Directory.Exists(Path.Combine(dsh, "node_modules", @"@deepseek-ai\dsh-cua-animations")) ||
                File.Exists(Path.Combine(to, "dsh-cua-animator.json")) && File.ReadAllText(Path.Combine(to, "dsh-cua-animator.json")) == File.ReadAllText(record)) return;
            try
            {
                foreach (var f in Directory.GetFiles(animator, "*", SearchOption.AllDirectories).OrderBy(f => f == record))
                {
                    var target = Path.Combine(to, f.Substring(animator.Length + 1));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(f, target, true);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }

        // Moved in whole: a folder under its final name is always complete. One there before is set aside, then removed.
        static void Swap(string from, string to)
        {
            if (Directory.Exists(to)) { var aside = Path.Combine(Path.GetDirectoryName(to)!, ".x-" + Id()); Directory.Move(to, aside); Remove(aside); }
            Directory.Move(from, to);
        }
        internal static long Size(string dir)
        {
            try { return Directory.Exists(dir) ? new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return 0; }   // a file npm moved meanwhile: the next second counts it
        }
        static void Remove(string dir) { try { Directory.Delete(dir, true); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } }
        // Folders already set aside under a name nothing uses: deleted off the start's way; what is left is the next start's.
        static void Discard(string[] dirs) { if (dirs.Length > 0) Task.Run(() => { foreach (var d in dirs) Remove(d); }); }
        static string Id() => Guid.NewGuid().ToString("N").Substring(0, 8);
        public static string Sha256(string file)
        {
            using var f = File.OpenRead(file);
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
        }
    }
}
