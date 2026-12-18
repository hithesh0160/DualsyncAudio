# DualSync Audio — Surround Sound (Android 10+ / API 29+)

Kotlin Android app (launcher name: **DualSync Audio**) that mirrors device media playback to your **phone's built-in speaker** with an adjustable `0–450 ms` delay while your **Bluetooth speaker** plays normally.

## How It Works

1. Uses `MediaProjection` + `AudioPlaybackCaptureConfiguration` (`USAGE_MEDIA`, `USAGE_GAME`, `USAGE_UNKNOWN`, excluding our own UID to prevent feedback loops) inside a `mediaProjection` foreground service (Android 14/15 compliant with `MediaProjection.Callback`).
2. Buffers captured PCM in [`DelayRingBuffer.kt`](app/src/main/java/com/dualsync/audio/DelayRingBuffer.kt) (`48 kHz` stereo, `6–450 ms` delay with gentle clock-drift lock and phone speaker volume `0–200%`).
3. Routes the delayed stream specifically to your phone's speaker via `AudioTrack.setPreferredDevice(AudioDeviceInfo.TYPE_BUILTIN_SPEAKER)`.
4. Includes **Test Click** (plays an 1100 Hz damped pulse through both default Bluetooth routing and the delayed phone-speaker buffer) for easy calibration.

## Android OS Limitations

- **Per-app capture blocks:** Apps that set `ALLOW_CAPTURE_BY_NONE` or `ALLOW_CAPTURE_BY_SYSTEM` (e.g., DRM video apps like Netflix, and sometimes Spotify's native AAudio renderer) block third-party capture and will play on Bluetooth only. YouTube, Chrome, and local players normally work.
- **Permission prompt:** Android requires tapping **Start now** on the system capture confirmation dialog each time you start sync.
- **Single direction:** Android only delays the phone speaker to match Bluetooth (`0–450 ms`).

## Getting the APK

- **Download from GitHub Actions:** Check the **Actions** tab on [GitHub](https://github.com/hithesh0160/DualsyncAudio/actions) and download `DualSyncAudio-Android-Debug-APK`.
- **Build locally:** Open the `android/` folder in **Android Studio** (JDK 17, Android SDK 35, Gradle 8.9+) and run **Build → Build APK(s)**, or run:
  ```bash
  gradle assembleDebug
  ```
