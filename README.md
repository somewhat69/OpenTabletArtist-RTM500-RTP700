<p align="center">
  <img src="docs/assets/banner.jpg" alt="OpenTabletArtist RTM-500 & RTP-700 Banner" width="760" />
</p>

<p align="center">
  <a href="https://github.com/somewhat69/OpenTabletArtist-RTM500-RTP700/releases/latest">
    <img src="https://img.shields.io/github/v/release/somewhat69/OpenTabletArtist-RTM500-RTP700?label=Release&color=ff69b4" alt="Latest Release" />
  </a>
  <a href="https://github.com/somewhat69/OpenTabletArtist-RTM500-RTP700/releases">
    <img src="https://img.shields.io/github/downloads/somewhat69/OpenTabletArtist-RTM500-RTP700/total?label=Downloads" alt="Total Downloads" />
  </a>
  <a href="https://github.com/somewhat69/OpenTabletArtist-RTM500-RTP700/actions/workflows/build.yml">
    <img src="https://img.shields.io/github/actions/workflow/status/somewhat69/OpenTabletArtist-RTM500-RTP700/build.yml?branch=master&label=CI" alt="Build Status" />
  </a>
  <a href="https://github.com/somewhat69/OpenTabletArtist-RTM500-RTP700/discussions">
    <img src="https://img.shields.io/github/discussions/somewhat69/OpenTabletArtist-RTM500-RTP700?label=Discussions" alt="GitHub Discussions" />
  </a>
  <a href="LICENSE">
    <img src="https://img.shields.io/github/license/somewhat69/OpenTabletArtist-RTM500-RTP700" alt="GPL-3.0 License" />
  </a>
</p>

# OpenTabletArtist (Huion RTM-500 & RTP-700 + All OTD Tablets)

A modern, artist-focused desktop UI for [OpenTabletDriver](https://opentabletdriver.net/) (built on .NET 10 + Avalonia) for **Windows (`x64` & `ARM64`)**, **Linux (`.deb`, `.rpm`, Arch, Gentoo, Alpine, Void & NixOS)**, and **macOS (Apple Silicon & Intel)**.

It ships with a patched [OpenTabletDriver-RTM500-RTP700](https://github.com/somewhat69/OpenTabletDriver-RTM500-RTP700) daemon adding full **Huion Inspiroy RTM-500 & RTP-700** 8-step touch strip support (with motion-based scrolling & phone-style glide), Linux Wayland stylus button routing (`BTN_STYLUS`/`BTN_STYLUS2`), and cursor-safe virtual mouse-button fallback, while keeping support for **all 28+ tablet brands built into OpenTabletDriver** (Wacom, Huion, XP-Pen, VEIKK, Gaomon, UGEE, XenceLabs, and more).

### Why OpenTabletArtist?

- **Working Huion RTM-500 & RTP-700 Touch Strip:** Real-time 1–8 strip contact visualizer, per-step thresholds, speed chips (`0.5×`–`3×`), **Motion-based touch** (**Swipe Speed** + **Phone Glide** inertial momentum), and mouse-click fallback on Linux & Windows — no vendor bloatware required.
- **Per-App Presets That Stick Across Reboots:** One-click Express Key (`B1–B6`), Pen Button (including hover Right-Click for **Krita → Erase + Pop-up Palette**), and Touch Strip preset packs for **Krita**, **Photoshop**, **Clip Studio**, **Blender**, **GIMP**, **Aseprite**, **Figma**, **Premiere / Resolve**, and **Browser / Docs**, persisted per tablet.
- **Pen Dynamics & Live Scribble Tester:** Interactive Bézier pressure curve & smoothing filter (`OpenTabletArtist.Dynamics`) paired with a live canvas for testing pressure, tilt, azimuth, hover, and report rate.
- **Cross-Platform Batteries Included:** Self-contained Linux (`.deb`, `.rpm`, `glibc` & `musl` `.tar.gz`, OpenRC-ready `udev` rules) and macOS (`osx-arm64` & `osx-x64` `.app`) bundles require **zero `.NET` install**; Windows bundles offline `Windows Ink` + SHA-256 verified `VMulti` on `x64`, and driverless `Windows Pen Pointer` on `ARM64`.

## Downloads

Download the latest release from [GitHub Releases](https://github.com/somewhat69/OpenTabletArtist-RTM500-RTP700/releases):

- **Windows x64 (`win-x64` `.zip`):** single-file app + bundled OpenTabletDriver Daemon & WPF UX, offline `VoiDPlugins.WindowsInk`, SHA-256 verified `VMulti` installer, and `OpenTabletArtist.Dynamics`. Requires the `.NET 10` runtime.
- **Windows ARM64 (`win-arm64` `.zip`):** single-file app + native ARM64 OpenTabletDriver Daemon & WPF UX, bundled driverless `Windows Pen Pointer` (`v0.5.6.1`, `CreateSyntheticPointerDevice2` + cursor-safe hover right-click — no VMulti needed), and `OpenTabletArtist.Dynamics`. Requires the `.NET 10` ARM64 runtime.
- **Debian / Ubuntu / Mint / Pop!_OS (`.deb`):** `linux-x64.deb` (`amd64`) & `linux-arm64.deb` (`arm64`) installing `/usr/bin/opentabletartist`, `/opt/opentabletartist/`, desktop entry/icon, udev rules, `uinput` autoload, and `hid_uclogic` blacklist. **No `.NET 10` runtime required.**
- **Fedora / RHEL / Nobara / openSUSE (`.rpm`):** `linux-x64.rpm` (`x86_64`) & `linux-arm64.rpm` (`aarch64`) with bundled app, daemon, plugin, desktop entry/icon, and udev rules. **No `.NET 10` runtime required.**
- **Linux Portable / Arch / Gentoo / Alpine / Void / NixOS (`.tar.gz`):** self-contained single-file tarballs for glibc (`linux-x64`, `linux-arm64`) and musl (`linux-musl-x64`, `linux-musl-arm64`) with patched `OpenTabletDriver.Daemon`, `OpenTabletArtist.Dynamics`, generated `99-opentabletdriver.rules`, `udev/install-udev.sh`, `README-LINUX.md`, and `README-GENTOO.md`. **No `.NET 10` runtime required.**
- **macOS (`osx-arm64` Apple Silicon & `osx-x64` Intel `.tar.gz`):** self-contained `OpenTabletArtist.app` bundle with bundled `OpenTabletDriver.Daemon` and `OpenTabletArtist.Dynamics` (ad-hoc signed; **no `.NET 10` runtime required** — see [macOS Setup Guide](docs/user/MACOS.md) for Gatekeeper first-launch & Input Monitoring/Accessibility grants).

## Platform Support Comparison (Windows vs. Linux vs. macOS)

> **No VMulti on Windows ARM64, Linux, or macOS:** `VMulti` is an x64 Windows virtual HID driver used only on `win-x64` (`Windows Ink`). On `win-arm64` OTA uses driverless `Windows Pen Pointer` (`CreateSyntheticPointerDevice2`), on Linux OTD uses `LinuxArtistMode` (`uinput`), and on macOS OTD uses `MacOSVirtualMouse` (CoreGraphics Quartz tablet events).

> **Windows drawing apps that default to WinTab:** OpenTabletDriver / OpenTabletArtist outputs pressure and tilt via **Windows Ink** (`Windows 8+ Pointer Input`), not WinTab. In **Krita**, open **Settings → Configure Krita → Tablet Settings**, select **Windows 8+ Pointer Input (Windows Ink)** under **Tablet Input API**, and restart Krita (in **Clip Studio Paint**, switch **Preferences → Tablet** to **Tablet PC**).

| Capability | Windows (`win-x64`) | Windows (`win-arm64`) | Linux (`x64` / `arm64`, `glibc` & `musl`) | macOS (`osx-arm64` & `osx-x64`) |
|---|---|---|---|---|
| **Release packages** | `win-x64.zip` (framework-dependent; requires `.NET 10` runtime) | `win-arm64.zip` (framework-dependent; requires `.NET 10` ARM64 runtime) | `.deb`, `.rpm`, `.tar.gz` (`glibc` & `musl`; self-contained) | `.app` inside `.tar.gz` (self-contained) |
| **VMulti driver required?** | **Yes** (for Windows Ink pressure) | **No** (uses driverless `Windows Pen Pointer`) | **No** (not applicable) | **No** (not applicable) |
| **Pen output, pressure & tilt** | **Works** (`WinInkAbsoluteMode` / `WinInkRelativeMode` via VMulti + cursor-safe hover right-click + native `AbsoluteMode` / `RelativeMode`) | **Supported** (`WindowsPenPointerOutputMode` via `CreateSyntheticPointerDevice2` + cursor-safe hover right-click + native `RelativeMode`; *live ARM64 tester feedback welcome*) | **Works** (`LinuxArtistMode` via `uinput` with Wayland/X11 stylus right/middle click + `RelativeMode` + `EvdevVirtualMouse` fallback) | **Works** (`AbsoluteMode` / `RelativeMode` via OTD `MacOSVirtualMouse` CoreGraphics tablet events) |
| **Tablet detection, mapping & calibration** | **Works** | **Supported** *(cross-compiled & bundle-verified in CI)* | **Works** | **Works** *(V1 verified on Wacom Movink 13; RTM-500 / RTP-700 USB untested on live Mac here)* |
| **Pen Dynamics (`OpenTabletArtist.Dynamics`)** | **Works** (`BundledPlugins/`) | **Supported** (`BundledPlugins/`) | **Works** (`BundledPlugins/`) | **Works** (`Contents/Resources/...zip`) |
| **Touch strip (1–8), express keys & presets** | **Works** | **Supported** | **Works** | **Works** *(tablet bindings/presets; virtual pointer/click requires Accessibility grant)* |
| **Scribble tester (`Absolute` & `Relative`)** | **Works** | **Supported** | **Works** | **Works** |
| **Tray / menu-bar icon (`AppTray`)** | **Works** | **Supported** | **Works** *(GNOME needs AppIndicator extension)* | **Works** *(menu-bar item)* |
| **Auto-run at login (`Settings → System`)** | **Works** (`HKCU\...\Run`, `--background`) | **Supported** (`HKCU\...\Run`, `--background`) | **Works** (`~/.config/autostart/OpenTabletArtist.desktop`, `--background`) | **Works** (LaunchAgent `~/Library/LaunchAgents/com.thesevenpens.opentabletartist.autostart.plist`, `--background`) |
| **App menu / Start Menu entry** | **Works** (Start Menu `.lnk`) | **Supported** (Start Menu `.lnk`) | **Works** (`~/.local/share/applications/` & system `.desktop`) | Drag `.app` to `/Applications` (no shortcut option needed) |
| **Single-instance focus guard** | **Works** (named `Mutex` + `EventWaitHandle`) | **Supported** (named `Mutex` + `EventWaitHandle`) | **Works** (lock file + Unix socket) | **Works** (lock file + Unix socket in per-user temp dir; covers `open -n` and direct launches) |
| **Global hotkeys (`Settings → Hotkeys`)** | **Works** (Win32 `RegisterHotKey`) | **Supported** (Win32 `RegisterHotKey`) | **X11:** `XGrabKey` on root window *(unverified on live X11)*. **Wayland:** fires only while XWayland app has focus | **Works** (Carbon `RegisterEventHotKey`; no Accessibility grant needed) |
| **System clipboard (`Copy` buttons)** | **Works** (Win32 `CF_DIB` / `CF_UNICODETEXT`) | **Supported** (Win32 `CF_DIB` / `CF_UNICODETEXT`) | **Works** (`wl-copy` / `xclip` / `xsel`) | **Works** (`pbcopy` for text, `NSPasteboard` PNG for images) |
| **Per-app preset auto-switch (`Presets`)** | **Works** (`GetForegroundWindow`) | **Supported** (`GetForegroundWindow`) | **X11:** `_NET_ACTIVE_WINDOW` *(unverified on live X11)*. **Wayland:** sees XWayland apps only | **Works** (`NSWorkspace.frontmostApplication`; no extra permission) |
| **Health checks & OS permissions** | VMulti, Windows Ink, driver conflicts, elevation | Windows Pen Pointer, driver conflicts, elevation (VMulti skipped) | `udev` rules, `/dev/hidraw*`, `uinput`, tray host, driver conflicts | **Input Monitoring** prompt; user grants **Input Monitoring** & **Accessibility** |
| **Signing / first-launch UX** | Unsigned `.zip` | Unsigned `.zip` | Unsigned `.deb` / `.rpm` / `.tar.gz` | Ad-hoc signed (`codesign`); first launch needs `xattr -cr` or Right-click → **Open** |

## Features

### Tablet Configuration (`Tablet`)
- **About & Active Area Diagram:** View detected tablet specifications, active area bounds, and raw profile JSON.
- **Mapping & Display Switching:** Interactive monitor selector, aspect-locked display mapping, clipping/limiting controls, and quick monitor switching from the system tray.
- **Left-handed mode (`Mapping`):** one switch turns the active area 180° (an off-centre area moves to the opposite corner) and, each optional, reverses the express-key order (`B1..Bn`) and swaps the touch strip's **Slide Up** / **Slide Down**. Switching it off undoes exactly what switching it on did.
- **Calibration:** Visual corner-based active area calibration workflow.
- **Express Keys (`Buttons`):**
  - Live express-key highlight on press so you can identify physical buttons immediately.
  - Enable/disable toggle (stashes existing mappings without deleting them) and **Clear All**.
  - Per-app quick preset packs (**Krita**, **Photoshop**, **Clip Studio**, **Blender**, **GIMP**, **Aseprite**, **Figma**, **General**) supporting **4–6 express keys (`B1–B6`)**, with tooltips automatically scoped to the connected tablet's actual button count (`B1–B4` on 4-key tablets, `B1–B6` on 6-key tablets).
- **Touch Strip / Wheel (`Touch Strip`):**
  - Visual **1–8** step live touch-strip gauge (`Huion RTM-500`, `Huion RTP-700`, and relative wheel tablets) showing active contact position in real time.
  - Individual clockwise/counter-clockwise, step threshold (`1°–180°`), wheel button bindings, **1× / 2× / 3× / 0.5×** speed chips, plus a **Motion-based touch** checkbox with **Swipe Speed** (`0.5×–4×`) and **Phone Glide** (`Off` / `0–3×`) inertial momentum.
  - Per-app wheel pairs and single actions (`Zoom`, `Brush Size`, `Rotate Canvas`, `Opacity`, `Layers`, `Frames`, `History`, `Scroll`, etc.), plus mouse-click fallback (`Left`, `Right`, `Middle`, `Backward`, `Forward`) under `LinuxArtistMode` and `WinInkAbsoluteMode`.
  - **Mode cycling** (like a Wacom Touch Ring): a global shortcut steps the strip through the modes you tick (by default the app's first three, e.g. `Brush Size → Canvas Zoom → Rotate Canvas`) and shows the new mode in a toast. **Put on a button** binds an express key or pen button to that shortcut in one click.

### Pen Controls (`Pen`)
- **Basics:**
  - **Tip** (`Default action` / `Disabled`).
  - **Movement:** switch between **Normal (Absolute)** (`WinInkAbsoluteMode` on Windows x64, `WindowsPenPointerOutputMode` on Windows ARM64, `LinuxArtistMode` pressure + tilt virtual tablet on Linux) and **Mouse-like (Relative)** with sensitivity presets and linked/unlinked X/Y sensitivity sliders, plus **Position smoothing** and Windows **Pressing** options.
- **Pressure:** Interactive Bézier pressure curve editor and pressure smoothing powered by the bundled `OpenTabletArtist.Dynamics` filter plugin.
- **Tilt:** Enable/disable tilt output and view live tilt visualization.
- **Buttons:** Configure pen barrel buttons with **Shortcut or mouse click** bindings (including hover **Right Click**, used by **Krita → Erase + Pop-up Palette** across Windows `x64`/`ARM64`, macOS, and Linux X11 & Wayland) and **1-click per-app quick presets**, auto-scoped to the pen's actual button count (`B1–B2` or `B1–B3`).

### Presets, Hotkeys & Updates (`Presets` / `Settings → Hotkeys` / `About`)
- **Per-app preset auto-switch (off by default):** link a preset to one or more applications (**Auto-switch apps…** on a preset's menu, e.g. `krita, Photoshop`) and tick **Switch presets with the focused app**. The preset loads when that application comes to the front. A small pill names the preset as it loads. An automatic load never asks a question: if you have unsaved changes it is skipped and the pill says so.
- **Global hotkeys on Windows, macOS and Linux (X11):** per-preset shortcuts, **Move to next display**, and **Cycle touch strip mode**.
- **On-screen HUD (off by default):** a small pill names tablet actions as they happen (express keys or touch strip switched on/off, pressure/tilt toggled, left-handed mode). **Include express key presses** is a separate switch because it keeps the driver's report stream on while enabled.
- **Update check:** **Check for updates** on the About page asks GitHub for the latest release when pressed. **Check for updates when OpenTabletArtist starts** is opt-in and runs at most once a day; nothing is downloaded or installed automatically.

### Scribble Live Tester (`Scribble`)
- Real-time canvas fed by the daemon's report stream in **both Normal (Absolute) and Mouse-like (Relative) modes** (in Relative mode, pairs your live OS pointer position on the canvas with processed driver pressure and tilt).
- Brush modes: **Pressure to size**, **Azimuth to rotation**, **Altitude to size**, **Twist to rotation**, and **Pointer only** crosshair.
- **Mark positions** overlay (red report dots), processed pressure chips, **Clear** (`Delete`/`Backspace`), **Copy** canvas snapshot to clipboard, and live readouts (`Canvas`, `Raw`, `Pressure`, `Tilt`, `AZ/AL`, `Hover`, `Rate`).

### Health, Console & Diagnostics (`Health` / `Settings` / `Advanced`)
- Automated health checks for daemon ownership, Windows Ink / VMulti state (Windows), driver package/service status, and unmapped multi-monitor setups.
- Built-in daemon console output, tablet configuration explorer (`Supported Tablets`), raw config inspector, and plugin manager.

## Linux Setup (Ubuntu, Debian, Fedora, Arch, Alpine, Void & Gentoo)

See [Linux Setup Guide](docs/user/LINUX.md) (`README-LINUX.md` inside Linux packages) and [Gentoo Setup Guide](docs/user/GENTOO.md) (`README-GENTOO.md`) for `.deb` / `.rpm` installation, kernel options (`uinput`, `hidraw`, `hid_uclogic=m`), shared libraries (including `musl` for Alpine/Void/Gentoo), and **Settings → System → Auto-run** (`~/.config/autostart/OpenTabletArtist.desktop` with `--background`).

```sh
# Debian / Ubuntu / Mint
sudo apt install ./OpenTabletArtist-*-linux-x64.deb

# Fedora / Nobara / RHEL
sudo dnf install ./OpenTabletArtist-*-linux-x64.rpm

# Arch / Gentoo / Alpine / Void tarballs (use linux-musl-* on Alpine/Void musl)
tar -xzf OpenTabletArtist-*-linux-*.tar.gz
cd OpenTabletArtist
sudo ./udev/install-udev.sh --blacklist-uclogic
./OpenTabletArtist
```

`install-udev.sh` (and the `.deb` / `.rpm` rules) include `GROUP="input", MODE="0660"` alongside `TAG+="uaccess"` so OpenRC systems without `elogind` work out of the box.

### Community Package Recipes (`packaging/`)

Ready-to-use manifests are included in [`packaging/`](packaging/README.md):
- **Windows (Scoop):** `scoop install https://raw.githubusercontent.com/somewhat69/OpenTabletArtist-RTM500-RTP700/master/packaging/scoop/opentabletartist.json`
- **Arch Linux (AUR PKGBUILD):** [`packaging/aur/PKGBUILD`](packaging/aur/PKGBUILD)
- **Gentoo Linux (Ebuild):** [`packaging/gentoo/`](packaging/gentoo/x11-drivers/opentabletartist-bin/opentabletartist-bin-0.86.2.ebuild)
- **macOS (Homebrew Cask):** [`packaging/homebrew/opentabletartist.rb`](packaging/homebrew/opentabletartist.rb)

## Community & Tablet Testing

- Questions, preset ideas, or show-and-tell? Join **[GitHub Discussions](https://github.com/somewhat69/OpenTabletArtist-RTM500-RTP700/discussions)**.
- Have a **Windows ARM64**, **Linux / Wayland**, or **macOS** machine with a **Huion RTM-500 / RTP-700** (or another OTD tablet)? Share your test feedback in Discussions or [open an issue](https://github.com/somewhat69/OpenTabletArtist-RTM500-RTP700/issues).

## Documentation & Recording

- **[Linux Setup Guide](docs/user/LINUX.md)**, **[Gentoo Setup Guide](docs/user/GENTOO.md)**, **[macOS Setup Guide](docs/user/MACOS.md)**, and **[User Manual](docs/user/USERMANUAL.md)**
- **[Original Docs](https://docs.sevenpens.com/opentabletartist)**

### Record strokes for StrokeCorpus

In **Scribble**, use **Record** to save a recording. Give it a name that describes the stroke pattern. [StrokeCorpus](https://github.com/TheSevenPens/StrokeCorpus) groups familiar names by stroke type. Unfamiliar patterns appear under **Other** and keep the name you entered.
