param([string]$Out) # optional output path (e.g. while M-Helper.exe is running and locked)
$ErrorActionPreference = "Stop"
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if (-not (Test-Path $csc)) {
    throw "csc.exe not found at $csc"
}

$outExe = if ($Out) { $Out } else { Join-Path $dir "M-Helper.exe" }

& $csc `
    /nologo `
    /target:winexe `
    /platform:x64 `
    /optimize+ `
    /debug- `
    /warn:4 `
    /warnaserror+ `
    /win32manifest:"$(Join-Path $dir 'app.manifest')" `
    /out:"$outExe" `
    /r:System.dll `
    /r:System.Drawing.dll `
    /r:System.Windows.Forms.dll `
    /r:System.Management.dll `
    /r:System.ServiceProcess.dll `
    "$(Join-Path $dir 'AssemblyInfo.cs')" `
    "$(Join-Path $dir 'MsiAcpi.cs')" `
    "$(Join-Path $dir 'FirmwareGpuSwitch.cs')" `
    "$(Join-Path $dir 'KeyboardRgb.cs')" `
    "$(Join-Path $dir 'RyzenSmu.cs')" `
    "$(Join-Path $dir 'IntelMsr.cs')" `
    "$(Join-Path $dir 'SystemTuning.cs')" `
    "$(Join-Path $dir 'SettingsForm.cs')" `
    "$(Join-Path $dir 'KeyboardRgbForm.cs')" `
    "$(Join-Path $dir 'FansPowerForm.cs')" `
    "$(Join-Path $dir 'ExtraForm.cs')" `
    "$(Join-Path $dir 'HardwareReport.cs')" `
    "$(Join-Path $dir 'MainForm.cs')" `
    "$(Join-Path $dir 'Program.cs')"

if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

$info = Get-Item $outExe
Write-Host "Built $($info.FullName) ($([Math]::Round($info.Length / 1KB, 1)) KB)"
