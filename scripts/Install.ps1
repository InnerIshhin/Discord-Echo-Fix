<#
  Installs SonarDiscordEchoFix into the current user's profile and registers a
  Windows Task Scheduler task that starts it hidden at every logon.
  No administrator rights needed. No external programs are installed.
#>
$ErrorActionPreference = 'Stop'

$TaskName   = 'SonarDiscordEchoFix'
$InstallDir = Join-Path $env:LOCALAPPDATA 'SonarDiscordEchoFix'
$SourceDir  = $PSScriptRoot

Write-Host ''
Write-Host 'Installing SonarDiscordEchoFix...' -ForegroundColor Cyan

# Stop any previously installed copy so the new version takes over.
Stop-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
Get-CimInstance Win32_Process -Filter "Name = 'powershell.exe'" -ErrorAction SilentlyContinue |
    Where-Object { $_.CommandLine -like '*SonarDiscordEchoFix.ps1*' -and $_.ProcessId -ne $PID } |
    ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Start-Sleep -Seconds 1

New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
foreach ($file in @('SonarDiscordEchoFix.ps1', 'Disable.ps1', 'Disable.cmd', 'Enable.ps1', 'Enable.cmd', 'Diagnose.cmd', 'Uninstall.ps1', 'Uninstall.cmd', 'README.txt')) {
    $src = Join-Path $SourceDir $file
    if (Test-Path -LiteralPath $src) {
        Copy-Item -LiteralPath $src -Destination (Join-Path $InstallDir $file) -Force
    }
}

$scriptPath = Join-Path $InstallDir 'SonarDiscordEchoFix.ps1'
$action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument (
    '-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "{0}"' -f $scriptPath)
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $env:USERNAME
$settings = New-ScheduledTaskSettingsSet `
    -AllowStartIfOnBatteries `
    -DontStopIfGoingOnBatteries `
    -StartWhenAvailable `
    -MultipleInstances IgnoreNew `
    -RestartCount 3 `
    -RestartInterval (New-TimeSpan -Minutes 1) `
    -ExecutionTimeLimit (New-TimeSpan -Seconds 0)
$principal = New-ScheduledTaskPrincipal -UserId $env:USERNAME -LogonType Interactive -RunLevel Limited

Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger `
    -Settings $settings -Principal $principal -Force | Out-Null

# Start it now so you do not need to restart or log off.
Start-ScheduledTask -TaskName $TaskName
Start-Sleep -Seconds 2

Write-Host ''
Write-Host 'Done. The fix is running now and will start automatically at every logon.' -ForegroundColor Green
Write-Host 'It only mutes Discord on the "SteelSeries Sonar - Microphone" playback'
Write-Host 'endpoint, which removes the duplicated microphone audio while you share'
Write-Host 'your entire screen. Your friends (Sonar Chat), game audio, and your'
Write-Host 'normal microphone are not touched.'
Write-Host ''
Write-Host "Installed to: $InstallDir"
Write-Host 'Emergency off switch: run Disable.cmd from that folder.'
Write-Host 'To remove it completely later, run Uninstall.cmd from that folder.'
Write-Host ''
Write-Host 'Test: join a Discord voice channel, share your ENTIRE screen with audio,'
Write-Host 'and ask a friend if they hear your voice once. You can also run:'
Write-Host "  powershell -ExecutionPolicy Bypass -File `"$scriptPath`" -Diagnose"
Write-Host ''
Read-Host 'Press Enter to close'
