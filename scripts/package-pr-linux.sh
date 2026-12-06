#!/usr/bin/env bash
# Packages self-contained Linux x64 test builds (.tar.gz and .deb) for CI / PR artifacts.
set -euo pipefail

label="${1:?build label required (e.g. pr-1)}"
out_dir="${2:-artifacts/linux-x64}"
ver=$(sed -n 's/.*<Version>\(.*\)<\/Version>.*/\1/p' OpenTabletArtist/OpenTabletArtist.csproj | head -n1 | tr -d '\r')
ver="${ver:-0.0.0}"
deb_ver="${ver}~${label//-/.}"
rev=$(git -C external/OpenTabletDriver rev-parse --short=8 HEAD)

command -v jq >/dev/null 2>&1 || { sudo apt-get update && sudo apt-get install -y jq; }

dotnet build plugins/OpenTabletArtist.Dynamics/OpenTabletArtist.Dynamics.csproj -c Release

stage="publish/pr-linux-x64"
root="$stage/OpenTabletArtist"
rm -rf "$stage"
mkdir -p "$root/Daemon" "$root/BundledPlugins/OpenTabletArtistDynamics" "$root/udev" "$out_dir"

dotnet publish OpenTabletArtist/OpenTabletArtist.csproj \
  -c Release -r linux-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true \
  -p:Version="$ver" \
  -o "$root"

dotnet publish external/OpenTabletDriver/OpenTabletDriver.Daemon/OpenTabletDriver.Daemon.csproj \
  -c Release -r linux-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true -p:PublishTrimmed=false -p:DebugType=embedded \
  -p:PublishReferencesDocumentationFiles=false \
  -p:SuppressNETCoreSdkPreviewMessage=true \
  -p:VersionSuffix="-$rev" -p:SourceRevisionId="$rev" \
  -o "$root/Daemon"

cp 'plugins/OpenTabletArtist.Dynamics/bin/Release/net10.0/OpenTabletArtist.Dynamics.dll' \
  "$root/BundledPlugins/OpenTabletArtistDynamics/"

bash external/OpenTabletDriver/generate-rules.sh > "$root/udev/99-opentabletdriver.rules"
cp scripts/linux/install-udev.sh "$root/udev/install-udev.sh"
sed -i 's/\r$//' "$root/udev/99-opentabletdriver.rules" "$root/udev/install-udev.sh"
cp docs/user/LINUX.md "$root/README-LINUX.md"
cp docs/user/GENTOO.md "$root/README-GENTOO.md"
chmod 0644 "$root/udev/99-opentabletdriver.rules"
chmod +x "$root/udev/install-udev.sh" "$root/OpenTabletArtist" "$root/Daemon/OpenTabletDriver.Daemon"
find "$root" \( -name '*.pdb' -o -name '*.dbg' \) -delete

loose_root=$(find "$root" -maxdepth 1 -type f ! -name 'OpenTabletArtist' ! -name 'README-LINUX.md' ! -name 'README-GENTOO.md' -printf '%f\n')
if [ -n "$loose_root" ]; then
  echo "::error::Unexpected files in linux-x64 bundle root: $loose_root"
  exit 1
fi

loose_daemon=$(find "$root/Daemon" -maxdepth 1 -type f ! -name 'OpenTabletDriver.Daemon' -printf '%f\n')
if [ -n "$loose_daemon" ]; then
  echo "::error::Unexpected files in linux-x64 Daemon/: $loose_daemon"
  exit 1
fi

grep -q '256c.*006d' "$root/udev/99-opentabletdriver.rules"
grep -q '256c.*0064' "$root/udev/99-opentabletdriver.rules"

smoke_root=$(mktemp -d)
trap 'rm -rf "$smoke_root"' EXIT
mkdir -p "$smoke_root/home" "$smoke_root/config" "$smoke_root/data" "$smoke_root/appdata"
verify_status=0
HOME="$smoke_root/home" \
XDG_CONFIG_HOME="$smoke_root/config" \
XDG_DATA_HOME="$smoke_root/data" \
OTA_APPDATA="$smoke_root/appdata" \
  "$root/OpenTabletArtist" --verify-bundle "$smoke_root/bundle-verification.txt" || verify_status=$?
cat "$smoke_root/bundle-verification.txt" || true
[ "$verify_status" -eq 0 ] || exit "$verify_status"
"$root/Daemon/OpenTabletDriver.Daemon" --version

tar -C "$stage" -czf "$out_dir/OpenTabletArtist-$label-linux-x64.tar.gz" OpenTabletArtist

# Also assemble a .deb when dpkg-deb is available (standard on Ubuntu runners).
if command -v dpkg-deb >/dev/null 2>&1; then
  deb_root="publish/pr-deb-linux-x64"
  rm -rf "$deb_root"
  mkdir -p \
    "$deb_root/DEBIAN" \
    "$deb_root/opt/opentabletartist" \
    "$deb_root/usr/bin" \
    "$deb_root/usr/share/applications" \
    "$deb_root/usr/share/icons/hicolor/256x256/apps" \
    "$deb_root/usr/share/icons/hicolor/scalable/apps" \
    "$deb_root/usr/lib/udev/rules.d" \
    "$deb_root/usr/lib/modules-load.d" \
    "$deb_root/usr/lib/modprobe.d"

  cp -a "$root/." "$deb_root/opt/opentabletartist/"
  cp OpenTabletArtist/Assets/appicon.png "$deb_root/usr/share/icons/hicolor/256x256/apps/opentabletartist.png"
  cp OpenTabletArtist/Assets/appicon.svg "$deb_root/usr/share/icons/hicolor/scalable/apps/opentabletartist.svg"
  sed -E 's/(TAG\+="uaccess", TAG\+="udev-acl")/\1, GROUP="input", MODE="0660"/g' \
    "$root/udev/99-opentabletdriver.rules" > "$deb_root/usr/lib/udev/rules.d/99-opentabletdriver.rules"
  echo "uinput" > "$deb_root/usr/lib/modules-load.d/opentabletdriver-uinput.conf"
  cat > "$deb_root/usr/lib/modprobe.d/99-opentabletdriver-blacklist.conf" <<'EOF'
# Let OpenTabletDriver claim Huion / UC-Logic tablets directly via hidraw.
blacklist hid_uclogic
EOF

  cat > "$deb_root/usr/bin/opentabletartist" <<'EOF'
#!/bin/sh
exec /opt/opentabletartist/OpenTabletArtist "$@"
EOF
  chmod 0755 "$deb_root/usr/bin/opentabletartist"

  cat > "$deb_root/usr/share/applications/opentabletartist.desktop" <<'EOF'
[Desktop Entry]
Type=Application
Name=OpenTabletArtist
Comment=Tablet configuration and Huion artist driver companion
Exec=/usr/bin/opentabletartist
Icon=opentabletartist
Terminal=false
Categories=Graphics;Settings;HardwareSettings;
StartupWMClass=OpenTabletArtist
EOF
  chmod 0644 \
    "$deb_root/usr/share/applications/opentabletartist.desktop" \
    "$deb_root/usr/share/icons/hicolor/256x256/apps/opentabletartist.png" \
    "$deb_root/usr/share/icons/hicolor/scalable/apps/opentabletartist.svg" \
    "$deb_root/usr/lib/udev/rules.d/99-opentabletdriver.rules" \
    "$deb_root/usr/lib/modules-load.d/opentabletdriver-uinput.conf" \
    "$deb_root/usr/lib/modprobe.d/99-opentabletdriver-blacklist.conf"

  installed_kb=$(du -sk "$deb_root/opt" "$deb_root/usr" | awk '{s+=$1} END {print s}')
  cat > "$deb_root/DEBIAN/control" <<EOF
Package: opentabletartist
Version: $deb_ver
Section: graphics
Priority: optional
Architecture: amd64
Installed-Size: $installed_kb
Maintainer: somewhat69 <https://github.com/somewhat69/OpenTabletArtist-RTM500-RTP700>
Homepage: https://github.com/somewhat69/OpenTabletArtist-RTM500-RTP700
Depends: libfontconfig1, libx11-6, libice6, libsm6, libxcursor1, libxrandr2, zlib1g
Recommends: libicu74 | libicu72 | libicu70 | libicu67
Description: OpenTabletArtist companion app for pen tablets (preview build)
 Self-contained OpenTabletArtist GUI with bundled OpenTabletDriver daemon.
EOF

  dpkg-deb --root-owner-group --build "$deb_root" "$out_dir/OpenTabletArtist-$label-linux-x64.deb"
fi
