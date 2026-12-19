# Privacy Policy — DualSync Audio — Surround Sound

**Effective date:** December 19, 2026  
**Publisher:** Hithesh Puthran

DualSync Audio — Surround Sound (Windows and Android) is built to run **100% locally on your device**.

## Data Collection & Advertising

### Windows App (Microsoft Store)
- **100% offline and ad-free:** Does **not** include ads, analytics, tracking SDKs, crash telemetry, or network requests.
- Does **not** collect, store, transmit, sell, or share any personal information.

### Android App
- Uses **Google AdMob** (Google Mobile Ads SDK) to display a banner ad at the bottom of the screen.
- Google AdMob may collect device identifiers (such as the Android Advertising ID), IP address, and ad interaction data in accordance with [Google's Privacy Policy](https://policies.google.com/privacy).
- Our own code does **not** collect, store, or transmit any personal information or audio.

## Audio Access

- **Windows:** Uses Windows WASAPI Loopback capture strictly in real-time memory to route and delay audio between two playback devices you select on your PC. No audio is recorded to disk or transmitted externally.
- **Android:** Uses Android's `MediaProjection` / `AudioPlaybackCapture` API strictly in real-time memory to mirror media playback to your phone's built-in speaker while a Bluetooth speaker is connected. No audio is recorded to disk or transmitted externally.

## Local Preferences

Your chosen delay offset, speaker selections, and volume preferences are saved locally on your device only (`%LOCALAPPDATA%\DualSyncAudio\settings.ini` on Windows; app-private `SharedPreferences` on Android). You can delete them at any time by uninstalling the app or deleting the settings file.

## Contact

For questions or support, please open an issue at:  
https://github.com/hithesh0160/DualsyncAudio/issues
