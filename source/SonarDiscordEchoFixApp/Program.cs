using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SonarDiscordEchoFixApp
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => ShowError(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
                ShowError(e.ExceptionObject as Exception ?? new Exception("Unknown error"));
            Application.Run(new MainForm());
        }

        internal static void ShowError(Exception ex)
        {
            try
            {
                MessageBox.Show(
                    "Something went wrong:\r\n" + ex.Message,
                    Logic.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch { }
        }
    }

    internal sealed class MainForm : Form
    {
        // Dark minimal palette.
        private static readonly Color Bg = Color.FromArgb(17, 17, 19);        // #111113
        private static readonly Color Surface = Color.FromArgb(28, 28, 31);   // #1C1C1F
        private static readonly Color Border = Color.FromArgb(46, 46, 52);
        private static readonly Color TextMain = Color.FromArgb(242, 242, 245);
        private static readonly Color Accent = Color.FromArgb(10, 132, 255);  // #0A84FF blue
        private static readonly Color AccentHover = Color.FromArgb(64, 156, 255);
        private static readonly Color ActiveGreen = Color.FromArgb(23, 138, 76);       // #178A4C muted green
        private static readonly Color ActiveGreenHover = Color.FromArgb(28, 158, 87);  // #1C9E57
        private static readonly Color DotGreen = Color.FromArgb(34, 197, 94);          // #22C55E
        private static readonly Color Danger = Color.FromArgb(232, 180, 186);       // soft rose text
        private static readonly Color DangerFill = Color.FromArgb(74, 32, 38);     // #4A2026 dark muted red
        private static readonly Color DangerBorder = Color.FromArgb(99, 44, 52);
        private static readonly Color DangerHover = Color.FromArgb(90, 39, 46);
        private static readonly Color Amber = Color.FromArgb(251, 191, 36);
        private static readonly Color DotGray = Color.FromArgb(113, 113, 128);

        private readonly string _localAppData =
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        private string InstallDir => Logic.GetInstallDir(_localAppData);
        private string MainScriptPath => Path.Combine(InstallDir, Logic.MainScript);

        private Panel _statusDot;
        private Label _statusLabel;
        private Button _installButton, _removeButton;
        private LinkLabel _pauseLink, _checkLink, _copyLink;
        private Color _installNormal = Accent;
        private Color _installHover = AccentHover;
        private bool _busy;
        private bool _installed;
        private bool _taskEnabled;
        private string _lastDiagnoseOutput = "";

        public MainForm()
        {
            Text = Logic.DisplayName;
            ClientSize = new Size(440, 320);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI Variable Text", 10f);
            BackColor = Bg;
            ForeColor = TextMain;
            try
            {
                using (Stream iconStream = Assembly.GetExecutingAssembly()
                           .GetManifestResourceStream("AppIcon"))
                {
                    if (iconStream != null) Icon = new Icon(iconStream);
                }
            }
            catch { }

            var title = new Label
            {
                Text = Logic.DisplayName,
                Font = new Font("Segoe UI Variable Text", 20f, FontStyle.Bold),
                ForeColor = TextMain,
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(20, 30),
                Size = new Size(400, 38)
            };
            var subtitle = new Label
            {
                Text = "Discord Entire Screen echo fix for SteelSeries Sonar",
                Font = new Font("Segoe UI Variable Text", 9.5f),
                ForeColor = TextMain,
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(20, 70),
                Size = new Size(400, 22)
            };

            // Status: colored dot + one short line, centered as a group.
            _statusDot = new Panel
            {
                Size = new Size(10, 10),
                BackColor = DotGray
            };
            _statusDot.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var brush = new SolidBrush(_statusDot.BackColor))
                    e.Graphics.FillEllipse(brush, 0, 0, 9, 9);
            };
            _statusLabel = new Label
            {
                Text = "Checking…",
                Font = new Font("Segoe UI Variable Text", 10.5f),
                ForeColor = TextMain,
                AutoSize = true
            };
            var statusPanel = new Panel
            {
                Location = new Point(20, 112),
                Size = new Size(400, 26),
                BackColor = Bg
            };
            statusPanel.Controls.Add(_statusDot);
            statusPanel.Controls.Add(_statusLabel);
            statusPanel.Resize += (s, e) => CenterStatus(statusPanel);
            _statusLabel.SizeChanged += (s, e) => CenterStatus(statusPanel);

            // Remove on the LEFT, Install on the RIGHT (as requested).
            _removeButton = MakeButton("Remove", DangerFill, Danger, DangerBorder,
                new Point(36, 158), new Size(176, 56));
            _installButton = MakeButton("Install", Accent, Color.White, Accent,
                new Point(228, 158), new Size(176, 56));
            _installButton.Click += async (s, e) => await RunGuarded(InstallAsync);
            _removeButton.Click += async (s, e) => await RunGuarded(RemoveAsync);
            _installButton.MouseEnter += (s2, e) => { if (_installButton.Enabled) _installButton.BackColor = _installHover; };
            _installButton.MouseLeave += (s2, e) => _installButton.BackColor = _installNormal;
            _installButton.EnabledChanged += (s2, e) => _installButton.BackColor = _installNormal;
            AddHover(_removeButton, DangerFill, DangerHover);

            // Quiet secondary actions.
            _pauseLink = MakeLink("Pause", new Point(0, 244));
            _checkLink = MakeLink("Check status", new Point(0, 244));
            _copyLink = MakeLink("Copy details", new Point(0, 244));
            _pauseLink.Click += async (s, e) => await RunGuarded(PauseResumeAsync);
            _checkLink.Click += async (s, e) => await RunGuarded(CheckAsync);
            _copyLink.Click += (s, e) =>
            {
                if (!string.IsNullOrEmpty(_lastDiagnoseOutput))
                {
                    Clipboard.SetText(_lastDiagnoseOutput);
                    SetStatus("Details copied", DotGray);
                }
            };

            Controls.AddRange(new Control[]
            {
                title, subtitle, statusPanel,
                _removeButton, _installButton,
                _pauseLink, _checkLink, _copyLink
            });
            CenterStatus(statusPanel);
            LayoutLinks();

            // One lightweight status check on open. The full diagnose only
            // runs when the user presses "Check status"; no polling.
            Shown += async (s, e) => await RunGuarded(() => RefreshStatusAsync(runDiagnose: false));
        }

        private void CenterStatus(Panel panel)
        {
            int groupWidth = _statusDot.Width + 8 + _statusLabel.Width;
            int x = Math.Max(0, (panel.Width - groupWidth) / 2);
            _statusDot.Location = new Point(x, (panel.Height - _statusDot.Height) / 2);
            _statusLabel.Location = new Point(x + _statusDot.Width + 8,
                (panel.Height - _statusLabel.Height) / 2);
        }

        private Button MakeButton(string text, Color back, Color fore, Color border,
            Point location, Size size)
        {
            var button = new Button
            {
                Text = text,
                Location = location,
                Size = size,
                BackColor = back,
                ForeColor = fore,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI Variable Text", 13f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                UseVisualStyleBackColor = false
            };
            button.FlatAppearance.BorderColor = border;
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.MouseOverBackColor = back;
            button.FlatAppearance.MouseDownBackColor = back;
            button.Resize += (s, e) => ApplyRoundedCorners(button, 14);
            ApplyRoundedCorners(button, 14);
            return button;
        }

        private static void ApplyRoundedCorners(Control control, int radius)
        {
            var path = new GraphicsPath();
            int d = radius * 2;
            var rect = new Rectangle(0, 0, control.Width, control.Height);
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            control.Region = new Region(path);
        }

        private static void AddHover(Button button, Color normal, Color hover)
        {
            button.MouseEnter += (s, e) => { if (button.Enabled) button.BackColor = hover; };
            button.MouseLeave += (s, e) => button.BackColor = normal;
            button.EnabledChanged += (s, e) => button.BackColor = normal;
        }

        private LinkLabel MakeLink(string text, Point location)
        {
            return new LinkLabel
            {
                Text = text,
                Location = location,
                AutoSize = true,
                Font = new Font("Segoe UI Variable Text", 10.5f, FontStyle.Bold),
                LinkColor = TextMain,
                ActiveLinkColor = Color.White,
                VisitedLinkColor = TextMain,
                LinkBehavior = LinkBehavior.HoverUnderline,
                BackColor = Bg
            };
        }

        private void LayoutLinks()
        {
            const int gap = 36;
            int total = _pauseLink.Width + _checkLink.Width + _copyLink.Width + gap * 2;
            int x = Math.Max(0, (ClientSize.Width - total) / 2);
            _pauseLink.Location = new Point(x, 244);
            _checkLink.Location = new Point(x + _pauseLink.Width + gap, 244);
            _copyLink.Location = new Point(x + _pauseLink.Width + _checkLink.Width + gap * 2, 244);
        }

        // Blue normally; muted green while the fix is Active.
        private void SetInstallButtonActive(bool active)
        {
            _installNormal = active ? ActiveGreen : Accent;
            _installHover = active ? ActiveGreenHover : AccentHover;
            _installButton.BackColor = _installNormal;
            _installButton.FlatAppearance.BorderColor = _installNormal;
            _installButton.FlatAppearance.MouseOverBackColor = _installHover;
            _installButton.FlatAppearance.MouseDownBackColor = _installNormal;
        }

        private void SetStatus(string text, Color dot)
        {
            _statusLabel.Text = text;
            _statusDot.BackColor = dot;
            _statusDot.Invalidate();
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            _installButton.Enabled = !busy;
            _removeButton.Enabled = !busy && _installed;
            _pauseLink.Enabled = !busy && _installed;
            _checkLink.Enabled = !busy;
            _copyLink.Enabled = !busy && !string.IsNullOrEmpty(_lastDiagnoseOutput);
            // No wait cursor: the window stays responsive and the status
            // line + disabled buttons already show work is in progress.
            Cursor = Cursors.Default;
        }

        private async Task RunGuarded(Func<Task> action)
        {
            if (_busy) return;
            SetBusy(true);
            try { await action(); }
            catch (Exception ex)
            {
                SetStatus("Something went wrong", Danger);
                Program.ShowError(ex);
            }
            finally { SetBusy(false); }
        }

        // ---------- process helpers (hidden, no console flash) ----------

        private sealed class ProcResult
        {
            public int ExitCode;
            public string Output = "";
        }

        private static async Task<ProcResult> RunHiddenAsync(string fileName, string arguments, int timeoutMs = 60000)
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            using (var p = Process.Start(psi))
            using (var cts = new CancellationTokenSource(timeoutMs))
            {
                // Read both streams concurrently and enforce the timeout
                // while waiting (the old sequential ReadToEnd blocked past
                // the timeout and could stall on a full pipe).
                Task<string> stdoutTask = p.StandardOutput.ReadToEndAsync();
                Task<string> stderrTask = p.StandardError.ReadToEndAsync();
                try
                {
                    await p.WaitForExitAsync(cts.Token);
                }
                catch (OperationCanceledException)
                {
                    try { p.Kill(entireProcessTree: true); } catch { }
                    throw new TimeoutException(fileName + " did not finish in time.");
                }
                string stdout = await stdoutTask;
                string stderr = await stderrTask;
                return new ProcResult
                {
                    ExitCode = p.ExitCode,
                    Output = (stdout + (string.IsNullOrWhiteSpace(stderr) ? "" : "\r\n" + stderr)).Trim()
                };
            }
        }

        private static Task<ProcResult> RunPowerShellAsync(string command, int timeoutMs = 60000)
        {
            // -EncodedCommand avoids all quoting problems; window stays hidden.
            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(command));
            return RunHiddenAsync("powershell.exe",
                "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -EncodedCommand " + encoded,
                timeoutMs);
        }

        private Task<ProcResult> RunScriptAsync(string scriptPath, string switches, int timeoutMs = 60000)
        {
            return RunHiddenAsync("powershell.exe",
                "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + scriptPath + "\" " + switches,
                timeoutMs);
        }

        // ---------- embedded scripts ----------

        private static byte[] ReadResource(string fileName)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream stream = asm.GetManifestResourceStream("Scripts." + fileName))
            {
                if (stream == null)
                    throw new InvalidOperationException("Embedded script missing: " + fileName);
                using (var ms = new MemoryStream())
                {
                    stream.CopyTo(ms);
                    return ms.ToArray();
                }
            }
        }

        private void WriteScriptsToInstallDir()
        {
            Directory.CreateDirectory(InstallDir);
            foreach (string file in Logic.ScriptFiles)
                File.WriteAllBytes(Path.Combine(InstallDir, file), ReadResource(file));
        }

        private bool IsInstalled() => File.Exists(MainScriptPath);

        // ---------- status / check ----------

        private async Task<Logic.TaskInfo> GetTaskInfoAsync()
        {
            ProcResult r = await RunPowerShellAsync(Logic.BuildTaskStatusCommand(), 30000);
            return Logic.ParseTaskStatus(r.Output);
        }

        private async Task<string> RunDiagnoseScriptAsync()
        {
            string script = MainScriptPath;
            if (!File.Exists(script))
            {
                string tempDir = Path.Combine(Path.GetTempPath(), "SonarDiscordEchoFix-diagnose");
                Directory.CreateDirectory(tempDir);
                script = Path.Combine(tempDir, Logic.MainScript);
                File.WriteAllBytes(script, ReadResource(Logic.MainScript));
            }
            ProcResult r = await RunScriptAsync(script, "-Diagnose", 90000);
            if (string.IsNullOrWhiteSpace(r.Output))
                throw new InvalidOperationException(
                    "Check returned no output (exit code " + r.ExitCode + ").");
            _lastDiagnoseOutput = r.Output;
            return r.Output;
        }

        private void ApplyStatus(Logic.TaskInfo task, Logic.DiagnoseInfo diag)
        {
            _installed = IsInstalled();
            _taskEnabled = task != null && task.Exists && task.Enabled;
            _pauseLink.Text = _taskEnabled ? "Pause" : "Resume";
            Logic.StatusInfo status = Logic.BuildStatus(_installed, task, diag, sonarProcessSeen: false);
            SetInstallButtonActive(Logic.IsFixActive(_installed, task));
            LayoutLinks();
            Color dot = status.Kind == Logic.StatusKind.Good ? DotGreen
                : status.Kind == Logic.StatusKind.Warning ? Amber
                : DotGray;
            SetStatus(status.Text, dot);
        }

        private async Task RefreshStatusAsync(bool runDiagnose)
        {
            if (!runDiagnose)
            {
                ApplyStatus(await GetTaskInfoAsync(), null);
                return;
            }
            // Full check: task query and diagnose run in parallel.
            Task<Logic.TaskInfo> taskTask = GetTaskInfoAsync();
            Task<string> diagTask = RunDiagnoseScriptAsync();
            Logic.TaskInfo task = await taskTask;
            Logic.DiagnoseInfo diag = null;
            try { diag = Logic.ParseDiagnoseOutput(await diagTask); }
            catch { diag = null; }
            ApplyStatus(task, diag);
        }

        private async Task CheckAsync()
        {
            SetStatus("Checking…", DotGray);
            Task<Logic.TaskInfo> taskTask = GetTaskInfoAsync();
            Task<string> diagTask = RunDiagnoseScriptAsync();
            Logic.TaskInfo task = await taskTask;
            Logic.DiagnoseInfo diag = Logic.ParseDiagnoseOutput(await diagTask);
            ApplyStatus(task, diag);
            if (diag.EndpointNotFound)
            {
                MessageBox.Show(
                    "Sonar Microphone device not found.\r\n" +
                    "Start SteelSeries GG, make sure Sonar is enabled, then check again.",
                    Logic.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // ---------- install / remove / pause ----------

        private async Task InstallAsync()
        {
            SetStatus("Installing…", DotGray);
            _installButton.Text = "Installing…";
            try
            {
                // Write the scripts off the UI thread. If a previous copy
                // has a file locked, stop it first and retry once.
                try
                {
                    await Task.Run(() => WriteScriptsToInstallDir());
                }
                catch (IOException)
                {
                    await RunPowerShellAsync(
                        "Stop-ScheduledTask -TaskName '" + Logic.TaskName + "' -ErrorAction SilentlyContinue;" +
                        Logic.BuildKillScriptCommand(), 30000);
                    await Task.Run(() => WriteScriptsToInstallDir());
                }

                // One PowerShell launch: stop previous copy, kill strays,
                // register the logon task, start it. No artificial delays,
                // no diagnose re-check afterwards — the status line is set
                // from this action's own result.
                ProcResult r = await RunPowerShellAsync(
                    Logic.BuildInstallCommand(MainScriptPath, Environment.UserName), 60000);
                if (r.ExitCode != 0 || r.Output.IndexOf("REGISTERED", StringComparison.Ordinal) < 0)
                    throw new InvalidOperationException(
                        "Could not register the scheduled task.\r\n" + r.Output);

                ApplyStatus(Logic.ActiveTask(), null);
            }
            finally
            {
                _installButton.Text = "Install";
            }
            MessageBox.Show(
                "Installed.\r\nThe fix is running now and will start at every logon. " +
                "You can close this app.",
                Logic.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private async Task RemoveAsync()
        {
            DialogResult answer = MessageBox.Show(
                "Remove the fix?\r\n" +
                "This stops it, deletes its scheduled task and files, and unmutes Discord. " +
                "The app itself stays.",
                "Remove", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;

            SetStatus("Removing…", DotGray);
            _removeButton.Text = "Removing…";
            try
            {
                // 1) Unmute first, while the script still exists.
                if (File.Exists(MainScriptPath))
                {
                    try { await RunScriptAsync(MainScriptPath, "-UnmuteOnce", 30000); } catch { }
                }
                // 2) Stop + unregister the task, kill background copies.
                await RunPowerShellAsync(
                    "Stop-ScheduledTask -TaskName '" + Logic.TaskName + "' -ErrorAction SilentlyContinue;" +
                    "Unregister-ScheduledTask -TaskName '" + Logic.TaskName + "' -Confirm:$false -ErrorAction SilentlyContinue;" +
                    Logic.BuildKillScriptCommand(), 30000);
                // 3) Delete only our own install folder (guarded; never the exe/Downloads).
                if (Directory.Exists(InstallDir))
                {
                    if (!Logic.IsSafeInstallDir(InstallDir, _localAppData))
                        throw new InvalidOperationException("Unsafe delete path refused.");
                    string dir = InstallDir;
                    await Task.Run(() => Directory.Delete(dir, recursive: true));
                }

                // Status from this action's result; no re-check pass.
                ApplyStatus(Logic.MissingTask(), null);
            }
            finally
            {
                _removeButton.Text = "Remove";
            }
            MessageBox.Show(
                "Removed.\r\nIf Discord still shows muted on the Sonar Microphone " +
                "device in Volume Mixer, unmute it once while sharing.",
                Logic.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private async Task PauseResumeAsync()
        {
            Logic.TaskInfo task = await GetTaskInfoAsync();
            if (!task.Exists || !IsInstalled())
            {
                MessageBox.Show(
                    "Not installed yet — press Install first.",
                    Logic.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (task.Enabled)
            {
                // Pause: stop + disable + unmute (matches Disable.ps1).
                SetStatus("Pausing…", DotGray);
                await RunPowerShellAsync(
                    "Stop-ScheduledTask -TaskName '" + Logic.TaskName + "' -ErrorAction SilentlyContinue;" +
                    "Disable-ScheduledTask -TaskName '" + Logic.TaskName + "' -ErrorAction SilentlyContinue | Out-Null;" +
                    Logic.BuildKillScriptCommand(), 30000);
                if (File.Exists(MainScriptPath))
                {
                    try { await RunScriptAsync(MainScriptPath, "-UnmuteOnce", 30000); } catch { }
                }
                ApplyStatus(Logic.PausedTask(), null);
            }
            else
            {
                SetStatus("Resuming…", DotGray);
                ProcResult r = await RunPowerShellAsync(
                    "$ErrorActionPreference='Stop';" +
                    "Enable-ScheduledTask -TaskName '" + Logic.TaskName + "' | Out-Null;" +
                    "Start-ScheduledTask -TaskName '" + Logic.TaskName + "';" +
                    "Write-Output 'RESUMED'", 30000);
                if (r.ExitCode != 0 || r.Output.IndexOf("RESUMED", StringComparison.Ordinal) < 0)
                    throw new InvalidOperationException(
                        "Could not start the scheduled task.\r\n" + r.Output);
                ApplyStatus(Logic.ActiveTask(), null);
            }
        }
    }
}
