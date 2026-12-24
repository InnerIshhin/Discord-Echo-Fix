<#
  Removes SonarDiscordEchoFix completely:
  stops the background script, deletes the scheduled task, unmutes Discord on
  the Sonar Microphone endpoint (if a session is active), and deletes its folder.
#>
$ErrorActionPreference = 'SilentlyContinue'

$TaskName   = 'SonarDiscordEchoFix'
$InstallDir = Join-Path $env:LOCALAPPDATA 'SonarDiscordEchoFix'
$scriptPath = Join-Path $InstallDir 'SonarDiscordEchoFix.ps1'

Write-Host ''
Write-Host 'Removing SonarDiscordEchoFix...' -ForegroundColor Cyan

# 1) Unmute Discord on the Sonar Microphone endpoint while we still can.
if (Test-Path -LiteralPath $scriptPath) {
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $scriptPath -UnmuteOnce | Out-Null
}

# 2) Stop and delete the scheduled task.
Stop-ScheduledTask -TaskName $TaskName
Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false

# 3) Stop any running copy of the background script.
Get-CimInstance Win32_Process -Filter "Name = 'powershell.exe'" |
    Where-Object { $_.CommandLine -like '*SonarDiscordEchoFix.ps1*' -and $_.ProcessId -ne $PID } |
    ForEach-Object { Stop-Process -Id $_.ProcessId -Force }

Start-Sleep -Seconds 1

# 4) Delete the install folder (unless we are running from inside it and files
#    are locked; then leave a note).
if ((Resolve-Path $PSScriptRoot).Path -ne (Resolve-Path $InstallDir -ErrorAction SilentlyContinue).Path) {
    Remove-Item -LiteralPath $InstallDir -Recurse -Force
    Write-Host 'Removed.' -ForegroundColor Green
} else {
    Get-ChildItem -LiteralPath $InstallDir -File |
        Where-Object { $_.Name -notin @('Uninstall.ps1', 'Uninstall.cmd') } |
        Remove-Item -Force
    Write-Host 'Task removed and fix stopped.' -ForegroundColor Green
    Write-Host "You can now delete this folder manually: $InstallDir"
}

Write-Host 'Note: if Discord still shows muted on the Sonar Microphone device in'
Write-Host 'EarTrumpet / Volume Mixer, unmute it there once while sharing.'
Write-Host ''
Read-Host 'Press Enter to close'
