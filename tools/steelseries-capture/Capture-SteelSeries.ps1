# M-Helper: record what SteelSeries GG sends to the MSI SteelSeries keyboard and light bar.
# Needs Wireshark with USBPcap (both free). Records one short capture per step, keeps only
# what the PC SENDS to USB devices (no keystrokes), and zips the result on the Desktop.
# Read-only for the laptop: it only listens. Nothing is sent to any device.

$ErrorActionPreference = 'Stop'
$Seconds = 15

function Say($t, $c = 'Gray') { Write-Host $t -ForegroundColor $c }
function Pause-Enter($t) { Write-Host ''; Read-Host $t | Out-Null }
# tshark writes warnings to stderr; with 'Stop' Windows PowerShell 5.1 turns those into a crash. Native calls go through this.
function Invoke-Tshark {
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { & $script:tshark @args 2>$null } finally { $ErrorActionPreference = $old }
}
$psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'   # full path: never one from the current folder

# --- Run as administrator (USBPcap needs it) ---
$id = [Security.Principal.WindowsIdentity]::GetCurrent()
if (-not (New-Object Security.Principal.WindowsPrincipal($id)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Say 'Asking for administrator rights (USBPcap needs them)...' 'Yellow'
    Start-Process $psExe -Verb RunAs -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"")
    exit
}

Say '=== M-Helper SteelSeries capture ===' 'Cyan'
Say 'This records the commands SteelSeries GG sends to your keyboard, so M-Helper can learn the effects.'
Say 'Only lighting-type commands the PC sends to USB devices are kept. Keystrokes are removed before anything is saved.'
Say ''

# --- Find tshark (comes with Wireshark) ---
$tshark = $null
foreach ($p in @("$env:ProgramFiles\Wireshark\tshark.exe", "${env:ProgramFiles(x86)}\Wireshark\tshark.exe")) {
    if ($p -and (Test-Path $p)) { $tshark = $p; break }
}
if (-not $tshark) {
    Say 'Wireshark was not found.' 'Red'
    Say 'Install it from https://www.wireshark.org/download.html and tick "Install USBPcap" in the installer,'
    Say 'then restart Windows and run this again.'
    Pause-Enter 'Press Enter to close'
    exit 1
}

# --- Find the USBPcap interfaces ---
$ifaces = @()
try {
    $list = Invoke-Tshark -D
    foreach ($line in $list) {
        if ($line -match '(\\\\\.\\USBPcap\d+)') { $ifaces += $Matches[1] }
        elseif ($line -match '\b(USBPcap\d+)\b') { $ifaces += $Matches[1] }
    }
} catch { }
if ($ifaces.Count -eq 0) {
    Say 'Wireshark is installed, but USBPcap is not (or Windows has not been restarted since).' 'Red'
    Say 'Run the Wireshark installer again, tick "Install USBPcap", restart Windows, and run this again.'
    Pause-Enter 'Press Enter to close'
    exit 1
}
Say ("USB root hubs found: " + ($ifaces -join ', ')) 'Green'

# --- Output folder ---
$stamp = (Get-Date).ToString('yyyyMMdd-HHmmss')
$work = Join-Path $env:TEMP "mhelper-ss-capture-$stamp"
$out = Join-Path $work 'out'
New-Item -ItemType Directory -Force $out | Out-Null
$log = Join-Path $out 'steps.txt'
"M-Helper SteelSeries capture $stamp (local time)" | Out-File $log -Encoding ascii
"Model: " + (Get-CimInstance Win32_ComputerSystem).Model | Out-File $log -Append -Encoding ascii
"BIOS: " + (Get-CimInstance Win32_BIOS).SMBIOSBIOSVersion | Out-File $log -Append -Encoding ascii
$gg = Get-Process -Name 'SteelSeriesGG*', 'SteelSeriesEngine*' -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Name -Unique
"SteelSeries processes running: " + ($(if ($gg) { $gg -join ', ' } else { 'none' })) | Out-File $log -Append -Encoding ascii
"SteelSeries / MSI USB devices present:" | Out-File $log -Append -Encoding ascii
Get-PnpDevice -PresentOnly -ErrorAction SilentlyContinue | Where-Object { $_.InstanceId -match 'VID_(1038|1462|0DB0)' } |
    ForEach-Object { "  " + ($_.InstanceId -replace '\\[^\\]*$', '') + "  " + $_.Class } | Sort-Object -Unique | Out-File $log -Append -Encoding ascii
"" | Out-File $log -Append -Encoding ascii

# Keep: control requests the PC sends (SET_REPORT feature reports) + interrupt OUT reports (HID output) + SteelSeries
# device descriptors (vendor / product id only: decode_capture.py finds the keyboard by them; no serial number in it).
# Drop: everything else devices send back (keystrokes, mouse, touchpad, string / serial-number replies) and bulk /
# isochronous traffic (USB drives, network adapters, cameras, audio).
$keepFilter = '(usb.transfer_type == 0x02 && usb.bmRequestType.direction == 0) || (usb.transfer_type == 0x01 && usb.endpoint_address.direction == 0) || (usb.transfer_type == 0x02 && usb.bDescriptorType == 0x01 && usb.idVendor == 0x1038)'
$setReport = 'usbhid.setup.bRequest == 0x09'

$steps = @(
    @{ n = '01-static';      t = 'STATIC, one colour (for example red). This checks that the capture works.' },
    @{ n = '02-breathing';   t = 'BREATHING (or "Pulse" / "Breath"), any colour.' },
    @{ n = '03-breathing-fast'; t = 'The same BREATHING effect, but change its SPEED to the fastest.' },
    @{ n = '04-wave';        t = 'WAVE / RAINBOW (a colour moving across the keys).' },
    @{ n = '05-colour-shift'; t = 'COLOUR SHIFT / CYCLE (the whole keyboard changing colour), if GG has it.' },
    @{ n = '06-reactive';    t = 'REACTIVE (keys light up when pressed), if GG has it. Press a few keys during the capture.' },
    @{ n = '07-lightbar';    t = 'The LIGHT BAR (front edge), if the laptop has one: set it to any effect, then to a single colour.' },
    @{ n = '07b-touchpad';   t = 'The TOUCHPAD light, if the laptop has one (in GG or MSI Center): set it to one colour, then another colour, then off.' },
    @{ n = '08-gg-exit';     t = 'EXIT SteelSeries GG completely (tray icon -> Exit). Watch what the keyboard does.' }
)

Say ''
Say 'How it works: for each step, press Enter, then within 15 seconds do the step in SteelSeries GG' 'Cyan'
Say 'with the MOUSE, and wait until the countdown ends. Then say in one line what the keyboard did.' 'Cyan'
Say 'Type S instead of Enter to skip a step GG does not have.' 'Cyan'
Pause-Enter 'Open SteelSeries GG on the keyboard lighting page, then press Enter'

$summary = @()
$p = $null
# Ctrl+C mid-step: the finally below still stops tshark and deletes the unfiltered capture (it holds keystrokes).
try {
foreach ($s in $steps) {
    Say ''
    Say ("STEP " + $s.n + ": " + $s.t) 'Yellow'
    $ans = Read-Host 'Press Enter to start the capture (S = skip)'
    if ($ans -match '^[sS]') { "$($s.n): skipped" | Out-File $log -Append -Encoding ascii; continue }

    $raw = Join-Path $work ($s.n + '-raw.pcapng')
    $targs = @()
    foreach ($i in $ifaces) { $targs += @('-i', $i) }
    $targs += @('-q', '-a', "duration:$Seconds", '-w', "`"$raw`"")
    $start = (Get-Date).ToUniversalTime().ToString('HH:mm:ss')
    $p = Start-Process -FilePath $tshark -ArgumentList $targs -PassThru -WindowStyle Hidden
    Say "Capturing for $Seconds s: do the step in GG now (mouse only)." 'Green'
    for ($k = $Seconds; $k -gt 0; $k--) { Write-Host -NoNewline "$k "; Start-Sleep 1 }
    Write-Host ''
    if (-not $p.WaitForExit(15000)) { try { $p.Kill(); $p.WaitForExit(3000) | Out-Null } catch { } }   # let it release the file

    $kept = Join-Path $out ($s.n + '.pcapng')
    $count = '?'
    if (Test-Path $raw) {
        try {
            Invoke-Tshark -r $raw -Y $keepFilter -w $kept | Out-Null
            if ($LASTEXITCODE -ne 0 -or -not (Test-Path $kept)) {
                Say 'Could not filter this capture; it is NOT kept (it could contain keystrokes).' 'Red'
                Remove-Item $kept -Force -ErrorAction SilentlyContinue
                $count = 'filter failed'
            } else {
                $n = (Invoke-Tshark -r $kept -Y $setReport | Measure-Object).Count
                $count = "$n SET_REPORT packets"
            }
        } finally {
            Remove-Item $raw -Force -ErrorAction SilentlyContinue   # the unfiltered capture never stays on disk
        }
    } else {
        Say 'Nothing was recorded for this step.' 'Red'
        $count = 'no file'
    }
    Say "Recorded: $count" 'Green'
    $what = Read-Host 'What did the keyboard do? (one line, Enter to skip)'
    "$($s.n): start $start UTC, $count | $($s.t) | tester: $what" | Out-File $log -Append -Encoding ascii
    $summary += "$($s.n): $count"
}
} finally {
    if ($p -and -not $p.HasExited) { try { $p.Kill(); $p.WaitForExit(3000) | Out-Null } catch { } }
    Remove-Item (Join-Path $work '*-raw.pcapng') -Force -ErrorAction SilentlyContinue
}

# --- Zip to the Desktop ---
$zip = Join-Path ([Environment]::GetFolderPath('Desktop')) "M-Helper-SteelSeries-capture-$stamp.zip"
Compress-Archive -Path (Join-Path $out '*') -DestinationPath $zip -Force
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue

Say ''
Say 'Done.' 'Cyan'
$summary | ForEach-Object { Say $_ }
Say ''
Say "Saved: $zip" 'Green'
Say 'Please attach this zip to the GitHub issue. If step 01 shows 0 packets, tell us: the capture missed the keyboard.'
Pause-Enter 'Press Enter to close'
