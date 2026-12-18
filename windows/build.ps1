$ErrorActionPreference = "Stop"

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "csc.exe not found at $csc"
}

$outExe = Join-Path $PSScriptRoot "DualSyncAudio.exe"
$sources = @(
    (Join-Path $PSScriptRoot "WasapiInterop.cs"),
    (Join-Path $PSScriptRoot "SettingsStore.cs"),
    (Join-Path $PSScriptRoot "AudioSyncEngine.cs"),
    (Join-Path $PSScriptRoot "MainForm.cs"),
    (Join-Path $PSScriptRoot "Program.cs")
)

& $csc `
    /nologo `
    /platform:x64 `
    /optimize+ `
    /target:winexe `
    /out:$outExe `
    /reference:System.dll `
    /reference:System.Drawing.dll `
    /reference:System.Windows.Forms.dll `
    $sources

if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

Write-Host "Built $outExe"
