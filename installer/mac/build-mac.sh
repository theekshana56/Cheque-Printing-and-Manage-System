#!/bin/bash
# Builds the Mac version as a signed, notarised .dmg. Run it ON A MAC, from the ChequeSystem folder:
#
#   ./installer/mac/build-mac.sh 0.8.0            Apple-chip Macs (M1, M2 ...)
#   ./installer/mac/build-mac.sh 0.8.0 x64        Intel Macs
#   ./installer/mac/build-mac.sh 0.8.0 both       both kinds
#
# For a signed and notarised .dmg, set these two first (see installer/mac/README-mac-release.txt):
#   export DEVELOPER_ID="Developer ID Application: Your Name (TEAMID)"
#   export NOTARY_PROFILE="cheque-notary"
# Without them the .dmg is still made, but only for testing on your own Mac.
set -euo pipefail

VERSION="${1:-}"
WHICH="${2:-arm64}"
if [[ ! "$VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then echo "Give the version, like: ./installer/mac/build-mac.sh 0.8.0"; exit 1; fi
case "$WHICH" in arm64) ARCHS=(arm64);; x64) ARCHS=(x64);; both) ARCHS=(arm64 x64);; *) echo "The second word must be arm64, x64 or both"; exit 1;; esac
if [[ "$(uname)" != "Darwin" ]]; then echo "Run this on a Mac."; exit 1; fi

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$ROOT"
HERE="$ROOT/installer/mac"
OUT="$ROOT/installer-output"
WORK="$ROOT/publish-mac"
APPNAME="Cheque System"
EXE="ChequeSystem"
BUNDLE_ID="lk.crange.chequesystem"
ENT="$HERE/ChequeSystem.entitlements"
ID="${DEVELOPER_ID:-}"
PROFILE="${NOTARY_PROFILE:-}"

if [[ ! -f "$ROOT/src/Cheque.App/update-public.txt" ]]; then echo "src/Cheque.App/update-public.txt is missing: the app could not check updates."; exit 1; fi
if [[ -z "$ID" ]]; then echo "!! DEVELOPER_ID is not set: the app will only be signed for this Mac (testing). Other Macs will refuse it."; fi

# Record the version in the project
perl -pi -e "s|<Version>[^<]*</Version>|<Version>$VERSION</Version>|" "$ROOT/src/Cheque.Mac/Cheque.Mac.csproj"

rm -rf "$WORK"; mkdir -p "$WORK" "$OUT"

# The icon (.icns) from the logo
ICONSET="$WORK/ChequeSystem.iconset"; mkdir -p "$ICONSET"
for s in 16 32 128 256 512; do
  sips -z $s $s "$ROOT/src/Cheque.Mac/Assets/logo.png" --out "$ICONSET/icon_${s}x${s}.png" >/dev/null
  d=$((s*2)); sips -z $d $d "$ROOT/src/Cheque.Mac/Assets/logo.png" --out "$ICONSET/icon_${s}x${s}@2x.png" >/dev/null
done
iconutil -c icns "$ICONSET" -o "$WORK/ChequeSystem.icns"

sign() {  # sign <path>
  if [[ -n "$ID" ]]; then
    codesign --force --timestamp --options runtime --entitlements "$ENT" --sign "$ID" "$1"
  else
    codesign --force --options runtime --entitlements "$ENT" --sign - "$1"
  fi
}

for ARCH in "${ARCHS[@]}"; do
  RID="osx-$ARCH"
  echo ""
  echo "=== $RID ==="
  PUB="$WORK/$ARCH"
  APP="$WORK/$ARCH-app/$APPNAME.app"

  echo "1/5 Publishing the app and the server part..."
  dotnet publish "$ROOT/src/Cheque.Mac/Cheque.Mac.csproj" -c Release -r "$RID" --self-contained true -p:Version="$VERSION" -o "$PUB"
  dotnet publish "$ROOT/src/Cheque.Server/Cheque.Server.csproj" -c Release -r "$RID" --self-contained true -o "$PUB/server"

  echo "2/5 Making $APPNAME.app ..."
  mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
  cp -R "$PUB/" "$APP/Contents/MacOS/"
  cp "$WORK/ChequeSystem.icns" "$APP/Contents/Resources/"
  sed -e "s/__VERSION__/$VERSION/g" -e "s/__EXE__/$EXE/g" -e "s/__ID__/$BUNDLE_ID/g" "$HERE/Info.plist" > "$APP/Contents/Info.plist"
  chmod +x "$APP/Contents/MacOS/$EXE" "$APP/Contents/MacOS/server/ChequeServer"

  echo "3/5 Signing..."
  # Every piece of code inside first (libraries, the server), then the app itself
  while IFS= read -r -d '' f; do
    if file -b "$f" | grep -q "Mach-O"; then sign "$f" >/dev/null; fi
  done < <(find "$APP/Contents/MacOS" -type f -print0)
  sign "$APP"
  codesign --verify --strict --verbose=1 "$APP"

  echo "4/5 Making the .dmg ..."
  STAGE="$WORK/$ARCH-dmg"; rm -rf "$STAGE"; mkdir -p "$STAGE"
  cp -R "$APP" "$STAGE/"
  ln -s /Applications "$STAGE/Applications"
  DMG="$OUT/ChequeSystem-Mac-$VERSION-$ARCH.dmg"
  rm -f "$DMG"
  hdiutil create -volname "$APPNAME" -srcfolder "$STAGE" -ov -format UDZO "$DMG" >/dev/null

  if [[ -n "$ID" ]]; then
    codesign --force --timestamp --sign "$ID" "$DMG"
    if [[ -n "$PROFILE" ]]; then
      echo "5/5 Notarising with Apple (this takes a few minutes)..."
      xcrun notarytool submit "$DMG" --keychain-profile "$PROFILE" --wait
      xcrun stapler staple "$DMG"
      spctl --assess --type open --context context:primary-signature --verbose "$DMG" || true
    else
      echo "5/5 NOTARY_PROFILE is not set: not notarised. Other Macs will warn about it."
    fi
  else
    echo "5/5 Not signed with a Developer ID: for testing on this Mac only."
  fi
  echo "Made: $DMG"
done

echo ""
echo "Done. The .dmg files are in installer-output. Next, on the Windows PC (with the key on the USB stick):"
echo "  .\\installer\\release-mac.ps1 -Version $VERSION -Notes \"What is new\""
