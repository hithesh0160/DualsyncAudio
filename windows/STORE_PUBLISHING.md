# Publishing DualSync Audio — Surround Sound to the Microsoft Store

Microsoft waived the individual developer registration fee on Partner Center, so publishing to the Microsoft Store is **$0** (identity verification with a government ID + selfie is required). You also **do not** need to buy a commercial code-signing certificate for Store-only distribution—Microsoft signs the package for you during ingestion.

## Step 1: Register & Reserve Your App Name
1. Sign up at [Microsoft Partner Center](https://partner.microsoft.com/dashboard) as an **Individual** developer (Windows & Xbox program).
2. Complete identity verification.
3. Click **Create a new app** → reserve a name (for example, `DualSync Audio — Surround Sound` or a unique name if already taken).
4. Open **Product management → Product identity** and copy these exact three values:
   - `Package/Identity/Name`
   - `Package/Identity/Publisher` (`CN=...`)
   - `Package/Properties/PublisherDisplayName`

## Step 2: Package `DualSyncAudio.exe` as an MSIX
Because DualSync Audio is a desktop WinForms `.NET Framework 4.x` app, it needs an **MSIX** package declaring the `runFullTrust` capability (a starter template is included at `msix\AppxManifest.xml`).

### Option A — Easiest (Visual Studio)
1. Install **Visual Studio Community** (free) with the **Windows application development** workload.
2. Create a **Windows Application Packaging Project** (or wrap the `.cs` files into a `.csproj` + Packaging Project).
3. Put `DualSyncAudio.exe` in the package root, include the generated PNG icons already prepared in `msix\Assets\` (`StoreLogo.png` 50×50, `Square44x44Logo.png` 44×44, `Square150x150Logo.png` 150×150, `Wide310x150Logo.png` 310×150), and set `AppxManifest.xml` fields from Step 1.
4. Right-click the Packaging Project → **Publish → Create App Packages → Microsoft Store as [Your App]** → build `x64` Release `.msixupload`.

### Option B — Command Line (Windows SDK `makeappx.exe`)
1. Install the **Windows 11 SDK** (gives you `makeappx.exe` and `signtool.exe`).
2. Put `DualSyncAudio.exe`, your updated `AppxManifest.xml`, and `Assets\*.png` into a clean `pkg\` folder.
3. Build the MSIX:
   ```powershell
   makeappx pack /d .\pkg /p .\DualSyncAudio_2.0.0.0_x64.msix
   ```
4. Test locally first with a temporary self-signed cert (do **not** upload a self-signed cert requirement to the Store—Store re-signs it automatically, though you can test install locally with `signtool`).

## Step 3: Upload & Certification Notes (Important!)
1. In Partner Center, start a submission and upload your `.msix` / `.msixupload`.
2. **Required `runFullTrust` Justification:** Under **Submission options**, Partner Center will ask why `runFullTrust` is needed. Enter a clear explanation, e.g.:
   > *"DualSync Audio is a WinForms desktop audio utility that uses Windows WASAPI Loopback capture and Core Audio endpoint routing to synchronize audio playback between built-in speakers and a Bluetooth speaker."*
3. **Important caveat on `IPolicyConfig`:** DualSync Audio uses the undocumented `IPolicyConfig` COM interface to auto-switch the default Windows playback device (the same mechanism used by Store apps like EarTrumpet). Be prepared to mention in **Notes for certification** how to test it (connect a Bluetooth speaker + click Start Sync), and note that Microsoft reviewers occasionally scrutinize undocumented COM usage.
4. Fill out Pricing (`Free`), Age Ratings, Store screenshots, and click **Submit for certification**.

## Faster Free Alternative (No Store Review Needed)
If you just want people to install it cleanly without Partner Center review:
- Publish `DualSyncAudio.exe` + source on **GitHub Releases**, and optionally submit a manifest PR to **[winget-pkgs](https://github.com/microsoft/winget-pkgs)** so anyone can install it via `winget install`.
