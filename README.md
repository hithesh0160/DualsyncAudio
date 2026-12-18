# DualSync Audio — Surround Sound

Play synchronized audio through both your **built-in PC / phone speakers** and a **Bluetooth speaker** at the same time — turning two separate speakers into a synchronized surround soundstage with live millisecond calibration and zero virtual audio cables.

## Why It Exists

Bluetooth speakers naturally have ~100–250 ms of wireless codec/radio delay, while built-in speakers usually play right away (or on some laptops, driver DSP adds its own latency). **DualSync Audio** captures system playback and buffers the faster speaker so both hit your ears in lockstep with zero echo.

## Platforms

| Platform | Folder | Key Capabilities |
|---|---|---|
| **Windows 10 / 11 (x64)** | [`windows/`](windows/) | Driverless WASAPI Loopback + `IPolicyConfig`, bidirectional sync (`-350 ms` to `+450 ms`), live gain + BT volume, system tray, Test Sync Click |
| **Android 10+ (API 29+)** | [`android/`](android/) | `MediaProjection` + `AudioPlaybackCapture` + `AudioTrack.setPreferredDevice(TYPE_BUILTIN_SPEAKER)`, `0–450 ms` phone-speaker delay, Test Click |

## Download Prebuilt Binaries (GitHub Actions)

Every push to `main` automatically builds both platforms in [GitHub Actions](https://github.com/hithesh0160/DualsyncAudio/actions):

1. Open the **Actions** tab on GitHub and select the latest **Build Windows & Android** run.
2. Under **Artifacts**, download:
   - **`DualSyncAudio-Windows-x64`** → `DualSyncAudio.exe`
   - **`DualSyncAudio-Android-Debug-APK`** → `app-debug.apk`

## Documentation

- **Windows App Setup & Calibration:** [`windows/README.md`](windows/README.md)
- **Publishing to Microsoft Store (MSIX):** [`windows/STORE_PUBLISHING.md`](windows/STORE_PUBLISHING.md)
- **Android App Setup & OS Limits:** [`android/README.md`](android/README.md)
