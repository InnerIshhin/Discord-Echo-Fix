using System;
using System.IO;

namespace SonarDiscordEchoFixApp
{
    /// <summary>Pure logic shared by the app and its tests (no WinForms, no Windows APIs).</summary>
    public static class Logic
    {
        public const string DisplayName = "Discord Echo Fix";
        public const string TaskName = "SonarDiscordEchoFix";
        public const string InstallDirName = "SonarDiscordEchoFix";
        public const string MainScript = "SonarDiscordEchoFix.ps1";

        public static readonly string[] ScriptFiles =
        {
            "SonarDiscordEchoFix.ps1",
            "Install.ps1", "Install.cmd",
            "Disable.ps1", "Disable.cmd",
            "Enable.ps1", "Enable.cmd",
            "Uninstall.ps1", "Uninstall.cmd",
            "Diagnose.cmd",
            "README.txt"
        };

        public static string GetInstallDir(string localAppData)
        {
            if (string.IsNullOrWhiteSpace(localAppData))
                throw new ArgumentException("LOCALAPPDATA is empty", nameof(localAppData));
            return Path.Combine(localAppData, InstallDirName);
        }

        /// <summary>Guard so Remove can only ever delete our own install folder.</summary>
        public static bool IsSafeInstallDir(string installDir, string localAppData)
        {
            if (string.IsNullOrWhiteSpace(installDir) || string.IsNullOrWhiteSpace(localAppData))
                return false;
            string full = Path.GetFullPath(installDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string expected = Path.GetFullPath(GetInstallDir(localAppData))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(full, expected, StringComparison.OrdinalIgnoreCase);
        }

        public static string EscapePsSingleQuoted(string value)
        {
            return (value ?? string.Empty).Replace("'", "''");
        }

        /// <summary>PowerShell command that registers the hidden logon task (matches Install.ps1).</summary>
        public static string BuildRegisterTaskCommand(string scriptPath, string userName)
        {
            string script = EscapePsSingleQuoted(scriptPath);
            string user = EscapePsSingleQuoted(userName);
            return
                "$ErrorActionPreference='Stop';" +
                "$action=New-ScheduledTaskAction -Execute 'powershell.exe' -Argument " +
                "('-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{0}\"' -f '" + script + "');" +
                "$trigger=New-ScheduledTaskTrigger -AtLogOn -User '" + user + "';" +
                "$settings=New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries " +
                "-StartWhenAvailable -MultipleInstances IgnoreNew -RestartCount 3 " +
                "-RestartInterval (New-TimeSpan -Minutes 1) -ExecutionTimeLimit (New-TimeSpan -Seconds 0);" +
                "$principal=New-ScheduledTaskPrincipal -UserId '" + user + "' -LogonType Interactive -RunLevel Limited;" +
                "Register-ScheduledTask -TaskName '" + TaskName + "' -Action $action -Trigger $trigger " +
                "-Settings $settings -Principal $principal -Force | Out-Null;" +
                "Start-ScheduledTask -TaskName '" + TaskName + "';" +
                "Write-Output 'REGISTERED'";
        }

        /// <summary>Kills background copies of the fix script, never the calling process.</summary>
        public static string BuildKillScriptCommand()
        {
            // -Property keeps the CIM query light (only the two fields we need).
            return
                "Get-CimInstance Win32_Process -Filter \"Name = 'powershell.exe'\" " +
                "-Property ProcessId,CommandLine -ErrorAction SilentlyContinue | " +
                "Where-Object { $_.CommandLine -like '*" + MainScript + "*' -and $_.ProcessId -ne $PID } | " +
                "ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue };" +
                "Write-Output 'KILLED'";
        }

        /// <summary>
        /// Whole Install in ONE PowerShell launch: stop any previous copy,
        /// kill stray script processes, register the logon task, start it.
        /// (Previously this was separate launches plus a full diagnose
        /// re-check, which made Install feel hung.)
        /// </summary>
        public static string BuildInstallCommand(string scriptPath, string userName)
        {
            return
                "Stop-ScheduledTask -TaskName '" + TaskName + "' -ErrorAction SilentlyContinue;" +
                BuildKillScriptCommand() + ";" +
                BuildRegisterTaskCommand(scriptPath, userName);
        }

        public static string BuildTaskStatusCommand()
        {
            return
                "$t=Get-ScheduledTask -TaskName '" + TaskName + "' -ErrorAction SilentlyContinue;" +
                "if($null -eq $t){Write-Output 'EXISTS=0'}else{" +
                "Write-Output 'EXISTS=1';" +
                "Write-Output ('STATE=' + $t.State);" +
                "Write-Output ('ENABLED=' + $t.Settings.Enabled)}";
        }

        public sealed class TaskInfo
        {
            public bool Exists;
            public bool Enabled;
            public bool Running;
            public string State = "";
        }

        // Known states applied straight from an action's own result, so
        // Install/Remove/Pause/Resume never need a re-check pass.
        public static TaskInfo ActiveTask() =>
            new TaskInfo { Exists = true, Enabled = true, Running = true, State = "Running" };
        public static TaskInfo PausedTask() =>
            new TaskInfo { Exists = true, Enabled = false, Running = false, State = "Disabled" };
        public static TaskInfo MissingTask() =>
            new TaskInfo { Exists = false, Enabled = false, Running = false, State = "" };

        public static TaskInfo ParseTaskStatus(string output)
        {
            var info = new TaskInfo();
            if (string.IsNullOrEmpty(output)) return info;
            foreach (string raw in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = raw.Trim();
                if (line.StartsWith("EXISTS=", StringComparison.OrdinalIgnoreCase))
                    info.Exists = line.Substring(7).Trim() == "1";
                else if (line.StartsWith("STATE=", StringComparison.OrdinalIgnoreCase))
                {
                    info.State = line.Substring(6).Trim();
                    info.Running = string.Equals(info.State, "Running", StringComparison.OrdinalIgnoreCase);
                }
                else if (line.StartsWith("ENABLED=", StringComparison.OrdinalIgnoreCase))
                    info.Enabled = string.Equals(line.Substring(8).Trim(), "True", StringComparison.OrdinalIgnoreCase);
            }
            if (string.Equals(info.State, "Disabled", StringComparison.OrdinalIgnoreCase))
                info.Enabled = false;
            return info;
        }

        public sealed class DiagnoseInfo
        {
            public bool EndpointFound;
            public bool EndpointNotFound;
            public bool DiscordSessionFound;
            public bool? DiscordMuted;
            public bool HasError;
        }

        public static DiagnoseInfo ParseDiagnoseOutput(string output)
        {
            var info = new DiagnoseInfo();
            if (string.IsNullOrEmpty(output)) return info;
            string text = output;
            info.HasError = text.IndexOf("ERROR:", StringComparison.OrdinalIgnoreCase) >= 0;
            info.EndpointNotFound =
                text.IndexOf("endpoint not found", StringComparison.OrdinalIgnoreCase) >= 0;
            // Targeted-check section lines produced by SonarDiscordEchoFix.ps1 -Diagnose.
            info.EndpointFound =
                text.IndexOf("Endpoint:", StringComparison.OrdinalIgnoreCase) >= 0 && !info.EndpointNotFound;
            if (text.IndexOf("Discord session: muted=True", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                info.DiscordSessionFound = true;
                info.DiscordMuted = true;
            }
            else if (text.IndexOf("Discord session: muted=False", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                info.DiscordSessionFound = true;
                info.DiscordMuted = false;
            }
            else if (text.IndexOf("No Discord session", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                info.DiscordSessionFound = false;
                info.DiscordMuted = null;
            }
            return info;
        }

        public enum StatusKind { Neutral, Good, Warning }

        public sealed class StatusInfo
        {
            public string Text = "";
            public StatusKind Kind = StatusKind.Neutral;
        }

        /// <summary>
        /// True when the fix is installed and its task is enabled/running
        /// (the "Active" states). Drives the Install button turning green;
        /// not installed / paused / needs repair stays blue.
        /// </summary>
        public static bool IsFixActive(bool installed, TaskInfo task)
        {
            return installed && task != null && task.Exists && task.Enabled;
        }

        /// <summary>One short English status line for the minimal UI.</summary>
        public static StatusInfo BuildStatus(
            bool installed, TaskInfo task, DiagnoseInfo diag, bool sonarProcessSeen)
        {
            bool taskExists = task != null && task.Exists;
            bool taskEnabled = taskExists && task.Enabled;

            if (diag != null && diag.EndpointNotFound)
                return new StatusInfo { Text = "Sonar not detected", Kind = StatusKind.Warning };
            if (!installed)
                return new StatusInfo { Text = "Not installed", Kind = StatusKind.Neutral };
            if (!taskExists)
                return new StatusInfo { Text = "Needs repair — press Install", Kind = StatusKind.Warning };
            if (!taskEnabled)
                return new StatusInfo { Text = "Paused", Kind = StatusKind.Warning };
            if (diag != null && diag.DiscordSessionFound && diag.DiscordMuted == false)
                return new StatusInfo { Text = "Active — applying mute…", Kind = StatusKind.Warning };
            if (diag != null && diag.DiscordSessionFound && diag.DiscordMuted == true)
                return new StatusInfo { Text = "Active — Discord muted", Kind = StatusKind.Good };
            return new StatusInfo { Text = "Active", Kind = StatusKind.Good };
        }
    }
}
