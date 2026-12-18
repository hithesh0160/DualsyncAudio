# DualSync Audio — Surround Sound (Windows)

A lightweight, driverless Windows 10/11 utility that plays system audio through **both your Bluetooth speaker and your laptop/PC speakers in sync** — without needing VB-Cable, Stereo Mix, or VoiceMeeter.

## How Bidirectional Sync Works (`-350 ms` to `+450 ms`)

- **Right of `0` (`+1 ms` to `+450 ms`) — Delay Laptop:** Sets your Bluetooth Stereo speaker as Windows Default (`eConsole` & `eMultimedia`, leaving `eCommunications` untouched so calls don't trigger mono Hands-Free mode), captures via WASAPI Loopback, and delays your laptop speakers by `+X ms` to match Bluetooth.
- **Left of `0` (`-1 ms` to `-350 ms`) — Delay Bluetooth:** If at `0 ms` your laptop speaker still plays *after* Bluetooth (for example, due to audio driver DSP latency), drag left below `0`. DualSync Audio automatically switches Windows Default to your laptop speakers and delays the Bluetooth speaker instead.
- **Clean Restore:** Clicking **Stop Sync** or exiting the app automatically restores your previous Windows default playback device.

## Quick Start

1. **Close Branchout Audio / VoiceMeeter** if running.
2. Connect your **Bluetooth speaker** in **Headphones / Stereo (A2DP)** mode (avoid *Hands-Free*).
3. Run `DualSyncAudio.exe`.
4. Confirm both dropdowns (**Bluetooth Speaker** + **Laptop / Wired Speaker**) and click **Start Sync**.
5. Click **Test Sync Click: ON**:
   - Drag **right (`+`)** if Bluetooth plays behind your laptop speakers.
   - Drag **left (`-`)** if your laptop speakers play behind Bluetooth at `0 ms`.
   - Stop once the double click merges into a single crisp click, then turn **Test Sync Click** off.
6. Your calibrated delay, volume, and speaker choices are saved automatically to `%LOCALAPPDATA%\DualSyncAudio\settings.ini`.

## Troubleshooting

- **Only one speaker plays / silence:** Open `Win + R` → `mmsys.cpl` → **Playback** → select each speaker → **Properties** → **Advanced** → uncheck *"Allow applications to take exclusive control of this device"* and turn **Spatial sound** off.
- **Poor Bluetooth audio quality:** In `mmsys.cpl` → **Recording**, disable your Bluetooth speaker's microphone entry so Windows keeps it on Stereo (`A2DP`) instead of Hands-Free (`AG Audio`).

## Build & Self-Test

Requires only Windows `.NET Framework 4.x` (`csc.exe`, built into Windows 10/11):

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
.\DualSyncAudio.exe --self-test | Out-String
```

For Microsoft Store packaging instructions, see [`STORE_PUBLISHING.md`](STORE_PUBLISHING.md).
