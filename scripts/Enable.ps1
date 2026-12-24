<#
  Turns SonarDiscordEchoFix back on after Disable.cmd:
  re-enables the logon task and starts it immediately.
#>
$ErrorActionPreference = 'SilentlyContinue'

$TaskName = 'SonarDiscordEchoFix'

Write-Host ''
Write-Host 'Turning SonarDiscordEchoFix ON...' -ForegroundColor Cyan

Enable-ScheduledTask -TaskName $TaskName | Out-Null
Start-ScheduledTask -TaskName $TaskName

Write-Host 'ON. It is running now and will start at every logon.' -ForegroundColor Green
Write-Host ''
Read-Host 'Press Enter to close'
