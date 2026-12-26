param([string]$Out) # optional output path (e.g. while M-Helper.exe is running and locked)
$ErrorActionPreference = "Stop"
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if (-not (Test-Path $csc)) {
    throw "csc.exe not found at $csc"
}

$outExe = if ($Out) { $Out } else { Join-Path $dir "M-Helper.exe" }

Push-Location $dir   # /resource paths are relative: csc rejects a quoted path with spaces there
# UI translations: every lang\<code>.json is embedded as MHelper.Lang.<code>.json (see Lang.cs).
$langRes = @(Get-ChildItem -Path (Join-Path $dir 'lang') -Filter '*.json' -ErrorAction SilentlyContinue |
    Sort-Object Name | ForEach-Object { "/resource:lang\$($_.Name),MHelper.Lang.$($_.Name)" })
& $csc `
    /nologo `
    /target:winexe `
    /platform:x64 `
    /optimize+ `
    /debug- `
    /warn:4 `
    /warnaserror+ `
    /win32manifest:"$(Join-Path $dir 'app.manifest')" `
    /win32icon:"$(Join-Path $dir 'M-Helper.ico')" `
    /out:"$outExe" `
    /r:System.dll `
    /r:System.Drawing.dll `
    /r:System.Windows.Forms.dll `
    /r:System.Management.dll `
    /r:System.ServiceProcess.dll `
    /r:System.IO.Compression.dll `
    /r:System.Web.Extensions.dll `
    /resource:tools\ec-dumper\LpcACPIEC.bin,MHelper.LpcACPIEC.bin `
    /resource:fonts\Orbitron.ttf,MHelper.Fonts.Orbitron.ttf `
    /resource:fonts\Tomorrow-Bold.ttf,MHelper.Fonts.Tomorrow-Bold.ttf `
    $langRes `
    "$(Join-Path $dir 'Lang.cs')" `
    "$(Join-Path $dir 'AssemblyInfo.cs')" `
    "$(Join-Path $dir 'MsiAcpi.cs')" `
    "$(Join-Path $dir 'EcLayout.cs')" `
    "$(Join-Path $dir 'MsiWmiV1.cs')" `
    "$(Join-Path $dir 'EcDirect.cs')" `
    "$(Join-Path $dir 'EcLayouts.Data.cs')" `
    "$(Join-Path $dir 'FirmwareGpuSwitch.cs')" `
    "$(Join-Path $dir 'KeyboardRgb.cs')" `
    "$(Join-Path $dir 'KeyboardBacklightForm.cs')" `
    "$(Join-Path $dir 'KeyboardLightFollow.cs')" `
    "$(Join-Path $dir 'FanCurveCommand.cs')" `
    "$(Join-Path $dir 'CrashLog.cs')" `
    "$(Join-Path $dir 'RyzenSmu.cs')" `
    "$(Join-Path $dir 'IntelMsr.cs')" `
    "$(Join-Path $dir 'SystemTuning.cs')" `
    "$(Join-Path $dir 'SettingsForm.cs')" `
    "$(Join-Path $dir 'Hotkeys.cs')" `
    "$(Join-Path $dir 'HotkeysForm.cs')" `
    "$(Join-Path $dir 'KeyboardRgbForm.cs')" `
    "$(Join-Path $dir 'KeyboardRgbLive.cs')" `
    "$(Join-Path $dir 'FansPowerForm.cs')" `
    "$(Join-Path $dir 'ExtraForm.cs')" `
    "$(Join-Path $dir 'OledCare.cs')" `
    "$(Join-Path $dir 'HardwareReport.cs')" `
    "$(Join-Path $dir 'MainForm.cs')" `
    "$(Join-Path $dir 'MainForm.Power.cs')" `
    "$(Join-Path $dir 'MainForm.Features.cs')" `
    "$(Join-Path $dir 'DisplayRefresh.cs')" `
    "$(Join-Path $dir 'RefreshRateRule.cs')" `
    "$(Join-Path $dir 'GpuTuning.cs')" `
    "$(Join-Path $dir 'GpuTuningForm.cs')" `
    "$(Join-Path $dir 'CurveLabLink.cs')" `
    "$(Join-Path $dir 'MsiUpdates.cs')" `
    "$(Join-Path $dir 'UpdatesForm.cs')" `
    "$(Join-Path $dir 'Telemetry.cs')" `
    "$(Join-Path $dir 'FanLink.cs')" `
    "$(Join-Path $dir 'GameMode.cs')" `
    "$(Join-Path $dir 'GamesForm.cs')" `
    "$(Join-Path $dir 'MainForm.Game.cs')" `
    "$(Join-Path $dir 'Overlay.cs')" `
    "$(Join-Path $dir 'OverlayForm.cs')" `
    "$(Join-Path $dir 'Updater.cs')" `
    "$(Join-Path $dir 'Program.cs')"

$cscExit = $LASTEXITCODE
Pop-Location
if ($cscExit -ne 0) {
    throw "Compilation failed with exit code $cscExit"
}

$info = Get-Item $outExe
Write-Host "Built $($info.FullName) ($([Math]::Round($info.Length / 1KB, 1)) KB)"

# Synology Drive skips every M-Helper.exe (a running copy locks it and stalls the sync), so each build is
# also zipped with its modules into release\M-Helper-build.zip: that zip is what reaches the other PCs.
# Not for a build to another path (-Out: a test build must not replace the synced copy) or in CI (it packs its own).
if ($Out -or $env:GITHUB_ACTIONS -eq 'true') { return }
$zipDir = Join-Path $dir "release"
New-Item -ItemType Directory -Force $zipDir | Out-Null
$stage = Join-Path $env:TEMP ("mhelper-build-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item $outExe (Join-Path $stage "M-Helper.exe")
foreach ($f in "RyzenSMU.bin", "IntelMSR.bin", "IntelMCHBAR.bin", "README.md", "USER_GUIDE.md", "LICENSE", "THIRD_PARTY_NOTICES.md", "fonts\OFL-orbitron.txt", "fonts\OFL-tomorrow.txt") {
    $src = Join-Path $dir $f
    if (Test-Path $src) { Copy-Item $src $stage }
}
$zip = Join-Path $zipDir "M-Helper-build.zip"
Compress-Archive -Path (Join-Path $stage "*") -DestinationPath $zip -Force
Remove-Item $stage -Recurse -Force
Write-Host "Zipped $zip (synced copy of this build)"
