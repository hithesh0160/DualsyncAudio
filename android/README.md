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

## Google AdMob Banner Setup

The Android app includes a bottom banner powered by **Google AdMob** (`play-services-ads:23.6.0`), configured via environment variables in [`app/build.gradle.kts`](app/build.gradle.kts). By default it uses **Google's official test IDs** so test builds show safe test ads immediately.

To go live with your own AdMob account (do **not** reuse another app's App ID):

1. Open [Google AdMob](https://admob.google.com) → **Apps → Add app** → create a new **Android** app for **DualSync Audio**.
2. Create a **Banner** ad unit under that app.
3. In GitHub → **Settings → Secrets and variables → Actions**, add:
   - `ADMOB_APP_ID`: `ca-app-pub-XXXXXXXXXXXXXXXX~YYYYYYYYYY`
   - `ADMOB_BANNER_ID`: `ca-app-pub-XXXXXXXXXXXXXXXX/ZZZZZZZZZZ`
4. Re-run the **Build Windows & Android** workflow (or push a commit). Your existing `app-ads.txt` entry (`google.com, pub-3790076266994613, DIRECT, f08c47fec0942fa0`) applies automatically when hosted on your Play Store developer website.

## Getting the APK

- **Download from GitHub Actions:** Check the **Actions** tab on [GitHub](https://github.com/hithesh0160/DualsyncAudio/actions) and download `DualSyncAudio-Android-Debug-APK`.
- **Build locally:** Open the `android/` folder in **Android Studio** (JDK 17, Android SDK 35, Gradle 8.9+) and run **Build → Build APK(s)**, or run:
  ```bash
  gradle assembleDebug
  ```
