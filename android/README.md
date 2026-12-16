# OpenTabletArtist Android (Huion RTM-500 / RTP-700)

Pure-Kotlin, rootless Android USB HID driver for the **Huion Inspiroy RTM-500** (`HUION_T19h`, 4 express keys) and **Huion Inspiroy RTP-700** (`HUION_T19k`, 6 express keys) using **Android `UsbManager` + Shizuku (`/dev/uhid`)**.

## Features

- **Full-Surface PC Raw Mode (`0xC8`):** Unlocks full physical coordinates (`44199×27599` on RTM-500, `55880×34920` on RTP-700), 8192 pressure levels, ±60° X/Y tilt, and hover cursor in Krita, Clip Studio Paint, and ibisPaint.
- **Custom Active Area:** Interactive drag preview + millimeter/percentage bounds + one-tap **Match Screen Aspect** crop (portrait or landscape) + `0° / 90° / 180° / 270°` rotation.
- **Hover Right-Click & Mouse Buttons:** Supports tip-safe Stylus Hover Right-Click (`BTN_STYLUS` at pen coordinates) and cursor-safe Mouse Click handoff (`BTN_RIGHT`, `BTN_LEFT`, `BTN_MIDDLE` over `/dev/uhid`).
- **Motion-Based Touch & Phone Glide:** Touch strip (`0xF0` 7-zone linear bar) with `Swipe Speed` acceleration and exponential-decay `Phone Glide` inertia scrolling.
- **Pressure Curve & Smoothing:** Softness, Input/Output Min-Max, Cut deadzone, and per-stroke EMA smoothing.
- **Dynamic 4-Key / 6-Key Layout:** Auto-detects RTM-500 (`K1–K4`) vs RTP-700 (`K1–K6`) from firmware/descriptor limits and adjusts left-handed (`180°`) key inversion accordingly.

## Attribution

USB OTG initialization (`UsbManager` + `0xC8`/`0xC9`) and rootless Shizuku `/dev/uhid` UserService architecture adapted from [`PerikiyoXD/H1161-Android-Driver`](https://github.com/PerikiyoXD/H1161-Android-Driver) (MIT License). Pressure curve, smoothing, hover right-click safety, and Motion-based touch / Phone Glide physics ported from `OpenTabletArtist` / `OpenTabletDriver`.
