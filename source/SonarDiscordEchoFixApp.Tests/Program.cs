using System;
using System.IO;
using SonarDiscordEchoFixApp;

internal static class Program
{
    private static int _passed, _failed;

    private static void Check(bool condition, string name)
    {
        if (condition) { _passed++; Console.WriteLine("PASS " + name); }
        else { _failed++; Console.WriteLine("FAIL " + name); Console.WriteLine("::error::Test failed: " + name); }
    }

    private static int Main()
    {
        string local = @"C:\Users\Some One\AppData\Local";
        string install = Logic.GetInstallDir(local);
        Check(install.EndsWith("SonarDiscordEchoFix"), "install dir name");
        Check(Logic.IsSafeInstallDir(install, local), "safe install dir accepted");
        Check(!Logic.IsSafeInstallDir(@"C:\Users\Some One\Downloads", local), "downloads refused");
        Check(!Logic.IsSafeInstallDir(local, local), "localappdata itself refused");
        Check(!Logic.IsSafeInstallDir("", local), "empty path refused");
        Check(!Logic.IsSafeInstallDir(install + @"\..\Downloads", local), "traversal refused");

        Check(Logic.EscapePsSingleQuoted("O'Brien") == "O''Brien", "ps quote escaping");
        string cmd = Logic.BuildRegisterTaskCommand(
            @"C:\Users\O'Brien\AppData\Local\SonarDiscordEchoFix\SonarDiscordEchoFix.ps1", "O'Brien");
        Check(cmd.Contains("O''Brien"), "register cmd escapes user/path");
        Check(cmd.Contains("Register-ScheduledTask") && cmd.Contains("-AtLogOn")
              && cmd.Contains("WindowStyle Hidden") && cmd.Contains("REGISTERED"),
            "register cmd shape");
        Check(!System.Text.RegularExpressions.Regex.IsMatch(cmd,
            "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}"),
            "no hardcoded endpoint GUID");

        string kill = Logic.BuildKillScriptCommand();
        Check(kill.Contains("SonarDiscordEchoFix.ps1") && kill.Contains("$PID"),
            "kill cmd excludes self");

        var t1 = Logic.ParseTaskStatus("EXISTS=1\r\nSTATE=Running\r\nENABLED=True");
        Check(t1.Exists && t1.Running && t1.Enabled, "task running parse");
        var t2 = Logic.ParseTaskStatus("EXISTS=0");
        Check(!t2.Exists, "task missing parse");
        var t3 = Logic.ParseTaskStatus("EXISTS=1\nSTATE=Disabled\nENABLED=True");
        Check(t3.Exists && !t3.Enabled && !t3.Running, "task disabled parse");
        var t4 = Logic.ParseTaskStatus("");
        Check(!t4.Exists, "task empty parse");

        string diagMuted =
            "--- Targeted check ---\r\nEndpoint: SteelSeries Sonar Virtual Audio Device  id={0.0.0.00000000}.{abc}\r\n" +
            "Discord session: muted=True";
        var d1 = Logic.ParseDiagnoseOutput(diagMuted);
        Check(d1.EndpointFound && d1.DiscordSessionFound && d1.DiscordMuted == true,
            "diagnose muted parse");

        string diagNoSession =
            "Endpoint: SteelSeries Sonar Virtual Audio Device  id=x\r\n" +
            "No Discord session on this endpoint yet (normal until you share).";
        var d2 = Logic.ParseDiagnoseOutput(diagNoSession);
        Check(d2.EndpointFound && !d2.DiscordSessionFound && d2.DiscordMuted == null,
            "diagnose no-session parse");

        string diagMissing =
            "Sonar Microphone playback endpoint not found. Is SteelSeries GG / Sonar running?";
        var d3 = Logic.ParseDiagnoseOutput(diagMissing);
        Check(!d3.EndpointFound && d3.EndpointNotFound, "diagnose endpoint-missing parse");

        var d4 = Logic.ParseDiagnoseOutput("Discord session: muted=False");
        Check(d4.DiscordSessionFound && d4.DiscordMuted == false, "diagnose unmuted parse");

        var st1 = Logic.BuildStatus(false, t2, d3, sonarProcessSeen: false);
        Check(st1.Text == "Sonar not detected" && st1.Kind == Logic.StatusKind.Warning,
            "status sonar missing");
        var st2 = Logic.BuildStatus(true, t1, d1, sonarProcessSeen: true);
        Check(st2.Text.Contains("muted") && st2.Kind == Logic.StatusKind.Good,
            "status active muted");
        var st3 = Logic.BuildStatus(false, t2, d2, sonarProcessSeen: true);
        Check(st3.Text == "Not installed", "status not installed");
        var st4 = Logic.BuildStatus(true, t3, d2, sonarProcessSeen: true);
        Check(st4.Text == "Paused", "status paused");
        var st5 = Logic.BuildStatus(true, t2, d2, sonarProcessSeen: true);
        Check(st5.Text.Contains("repair"), "status needs repair");

        // Install button green only while Active (installed + task enabled).
        Check(Logic.IsFixActive(true, t1), "active: installed+running -> green");
        Check(!Logic.IsFixActive(false, t1), "active: not installed -> blue");
        Check(!Logic.IsFixActive(true, t3), "active: paused -> blue");
        Check(!Logic.IsFixActive(true, t2), "active: needs repair -> blue");
        Check(!Logic.IsFixActive(true, null), "active: no task info -> blue");
        Check(Logic.DisplayName == "Discord Echo Fix", "display title without Sonar");

        Check(Logic.ScriptFiles.Length == 11 && Logic.ScriptFiles[0] == Logic.MainScript,
            "embedded script list");

        // Install is a single PowerShell launch: stop + kill + register + start.
        string installCmd = Logic.BuildInstallCommand(
            @"C:\Users\O'Brien\AppData\Local\SonarDiscordEchoFix\SonarDiscordEchoFix.ps1", "O'Brien");
        Check(installCmd.Contains("Stop-ScheduledTask") && installCmd.Contains("Register-ScheduledTask")
              && installCmd.Contains("Start-ScheduledTask") && installCmd.Contains("REGISTERED")
              && installCmd.Contains("O''Brien"),
            "install cmd single-launch shape");
        Check(kill.Contains("-Property ProcessId,CommandLine"), "kill cmd light CIM query");

        // Known states applied from action results (no re-check pass).
        Check(Logic.IsFixActive(true, Logic.ActiveTask()), "known state: active");
        Check(Logic.BuildStatus(true, Logic.ActiveTask(), null, false).Text == "Active",
            "known state: active status line");
        Check(Logic.BuildStatus(true, Logic.PausedTask(), null, false).Text == "Paused",
            "known state: paused status line");
        Check(Logic.BuildStatus(false, Logic.MissingTask(), null, false).Text == "Not installed",
            "known state: removed status line");

        // Background loop interval: immediate first check, then every 5 s.
        string script = null;
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var dir = new DirectoryInfo(start);
            while (dir != null && script == null)
            {
                string candidate = Path.Combine(dir.FullName, "scripts", "SonarDiscordEchoFix.ps1");
                if (File.Exists(candidate)) script = File.ReadAllText(candidate);
                dir = dir.Parent;
            }
            if (script != null) break;
        }
        Check(script != null && script.Contains("Start-Sleep -Seconds 5")
              && !script.Contains("Start-Sleep -Seconds 2"),
            "background loop checks every 5 seconds");

        Console.WriteLine($"--- {_passed} passed, {_failed} failed ---");
        return _failed == 0 ? 0 : 1;
    }
}
