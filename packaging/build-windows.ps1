# Builds the Windows download on a Windows machine with Node, the .NET 10 SDK and Visual Studio's C++ tools (GitHub's
# windows-latest): the plugin package (the Mac's esbuild bundle, without the Mac panel or the skins), the WPF panel with
# Bluebell's WebP and Google's libwebp to read them, the lockfile of the DSH host and DSH's own Windows border animator, and
# one Velopack per-user installer. Node and the DSH host are not in it: the panel fetches them on first start
# (Runtime.cs). The optional office engine (about 74 MB) is left out of the host's lockfile.
#   pwsh packaging/build-windows.ps1 [-Out dist/windows] [-FeedUrl https://<update folder>]
# -FeedUrl is built into the panel for Velopack's update check; the source names no feed.
# packaging/runtime/package-lock.json comes from `npm install --package-lock-only --ignore-scripts` on npmmirror (a
# version there is on the official registry too, not always the other way), each entry's sha512 then checked against
# the official registry; package-lock.win32.json is the same less the six office engine packages and their references.
param([string]$Out = 'dist/windows', [string]$FeedUrl = '')
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Set-Location (Split-Path $PSScriptRoot)
if ($FeedUrl -and $FeedUrl -notmatch '^https://') { throw '-FeedUrl must be an https URL.' }
$package = Get-Content package.json -Raw | ConvertFrom-Json
$version = $package.version
$stage = Join-Path $Out 'stage'
$tar = "$env:SystemRoot\System32\tar.exe"
if (Test-Path $Out) { Remove-Item -Recurse -Force $Out }
New-Item -ItemType Directory -Force (Join-Path $stage 'plugin'), (Join-Path $stage 'runtime') | Out-Null

Write-Host '1. Plugin package (Windows ignores the skins inside and the Mac lockfile, so remove them when repacking)'
npm run build:win
npm pack --pack-destination (Join-Path $stage 'plugin')
$tgz = Join-Path $stage "plugin/dsh-flash-control-$version.tgz"
$unpacked = Join-Path $Out 'plugin'
New-Item -ItemType Directory -Force $unpacked | Out-Null
& $tar -xzf $tgz -C $unpacked
Remove-Item -Recurse -Force (Join-Path $unpacked 'package/skins'), (Join-Path $unpacked 'package/packaging')
& $tar -czf $tgz -C $unpacked package

Write-Host '2. Windows lockfiles for the floating panel and DSH host'
dotnet publish native/windows/Deepfall.Windows.csproj -c Release -o $stage "-p:DeepfallFeed=$FeedUrl" "-p:Version=$version"
Copy-Item packaging/runtime/package.json (Join-Path $stage 'runtime')
Copy-Item packaging/runtime/package-lock.win32.json (Join-Path $stage 'runtime/package-lock.json')

Write-Host '3. Build machine runtime: download Node with the same code the floating panel uses on first launch, then install the DSH host from the lockfile (needed for compiling the animator and checking updates; not packaged)'
$runtime = Join-Path (Resolve-Path $Out).Path 'runtime'
$ensure = { param($exe, $app, $root) [void][Reflection.Assembly]::LoadFrom($exe); [Deepfall.Runtime]::Ensure($app, $root, $null, [Threading.CancellationToken]::None).GetAwaiter().GetResult() }
$clock = [Diagnostics.Stopwatch]::StartNew()
try { $ready = @(powershell -NoProfile -Command $ensure -args (Resolve-Path "$stage/Deepfall.exe").Path, (Resolve-Path $stage).Path, $runtime) }
finally { $log = "$env:LOCALAPPDATA\Deepfall\Data\home\logs\host.log"; if (Test-Path $log) { Get-Content $log -Tail 40 } }
$node = $ready[-2]; $dsh = $ready[-1]
if (-not (Test-Path $node) -or -not (Test-Path $dsh)) { throw "Runtime setup failed: $ready" }
'Runtime ready in {0:N0} s, {1:N0} bytes: {2}, {3}' -f $clock.Elapsed.TotalSeconds, (Get-ChildItem $runtime -Recurse -File | Measure-Object Length -Sum).Sum, $node, $dsh

Write-Host '4. Window border and cursor animations (DSH''s own script, built into the package and copied to the host on first launch)'
& $node (Join-Path $dsh 'node_modules/@deepseek-ai/dsh-cua-animations/native/build.mjs') --arch x64 --output-directory (Join-Path (Resolve-Path $stage).Path 'runtime/animator')

Write-Host '5. Bluebell desktop pet: the repository''s 21 WebP files as-is, plus per-frame milliseconds and canvas dimensions (read from ANMF and VP8X chunks; ImageMagick reports units that vary by version)'
$skin = Join-Path $stage 'skins/bluebell'
New-Item -ItemType Directory -Force $skin | Out-Null
$source = Get-Content skins/bluebell/skin.json -Raw | ConvertFrom-Json
$states = [ordered]@{}
foreach ($state in $source.states.PSObject.Properties) {
  $webp = Join-Path skins/bluebell $state.Value.file
  # Frame times: 24 bits at offset 12 of each ANMF chunk's data. The canvas: 24 bits each, less one, at 4 and 7 of VP8X's.
  $bytes = [IO.File]::ReadAllBytes((Resolve-Path $webp)); $ms = @(); $at = 12; $w = 0; $h = 0
  while ($at + 8 -le $bytes.Length) {
    $size = [BitConverter]::ToInt32($bytes, $at + 4)
    $chunk = [Text.Encoding]::ASCII.GetString($bytes, $at, 4)
    if ($chunk -eq 'ANMF') { $ms += $bytes[$at + 20] + 256 * $bytes[$at + 21] + 65536 * $bytes[$at + 22] }
    if ($chunk -eq 'VP8X') { $w = 1 + $bytes[$at + 12] + 256 * $bytes[$at + 13] + 65536 * $bytes[$at + 14]; $h = 1 + $bytes[$at + 15] + 256 * $bytes[$at + 16] + 65536 * $bytes[$at + 17] }
    $at += 8 + $size + $size % 2
  }
  if ($ms.Count -lt 1 -or $ms.Count -gt 240 -or ($ms | Where-Object { $_ -lt 20 }) -or $w -lt 1 -or $w -gt 512 -or $h -lt 1 -or $h -gt 512) { throw "$($state.Name): could not read frame durations or canvas dimensions correctly" }
  Copy-Item $webp $skin
  $states[$state.Name] = [ordered]@{ file = $state.Value.file; count = $ms.Count; ms = $ms; width = $w; height = $h }
}
[ordered]@{ format = $source.format; name = $source.name; author = $source.author; license = $source.license; scale = $source.scale; states = $states } |
  ConvertTo-Json -Depth 5 | Set-Content -Encoding utf8NoBOM (Join-Path $skin 'skin.json')
Copy-Item skins/bluebell/LICENSE-ARTWORK $skin

Write-Host '6. WebP decoder library: Google''s official libwebp 1.6.0 static library (static C runtime) linked into one DLL that depends only on KERNEL32'
$zip = Join-Path $Out 'libwebp.zip'
Invoke-WebRequest https://storage.googleapis.com/downloads.webmproject.org/releases/webp/libwebp-1.6.0-windows-x64.zip -OutFile $zip
if ((Get-FileHash $zip -Algorithm SHA256).Hash -ne '48886F506B21F62E4661F0F4CBFCA19800897C385128E8902542D29A950C93F1') { throw 'libwebp checksum verification failed.' }
Expand-Archive $zip $Out
$lib = Join-Path $Out 'libwebp-1.6.0-windows-x64/lib'
$dll = Join-Path $Out 'webp/deepfall_webp.dll'
New-Item -ItemType Directory -Force (Split-Path $dll) | Out-Null
$vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
Import-Module (Join-Path $vs 'Common7/Tools/Microsoft.VisualStudio.DevShell.dll')
Enter-VsDevShell -VsInstallPath $vs -SkipAutomaticLocation -DevCmdArguments '-arch=x64 -host_arch=x64' | Out-Null
$exports = 'WebPAnimDecoderOptionsInitInternal', 'WebPAnimDecoderNewInternal', 'WebPAnimDecoderGetInfo', 'WebPAnimDecoderGetNext', 'WebPAnimDecoderDelete'
link /DLL /NOLOGO /MACHINE:X64 /OPT:REF /OPT:ICF "/OUT:$dll" (Join-Path $lib 'libwebpdemux.lib') (Join-Path $lib 'libwebp.lib') ($exports | ForEach-Object { "/EXPORT:$_" })
$exported = @(dumpbin /NOLOGO /EXPORTS $dll | Select-String '\s(WebP\w+)$' | ForEach-Object { $_.Matches[0].Groups[1].Value })
$imports = @(dumpbin /NOLOGO /DEPENDENTS $dll | Select-String '^\s+(\S+\.dll)$' | ForEach-Object { $_.Matches[0].Groups[1].Value })
"Exports: $($exported -join ', ')"
"Imports: $($imports -join ', ')"
if (Compare-Object ($exported | Sort-Object) ($exports | Sort-Object)) { throw 'The exports do not match these 5 functions.' }
if ($imports.Count -ne 1 -or $imports[0] -ne 'KERNEL32.dll') { throw 'The DLL depends on DLLs other than KERNEL32.' }
Copy-Item $dll $stage
Copy-Item third-party/LICENSE.libwebp (Join-Path $stage 'LICENSE.libwebp.txt')

Write-Host '7. Velopack installer'
dotnet tool update --global vpk --version 1.2.161
vpk pack --packId DeepfallApp --packVersion $version --packDir $stage --mainExe Deepfall.exe --packTitle Deepfall `
  --packAuthors 'Deepfall contributors' --icon native/windows/Deepfall.ico --outputDir (Join-Path $Out 'release')
$setup = Get-ChildItem (Join-Path $Out 'release') -Filter '*-Setup.exe' | Select-Object -First 1
Copy-Item $setup.FullName (Join-Path $Out 'release/Deepfall-Setup-win-x64.exe')

Write-Host '8. Verify build artifacts'
$need = 'Deepfall.exe', 'deepfall_webp.dll', 'LICENSE.libwebp.txt', 'runtime/package.json', 'runtime/package-lock.json', 'runtime/animator/dsh-cua-animator.exe',
  'runtime/animator/dsh-cua-animator.json', "plugin/dsh-flash-control-$version.tgz", 'skins/bluebell/skin.json', 'skins/bluebell/LICENSE-ARTWORK'
$need += @($states.Values | ForEach-Object { "skins/bluebell/$($_.file)" })
$missing = $need | Where-Object { -not (Test-Path (Join-Path $stage $_)) }
if ($missing) { throw "Missing: $($missing -join ', ')" }
foreach ($gone in 'node', 'host') { if (Test-Path (Join-Path $stage $gone)) { throw "$gone should not be in the package." } }
if (Select-String (Join-Path $stage 'runtime/package-lock.json') -Pattern 'libreoffice-kit-[a-z]') { throw 'The office engine should not be in the lockfile.' }
if (& $tar -tzf $tgz | Select-String '^package/(skins|packaging)/') { throw 'The plugin package should not contain skins or lockfiles.' }
'Bluebell WebP files: {0}, frames: {1}' -f $states.Count, ($states.Values | ForEach-Object { $_.count } | Measure-Object -Sum).Sum
'{0,12:N0}  deepfall_webp.dll' -f (Get-Item $dll).Length
Get-ChildItem (Join-Path $Out 'release') | ForEach-Object { '{0,12:N0}  {1}  {2}' -f $_.Length, (Get-FileHash $_.FullName).Hash.Substring(0, 16), $_.Name }
