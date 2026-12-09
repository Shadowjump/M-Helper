param([string]$Out) # optional output path for the exe
$ErrorActionPreference = "Stop"
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { throw "csc.exe not found at $csc" }

# Official PawnIO.Modules 0.2.12 module, pinned like M-Helper's other modules.
$mod = Get-Item (Join-Path $dir 'LpcACPIEC.bin')
if ($mod.Length -ne 2612) { throw "Unexpected LpcACPIEC.bin size: $($mod.Length)" }
$sha = (Get-FileHash $mod.FullName -Algorithm SHA256).Hash
if ($sha -ne "C38FD116E7AFF4D1FDB0A494E296BE0A6708E5A22FC72F14587442FB7F8F7906") { throw "LpcACPIEC.bin SHA-256 mismatch: $sha" }

$outExe = if ($Out) { $Out } else { Join-Path $dir "M-Helper-EC-Dump.exe" }
Push-Location $dir   # /resource paths are relative: csc rejects a quoted path with spaces there
try {
    & $csc /nologo /target:winexe /platform:x64 /optimize+ /debug- /warn:4 /warnaserror+ `
        /win32manifest:app.manifest /out:"$outExe" `
        /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Management.dll `
        /resource:LpcACPIEC.bin,MHelperEcDump.LpcACPIEC.bin `
        EcDumper.cs
    if ($LASTEXITCODE -ne 0) { throw "csc failed ($LASTEXITCODE)" }
} finally { Pop-Location }
Write-Host "Built $outExe ($([int]((Get-Item $outExe).Length / 1KB)) KB)"
