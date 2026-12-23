#!/bin/sh
# Builds the small download: Deepfall.app (dual-architecture panel with the
# onboarding, install.sh, the plugin package and its SHA256SUMS) plus an
# Applications link, in Deepfall-<version>.dmg. The onboarding installs the
# rest on first open with the same install.sh the terminal route uses. Only
# this app carries the Sparkle updater (npm drops the framework's symbolic links)
# and DSH's window border and pointer animator, which DSH's npm package ships as
# source only.
#   sh packaging/build-dmg.sh [--out <dir>] [--notarize-profile <profile>]
#                             [--feed-url <https url>] [--public-ed-key <key>]
# --feed-url and --public-ed-key replace SUFeedURL and SUPublicEDKey in the
# dmg's app only; native/Info.plist keeps the public defaults.
# DEEPFALL_SIGN_IDENTITY picks the certificate; without it the first
# "Developer ID Application" identity in the keychain is used, else an ad-hoc
# signature that other Macs block. The notary profile is a keychain item made
# once with `xcrun notarytool store-credentials`; no credential is read here.
set -eu
cd "$(dirname "$0")/.."
out=dist; profile=""; feed=""; edkey=""
while [ $# -gt 0 ]; do
  case "$1" in
  --out) out="${2:?}"; shift 2 ;;
  --notarize-profile) profile="${2:?}"; shift 2 ;;
  --feed-url) feed="${2:?}"; shift 2 ;;
  --public-ed-key) edkey="${2:?}"; shift 2 ;;
  *) echo "Usage: build-dmg.sh [--out <dir>] [--notarize-profile <profile>] [--feed-url <https url>] [--public-ed-key <key>]" >&2; exit 2 ;;
  esac
done
fail() { echo "Build aborted: $*" >&2; exit 1; }
case "$feed" in ""|https://*) ;; *) fail "--feed-url must be an https URL." ;; esac
version=$(node -p 'require("./package.json").version')
id="${DEEPFALL_SIGN_IDENTITY:-$(security find-identity -v -p codesigning | awk '/"Developer ID Application: / { print $2; exit }')}"
if [ -n "$id" ]; then export DEEPFALL_SIGN_IDENTITY="$id"
else unset DEEPFALL_SIGN_IDENTITY; echo "No Developer ID Application certificate found; using an ad-hoc signature instead. Other Macs will block the app." >&2
fi
[ -z "$profile" ] || [ -n "$id" ] || fail "Notarization requires a Developer ID signature."

# The plugin package carries the panel as lib/panel-bundle, with no .app suffix
# so Spotlight and Launchpad list only the installed Deepfall.app; it is signed
# with the same identity as the app in the dmg, so the microphone grant belongs to one app.
npm run build --silent
stage=$(mktemp -d); work=$(mktemp -d); trap 'rm -rf "$stage" "$work"' EXIT
app="$stage/Deepfall.app"; res="$app/Contents/Resources"
codesign --verify --deep --strict lib/panel-bundle || fail "Panel signature verification failed."
ditto lib/panel-bundle "$app"
[ -f "$res/AppIcon.icns" ] || fail "App icon is missing."
npm pack --silent --pack-destination "$res" >/dev/null
cp packaging/install.sh "$res/"
(cd "$res" && shasum -a 256 dsh-flash-control-*.tgz >SHA256SUMS)

# Sparkle, pinned and checked, cached outside the repository. After npm pack, the
# same sources are compiled again with the updater, linked to the framework the
# app carries; this binary never goes back into lib/panel-bundle.
sparkle_version=2.11.0
sparkle_sha=34940e60a4f8a0b1c3bcbb8a6ecc15a0708b55d0b667e9a3bfc732df354bb89e
sparkle="$HOME/Library/Caches/deepfall-build/Sparkle-$sparkle_version"
if [ ! -d "$sparkle/Sparkle.framework" ]; then
  curl -fsSL -o "$work/sparkle.tar.xz" "https://github.com/sparkle-project/Sparkle/releases/download/$sparkle_version/Sparkle-$sparkle_version.tar.xz" || fail "Failed to download Sparkle."
  echo "$sparkle_sha  $work/sparkle.tar.xz" | shasum -a 256 -c - >/dev/null || fail "Sparkle download checksum mismatch."
  mkdir -p "$sparkle.tmp" && tar -xJf "$work/sparkle.tar.xz" -C "$sparkle.tmp" && mv "$sparkle.tmp" "$sparkle" || fail "Failed to unpack Sparkle."
fi
sh packaging/compile-panel.sh "$work/Deepfall" -D DEEPFALL_SPARKLE -F "$sparkle" -framework Sparkle -Xlinker -rpath -Xlinker @executable_path/../Frameworks
mv "$work/Deepfall" "$app/Contents/MacOS/Deepfall"
fw="$app/Contents/Frameworks/Sparkle.framework"
mkdir -p "$app/Contents/Frameworks" && ditto "$sparkle/Sparkle.framework" "$fw"
# Sparkle's XPC services are for sandboxed apps only.
rm -rf "$fw/XPCServices" "$fw/Versions/B/XPCServices"
# Sparkle's MIT notice travels with the app that carries it.
cp third-party/LICENSE.Sparkle "$res/LICENSE.Sparkle"
# DSH's border and pointer animator, built by its own script for both architectures
# from the sources of the host version the package names. bin/deepfall copies it
# into that host package, the one place dsh-cua-animations looks for it.
anim=node_modules/@deepseek-ai/dsh-cua-animations
[ "$(node -p 'require(process.argv[1]).version' "./$anim/package.json")" = "$(node -p 'require("./package.json").engines.dsh')" ] ||
  fail "The animation sources do not match the bundled DSH host version; run npm install first."
for a in arm64 x64; do node "$anim/native/build.mjs" --arch $a --output-directory "$work/animator-$a" >/dev/null || fail "Failed to compile the animator ($a)."; done
mkdir -p "$app/Contents/Helpers"
lipo -create "$work/animator-arm64/dsh-cua-animator" "$work/animator-x64/dsh-cua-animator" -output "$app/Contents/Helpers/dsh-cua-animator"
cp "$work/animator-arm64/WindowBorder.metal" "$res/WindowBorder.metal"
cp third-party/LICENSE.DSH "$res/LICENSE.DSH"
[ -z "$feed" ] || /usr/libexec/PlistBuddy -c "Set :SUFeedURL $feed" "$app/Contents/Info.plist"
[ -z "$edkey" ] || /usr/libexec/PlistBuddy -c "Set :SUPublicEDKey $edkey" "$app/Contents/Info.plist"
# Inside out, never --deep; Sparkle's helpers and the animator get no entitlements of the app.
for part in "$fw/Versions/B/Autoupdate" "$fw/Versions/B/Updater.app" "$fw" "$app/Contents/Helpers/dsh-cua-animator"; do
  if [ -n "$id" ]; then codesign --force --options runtime --timestamp --sign "$id" "$part"
  else codesign --force --sign - "$part"; fi
done
if [ -n "$id" ]; then
  codesign --force --options runtime --timestamp --entitlements native/Deepfall.entitlements --sign "$id" "$app"
else
  codesign --force --sign - "$app"
fi
codesign --verify --deep --strict "$app" || fail "App signature verification failed."
ln -s /Applications "$stage/Applications"

mkdir -p "$out"; dmg="$out/Deepfall-$version.dmg"; rm -f "$dmg"
hdiutil create -quiet -volname Deepfall -srcfolder "$stage" -fs HFS+ -format ULMO -ov "$dmg"
[ -z "$id" ] || codesign --force --timestamp --sign "$id" "$dmg"
hdiutil verify -quiet "$dmg" || fail "DMG verification failed."

if [ -n "$profile" ]; then
  echo "Submitting to Apple for notarization (usually 1-3 minutes)…"
  result=$(xcrun notarytool submit "$dmg" --keychain-profile "$profile" --wait --output-format json) || fail "Notarization submission failed: $result"
  echo "$result" | grep -q '"status":"Accepted"' ||
    fail "Notarization was not accepted: ${result} (run xcrun notarytool log <id> --keychain-profile $profile to see why)"
  xcrun stapler staple "$dmg"
  spctl -a -vv -t open --context context:primary-signature "$dmg"
elif [ -n "$id" ]; then
  team=$(codesign -dv "$app" 2>&1 | sed -n 's/^TeamIdentifier=//p')
  echo "Not notarized: other Macs will block the app on first open. You only need to store notarization credentials on this Mac once:"
  echo "  xcrun notarytool store-credentials deepfall --apple-id <Apple ID> --team-id $team"
  echo "Then run: sh packaging/build-dmg.sh --notarize-profile deepfall"
fi
echo "Created ${dmg} ($(stat -f %z "$dmg") bytes)"
shasum -a 256 "$dmg"
