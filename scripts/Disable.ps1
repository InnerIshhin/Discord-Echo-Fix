<#
  Reverse / emergency off switch for SonarDiscordEchoFix.
  Stops the background script now, disables its logon task so it will not
  start again after a restart, and unmutes Discord on the Sonar Microphone
  endpoint. Nothing is deleted; run Enable.cmd to turn it back on.
#>
$ErrorActionPreference = 'SilentlyContinue'

$TaskName   = 'SonarDiscordEchoFix'
$InstallDir = Join-Path $env:LOCALAPPDATA 'SonarDiscordEchoFix'
$scriptPath = Join-Path $InstallDir 'SonarDiscordEchoFix.ps1'

Write-Host ''
Write-Host 'Turning SonarDiscordEchoFix OFF...' -ForegroundColor Yellow

# Stop it now and stop it from starting at logon.
Stop-ScheduledTask -TaskName $TaskName
Disable-ScheduledTask -TaskName $TaskName | Out-Null

# Make sure no copy of the background script is left running.
Get-CimInstance Win32_Process -Filter "Name = 'powershell.exe'" |
    Where-Object { $_.CommandLine -like '*SonarDiscordEchoFix.ps1*' -and $_.ProcessId -ne $PID } |
    ForEach-Object { Stop-Process -Id $_.ProcessId -Force }

Start-Sleep -Seconds 1

# Undo the mute it applied (if a Discord session is active right now).
if (Test-Path -LiteralPath $scriptPath) {
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $scriptPath -UnmuteOnce | Out-Null
}

Write-Host 'OFF. It will not run again until you run Enable.cmd.' -ForegroundColor Green
Write-Host 'If Discord still shows muted on the Sonar Microphone device in'
Write-Host 'EarTrumpet / Volume Mixer, unmute it there once while sharing.'
Write-Host ''
Read-Host 'Press Enter to close'
