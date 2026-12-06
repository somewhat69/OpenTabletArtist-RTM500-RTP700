#!/usr/bin/env bash
# Packages self-contained macOS .app.tar.gz test builds (osx-arm64 & osx-x64) for CI / PR artifacts.
set -euo pipefail

label="${1:?build label required (e.g. pr-1)}"
out_dir="${2:-artifacts/macos}"
ver=$(sed -n 's/.*<Version>\(.*\)<\/Version>.*/\1/p' OpenTabletArtist/OpenTabletArtist.csproj | head -n1 | tr -d '\r')
ver="${ver:-0.0.0}"
rev=$(git -C external/OpenTabletDriver rev-parse --short=8 HEAD)

dotnet build plugins/OpenTabletArtist.Dynamics/OpenTabletArtist.Dynamics.csproj -c Release

smoke_root=$(mktemp -d)
trap 'rm -rf "$smoke_root"' EXIT
mkdir -p "$smoke_root/home" "$smoke_root/config" "$smoke_root/data" "$smoke_root/appdata" "$out_dir"

for rid in osx-arm64 osx-x64; do
  echo "=== Building $rid ==="
  stage="publish/pr-$rid"
  raw="$stage/raw"
  app_bundle="$stage/OpenTabletArtist.app"
  rm -rf "$stage" dist/OpenTabletArtist.app
  mkdir -p "$raw/Daemon"

  dotnet publish OpenTabletArtist/OpenTabletArtist.csproj \
    -c Release -r "$rid" --self-contained true \
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:EnableCompressionInSingleFile=true \
    -p:SkipBundleMacApp=true \
    -p:Version="$ver" \
    -o "$raw"

  dotnet publish external/OpenTabletDriver/OpenTabletDriver.Daemon/OpenTabletDriver.Daemon.csproj \
    -c Release -r "$rid" --self-contained true \
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:EnableCompressionInSingleFile=true -p:PublishTrimmed=false -p:DebugType=embedded \
    -p:PublishReferencesDocumentationFiles=false \
    -p:SuppressNETCoreSdkPreviewMessage=true \
    -p:MacBuildBundle=false \
    -p:VersionSuffix="-$rev" -p:SourceRevisionId="$rev" \
    -o "$raw/Daemon"

  find "$raw" \( -name '*.pdb' -o -name '*.dbg' \) -delete
  find "$raw" -depth \( -name '*.dsym' -o -name '*.dSYM' \) -exec rm -rf {} +
  rm -rf dist/OpenTabletArtist.app
  chmod +x "$raw/OpenTabletArtist" "$raw/Daemon/OpenTabletDriver.Daemon"

  loose_root=$(find "$raw" -maxdepth 1 -type f ! -name 'OpenTabletArtist' ! -name '*.dylib' -exec basename {} \;)
  if [ -n "$loose_root" ]; then
    echo "::error::Unexpected files in $rid raw root: $loose_root"
    exit 1
  fi
  loose_daemon=$(find "$raw/Daemon" -maxdepth 1 -type f ! -name 'OpenTabletDriver.Daemon' ! -name '*.dylib' -exec basename {} \;)
  if [ -n "$loose_daemon" ]; then
    echo "::error::Unexpected files in $rid Daemon/: $loose_daemon"
    exit 1
  fi

  bash scripts/bundle-macos-app.sh "$raw" "$app_bundle" "$ver"

  mkdir -p "$app_bundle/Contents/Resources/BundledPlugins/OpenTabletArtistDynamics"
  zip -q -j \
    "$app_bundle/Contents/Resources/BundledPlugins/OpenTabletArtistDynamics/OpenTabletArtist.Dynamics.dll.zip" \
    'plugins/OpenTabletArtist.Dynamics/bin/Release/net10.0/OpenTabletArtist.Dynamics.dll'

  while IFS= read -r bin; do
    [ "$bin" = "$app_bundle/Contents/MacOS/OpenTabletArtist" ] && continue
    bin_type=$(file -b "$bin")
    if grep -q 'Mach-O' <<<"$bin_type"; then
      codesign --force --sign - "$bin"
    fi
  done < <(find "$app_bundle/Contents/MacOS" -type f)
  codesign --force --sign - "$app_bundle"
  codesign --verify --deep --strict --verbose=2 "$app_bundle"

  app_file=$(file "$app_bundle/Contents/MacOS/OpenTabletArtist")
  daemon_file=$(file "$app_bundle/Contents/MacOS/Daemon/OpenTabletDriver.Daemon")
  echo "$app_file"
  echo "$daemon_file"

  if [ "$rid" = "osx-arm64" ]; then
    grep -q 'arm64' <<<"$app_file"
    grep -q 'arm64' <<<"$daemon_file"
    report="$smoke_root/bundle-verification-$rid.txt"
    verify_status=0
    HOME="$smoke_root/home" XDG_CONFIG_HOME="$smoke_root/config" XDG_DATA_HOME="$smoke_root/data" OTA_APPDATA="$smoke_root/appdata" \
      "$app_bundle/Contents/MacOS/OpenTabletArtist" --verify-bundle "$report" || verify_status=$?
    cat "$report" || true
    [ "$verify_status" -eq 0 ] || exit "$verify_status"
    "$app_bundle/Contents/MacOS/Daemon/OpenTabletDriver.Daemon" --version
  else
    grep -q 'x86_64' <<<"$app_file"
    grep -q 'x86_64' <<<"$daemon_file"
    if arch -x86_64 /usr/bin/true >/dev/null 2>&1; then
      report="$smoke_root/bundle-verification-$rid.txt"
      verify_status=0
      HOME="$smoke_root/home" XDG_CONFIG_HOME="$smoke_root/config" XDG_DATA_HOME="$smoke_root/data" OTA_APPDATA="$smoke_root/appdata" \
        arch -x86_64 "$app_bundle/Contents/MacOS/OpenTabletArtist" --verify-bundle "$report" || verify_status=$?
      cat "$report" || true
      [ "$verify_status" -eq 0 ] || exit "$verify_status"
      arch -x86_64 "$app_bundle/Contents/MacOS/Daemon/OpenTabletDriver.Daemon" --version
    else
      echo "Rosetta 2 not installed on runner; skipped executing x86_64 binary."
    fi
  fi

  COPYFILE_DISABLE=1 tar -C "$stage" -czf "$out_dir/OpenTabletArtist-$label-$rid.tar.gz" OpenTabletArtist.app
done
