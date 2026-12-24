@echo off
title Diagnose SonarDiscordEchoFix
echo Checking the Sonar Microphone endpoint and Discord session...
echo.
if exist "%LOCALAPPDATA%\SonarDiscordEchoFix\SonarDiscordEchoFix.ps1" (
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%LOCALAPPDATA%\SonarDiscordEchoFix\SonarDiscordEchoFix.ps1" -Diagnose
) else (
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0SonarDiscordEchoFix.ps1" -Diagnose
)
echo.
echo If you see "Discord session: muted=True" while sharing your entire
echo screen, the fix is working. "No Discord session" is normal when
echo you are not sharing.
echo.
pause
