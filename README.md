# Discord Echo Fix

![Discord Echo Fix logo](https://github.com/InnerIshhin/Discord-Echo-Fix/releases/download/v1.2.1/logo.png)

Fixes duplicated microphone audio (echo) when sharing your **entire screen** in Discord while using **SteelSeries Sonar**.

## Download

**[⬇ Download Discord Echo Fix.zip](https://github.com/InnerIshhin/Discord-Echo-Fix/releases/latest/download/Discord.Echo.Fix.zip)**

Or browse all versions on the [Releases page](https://github.com/InnerIshhin/Discord-Echo-Fix/releases).

## The problem

When you share your Entire Screen in Discord with audio, viewers hear your voice twice: once from your microphone, and once inside the stream audio. The known workaround is muting Discord on the "SteelSeries Sonar - Microphone" device in EarTrumpet or Volume Mixer — but that mute resets after every restart.

## What this app does

Pressing **Install** sets up a small script that runs hidden in the background and starts automatically at every logon (via Windows Task Scheduler). Its only job: keep Discord muted on the SteelSeries Sonar - Microphone playback device whenever that session appears while you share, and re-apply the mute if it ever resets. It checks immediately when it starts, then every 5 seconds, so an echo session is muted within a few seconds of starting a share.

It does not touch your friends' voices (Sonar Chat), game audio, or your normal microphone. No admin rights needed, no Streamer Mode needed, no network access, no data collection. Everything is local.

## Requirements

- Windows 10 or 11 (64-bit)
- SteelSeries GG with Sonar enabled
- Discord (stable, PTB, or Canary)

## Install

1. Extract the zip.
2. Run `Discord Echo Fix.exe`.
3. Click **Install** (blue button, on the right).
4. Done. It runs immediately and at every logon. You can close the app.

Windows SmartScreen may warn because the app is unsigned. Click "More info", then "Run anyway".

## Verify it works

Join a Discord voice channel and share your Entire Screen with audio. Ask a friend to confirm they hear you once. Or open the app while sharing: the status line should say "Active — Discord muted". Press **Check status** in the app for a full check.

## Pause / Resume

Open the app and click **Pause** at the bottom. The fix stops, will not start at logon, and the mute is undone. Click **Resume** to turn it back on.

## Remove

Open the app and click **Remove** (on the left), then confirm. This stops the fix, deletes its scheduled task and files, and unmutes Discord. The app file itself is not deleted; delete it manually if you want.

## What gets created on your PC

- Folder: `%LOCALAPPDATA%\SonarDiscordEchoFix` (scripts + a small log)
- Scheduled task named `SonarDiscordEchoFix`, hidden, at logon

## Manual fallback

The `scripts` folder contains the original `.cmd`/`.ps1` files (`Install.cmd`, `Disable.cmd`, `Enable.cmd`, `Uninstall.cmd`, `Diagnose.cmd`) if you prefer not to use the app.

## Building from source

The full C# source is in [`source/`](source/). The release zip is built automatically by GitHub Actions ([`.github/workflows/release.yml`](.github/workflows/release.yml)) on every push to `main`: it decodes the icon/logo assets, runs the logic tests, publishes a self-contained single-file `win-x64` exe with .NET 8, and attaches the zip to the GitHub Release.

Note: `assets/app.ico.b64` and `assets/logo.png.b64` are the app icon and logo stored as base64 text; the workflow decodes them into place before building.

## Credits

Built with [Muse](https://muse.ai), Meta's personal AI agent — designed and iterated with Eyad.
