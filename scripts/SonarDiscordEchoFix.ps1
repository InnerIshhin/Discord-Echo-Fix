<#
.SYNOPSIS
  SonarDiscordEchoFix - system-level fix for Discord Entire Screen echo with SteelSeries Sonar.

.DESCRIPTION
  When Discord shares the entire screen, it opens an extra audio session on the
  SteelSeries Sonar "Microphone" *playback/render* endpoint. That session carries
  your microphone into the stream a second time, so viewers hear you twice.

  EarTrumpet / Volume Mixer can mute that session, but the mute resets after a
  restart. This script runs hidden in the background (started by Windows Task
  Scheduler at logon) and re-applies exactly that one mute whenever the session
  appears:

    - Only Discord / DiscordPTB / DiscordCanary sessions
    - Only on the render endpoint whose name contains "Sonar" and "Microphone"
    - Never touches Sonar Chat / Game / Media / Aux, so you still hear your
      friends and the game, and never touches the microphone capture device,
      so your normal voice chat is unchanged.

  No external programs, no tray icon, no network, no telemetry.
  Remove it any time with Uninstall.cmd.

.PARAMETER Once
  Apply the mute once and exit (used for testing).

.PARAMETER UnmuteOnce
  Remove the mute once and exit (used by the uninstaller).

.PARAMETER Diagnose
  List the matching endpoint and Discord sessions found, change nothing.
#>
param(
    [switch]$Once,
    [switch]$UnmuteOnce,
    [switch]$Diagnose
)

$ErrorActionPreference = 'Stop'
$LogFile = Join-Path $PSScriptRoot 'SonarDiscordEchoFix.log'

function Write-Log([string]$Message) {
    try {
        $line = '{0}  {1}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Message
        Add-Content -LiteralPath $LogFile -Value $line -Encoding UTF8
        # Keep the log small: trim to the last 200 lines when it grows past ~64 KB.
        $item = Get-Item -LiteralPath $LogFile -ErrorAction SilentlyContinue
        if ($item -and $item.Length -gt 65536) {
            $tail = Get-Content -LiteralPath $LogFile -Tail 200
            Set-Content -LiteralPath $LogFile -Value $tail -Encoding UTF8
        }
    } catch { }
}

$CSharp = @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SonarDiscordEchoFix
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    public class MMDeviceEnumeratorComObject { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
            [MarshalAs(UnmanagedType.IUnknown)] out object interfacePointer);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PropertyKey
    {
        public Guid FormatId;
        public int PropertyId;
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct PropVariant
    {
        [FieldOffset(0)] public ushort VarType;
        [FieldOffset(8)] public IntPtr PointerValue;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
        [PreserveSig] int Commit();
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioSessionManager2
    {
        // IAudioSessionManager
        [PreserveSig] int GetAudioSessionControl(ref Guid sessionGuid, int streamFlags, out IntPtr sessionControl);
        [PreserveSig] int GetSimpleAudioVolume(ref Guid sessionGuid, int streamFlags, out IntPtr audioVolume);
        // IAudioSessionManager2
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessionEnum);
        [PreserveSig] int RegisterSessionNotification(IntPtr sessionNotification);
        [PreserveSig] int UnregisterSessionNotification(IntPtr sessionNotification);
        [PreserveSig] int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionId, IntPtr duckNotification);
        [PreserveSig] int UnregisterDuckNotification(IntPtr duckNotification);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, out IAudioSessionControl session);
    }

    [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioSessionControl
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string displayName);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string displayName, ref Guid eventContext);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string iconPath);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string iconPath, ref Guid eventContext);
        [PreserveSig] int GetGroupingParam(out Guid groupingId);
        [PreserveSig] int SetGroupingParam(ref Guid groupingId, ref Guid eventContext);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr client);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr client);
    }

    // NOTE: no C# interface inheritance here. COM interop vtable layout for
    // inherited interfaces is unreliable (it caused an AccessViolation in
    // GetProcessId), so the IAudioSessionControl methods are repeated in
    // vtable order, exactly as NAudio declares this interface.
    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string displayName);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string displayName, ref Guid eventContext);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string iconPath);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string iconPath, ref Guid eventContext);
        [PreserveSig] int GetGroupingParam(out Guid groupingId);
        [PreserveSig] int SetGroupingParam(ref Guid groupingId, ref Guid eventContext);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr client);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr client);
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string sessionId);
        [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string sessionInstanceId);
        [PreserveSig] int GetProcessId(out uint processId);
        [PreserveSig] int IsSystemSoundsSession();
        [PreserveSig] int SetDuckingPreference(bool optOut);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid eventContext);
        [PreserveSig] int GetMasterVolume(out float level);
        [PreserveSig] int SetMute(bool mute, ref Guid eventContext);
        [PreserveSig] int GetMute(out bool mute);
    }

    public static class Fixer
    {
        private const int ERender = 0;            // playback endpoints only
        private const int DeviceStateActive = 1;
        private const int DeviceStateAll = 0xF; // ACTIVE|DISABLED|NOTPRESENT|UNPLUGGED
        private const int ClsCtxAll = 23;
        private const int StgmRead = 0;
        private static readonly Guid IidAudioSessionManager2 =
            new Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
        private static readonly HashSet<string> DiscordNames =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "Discord", "DiscordPTB", "DiscordCanary", "DiscordDevelopment" };

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PropVariant variant);

        private static void Release(object comObject)
        {
            if (comObject != null && Marshal.IsComObject(comObject))
            {
                try { Marshal.FinalReleaseComObject(comObject); } catch { }
            }
        }

        private static string GetPropertyString(IPropertyStore store, string formatId, int propertyId)
        {
            try
            {
                var key = new PropertyKey { FormatId = new Guid(formatId), PropertyId = propertyId };
                PropVariant value;
                if (store.GetValue(ref key, out value) != 0)
                    return null;
                try
                {
                    // VT_LPWSTR = 31
                    if (value.VarType == 31 && value.PointerValue != IntPtr.Zero)
                        return Marshal.PtrToStringUni(value.PointerValue);
                    return null;
                }
                finally { PropVariantClear(ref value); }
            }
            catch { return null; }
        }

        // All names Windows knows for this endpoint, joined for matching/reporting.
        private static string GetDeviceNames(IMMDevice device)
        {
            IPropertyStore store = null;
            try
            {
                if (device.OpenPropertyStore(StgmRead, out store) != 0 || store == null)
                    return null;
                var parts = new List<string>();
                // PKEY_Device_FriendlyName, PKEY_Device_DeviceDesc,
                // PKEY_DeviceInterface_FriendlyName
                string friendly = GetPropertyString(store, "A45C254E-DF1C-4A82-8020-67D146A850E0", 14);
                string desc     = GetPropertyString(store, "A45C254E-DF1C-4A82-8020-67D146A850E0", 2);
                string iface    = GetPropertyString(store, "026E516E-B814-414B-83CD-856D6FEF4822", 2);
                if (!string.IsNullOrEmpty(friendly)) parts.Add(friendly);
                if (!string.IsNullOrEmpty(desc) && !parts.Contains(desc)) parts.Add(desc);
                if (!string.IsNullOrEmpty(iface) && !parts.Contains(iface)) parts.Add(iface);
                return parts.Count == 0 ? null : string.Join(" | ", parts.ToArray());
            }
            catch { return null; }
            finally { Release(store); }
        }

        private static string GetFriendlyName(IMMDevice device)
        {
            return GetDeviceNames(device);
        }

        private static bool IsSonarMicrophoneEndpoint(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.IndexOf("Sonar", StringComparison.OrdinalIgnoreCase) >= 0
                && name.IndexOf("Microphone", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsDiscordSession(IAudioSessionControl2 session)
        {
            uint pid;
            if (session.GetProcessId(out pid) == 0 && pid != 0)
            {
                try
                {
                    using (Process process = Process.GetProcessById((int)pid))
                    {
                        if (DiscordNames.Contains(process.ProcessName))
                            return true;
                    }
                }
                catch { /* process may have exited; fall through to identifier */ }
            }
            string identifier;
            if (session.GetSessionIdentifier(out identifier) == 0 && identifier != null)
            {
                foreach (string name in DiscordNames)
                {
                    if (identifier.IndexOf(name + ".exe", StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }
            return false;
        }


        /// <summary>Lists every render/capture endpoint Windows reports.</summary>
        public static string DiagnoseAll()
        {
            var lines = new List<string>();
            IMMDeviceEnumerator enumerator = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                for (int flow = 0; flow <= 1; flow++)
                {
                    lines.Add(flow == 0 ? "--- Playback (render) endpoints ---"
                                        : "--- Recording (capture) endpoints ---");
                    IMMDeviceCollection devices = null;
                    try
                    {
                        int hr = enumerator.EnumAudioEndpoints(flow, DeviceStateAll, out devices);
                        if (hr != 0 || devices == null)
                        {
                            lines.Add("ERROR: EnumAudioEndpoints hr=0x" + hr.ToString("X8"));
                            continue;
                        }
                        int count;
                        devices.GetCount(out count);
                        for (int i = 0; i < count; i++)
                        {
                            IMMDevice device = null;
                            try
                            {
                                if (devices.Item(i, out device) != 0 || device == null)
                                    continue;
                                int state;
                                device.GetState(out state);
                                string id;
                                device.GetId(out id);
                                lines.Add("state=" + state + "  " + GetDeviceNames(device));
                                lines.Add("    id=" + id);
                            }
                            finally { Release(device); }
                        }
                    }
                    finally { Release(devices); }
                }
                return string.Join(Environment.NewLine, lines.ToArray());
            }
            catch (Exception ex)
            {
                return "ERROR: " + ex.GetType().Name + ": " + ex.Message;
            }
            finally { Release(enumerator); }
        }

        /// <summary>
        /// Applies (or removes, when mute=false) the Discord mute on the Sonar
        /// Microphone render endpoint. Returns a human-readable report.
        /// When diagnose=true nothing is changed.
        /// </summary>
        public static string Apply(bool mute, bool diagnose, string endpointId)
        {
            var report = new List<string>();
            IMMDeviceEnumerator enumerator = null;
            IMMDeviceCollection devices = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
                int hr = enumerator.EnumAudioEndpoints(ERender, DeviceStateAll, out devices);
                if (hr != 0 || devices == null)
                    return "ERROR: EnumAudioEndpoints failed, hr=0x" + hr.ToString("X8");

                int deviceCount;
                devices.GetCount(out deviceCount);
                bool foundEndpoint = false;

                for (int i = 0; i < deviceCount; i++)
                {
                    IMMDevice device = null;
                    try
                    {
                        if (devices.Item(i, out device) != 0 || device == null)
                            continue;
                        string name = GetFriendlyName(device);
                        string deviceId;
                        device.GetId(out deviceId);
                        bool matches = !string.IsNullOrEmpty(endpointId)
                            ? (deviceId != null && deviceId.IndexOf(endpointId, StringComparison.OrdinalIgnoreCase) >= 0)
                            : IsSonarMicrophoneEndpoint(name);
                        if (!matches)
                            continue;
                        foundEndpoint = true;
                        report.Add("Endpoint: " + name + "  id=" + deviceId);

                        object managerObject = null;
                        IAudioSessionManager2 manager = null;
                        IAudioSessionEnumerator sessions = null;
                        try
                        {
                            Guid iid = IidAudioSessionManager2;
                            hr = device.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out managerObject);
                            if (hr != 0 || managerObject == null)
                            {
                                report.Add("ERROR: Activate failed, hr=0x" + hr.ToString("X8"));
                                continue;
                            }
                            manager = (IAudioSessionManager2)managerObject;
                            if (manager.GetSessionEnumerator(out sessions) != 0 || sessions == null)
                            {
                                report.Add("ERROR: GetSessionEnumerator failed");
                                continue;
                            }

                            int sessionCount;
                            sessions.GetCount(out sessionCount);
                            bool foundDiscord = false;
                            for (int s = 0; s < sessionCount; s++)
                            {
                                IAudioSessionControl control = null;
                                try
                                {
                                    if (sessions.GetSession(s, out control) != 0 || control == null)
                                        continue;
                                    var control2 = control as IAudioSessionControl2;
                                    if (control2 == null || !IsDiscordSession(control2))
                                        continue;
                                    foundDiscord = true;

                                    var volume = control as ISimpleAudioVolume;
                                    if (volume == null)
                                    {
                                        report.Add("Discord session found but ISimpleAudioVolume unavailable");
                                        continue;
                                    }
                                    bool currentlyMuted;
                                    volume.GetMute(out currentlyMuted);
                                    if (diagnose)
                                    {
                                        report.Add("Discord session: muted=" + currentlyMuted);
                                    }
                                    else if (currentlyMuted != mute)
                                    {
                                        Guid context = Guid.Empty;
                                        hr = volume.SetMute(mute, ref context);
                                        bool after;
                                        volume.GetMute(out after);
                                        report.Add("Discord session: muted " + currentlyMuted +
                                                   " -> " + after + " (hr=0x" + hr.ToString("X8") + ")");
                                    }
                                    else
                                    {
                                        report.Add("Discord session: already muted=" + currentlyMuted);
                                    }
                                }
                                finally { Release(control); }
                            }
                            if (!foundDiscord)
                                report.Add("No Discord session on this endpoint yet (normal until you share).");
                        }
                        finally
                        {
                            Release(sessions);
                            Release(managerObject);
                        }
                    }
                    finally { Release(device); }
                }

                if (!foundEndpoint)
                    report.Add("Sonar Microphone playback endpoint not found. Is SteelSeries GG / Sonar running?");
                return string.Join(Environment.NewLine, report.ToArray());
            }
            catch (Exception ex)
            {
                return "ERROR: " + ex.GetType().Name + ": " + ex.Message;
            }
            finally
            {
                Release(devices);
                Release(enumerator);
            }
        }
    }
}
'@

if (-not ('SonarDiscordEchoFix.Fixer' -as [type])) {
    Add-Type -TypeDefinition $CSharp -Language CSharp
}


function Get-TargetEndpointId {
    try {
        $device = Get-PnpDevice -Class AudioEndpoint -ErrorAction SilentlyContinue |
            Where-Object {
                $_.FriendlyName -match 'Sonar' -and
                $_.FriendlyName -match 'Microphone' -and
                $_.InstanceId -match '0\.0\.0\.'
            } | Select-Object -First 1
        if ($device -and $device.InstanceId -match '\{[0-9a-fA-F-]{36}\}') {
            return $Matches[0]
        }
    } catch { }
    return ''
}

if ($Diagnose) {
    [SonarDiscordEchoFix.Fixer]::DiagnoseAll()
    ''
    '--- PnP AudioEndpoint devices (Sonar) ---'
    Get-PnpDevice -Class AudioEndpoint -ErrorAction SilentlyContinue |
        Where-Object { $_.FriendlyName -match 'Sonar' } |
        ForEach-Object { '{0}  [{1}]  {2}' -f $_.Status, $_.FriendlyName, $_.InstanceId }
    ''
    $targetId = Get-TargetEndpointId
    "Target Sonar Microphone render endpoint id: $targetId"
    ''
    '--- Targeted check ---'
    [SonarDiscordEchoFix.Fixer]::Apply($true, $true, $targetId)
    exit 0
}

if ($Once) {
    $result = [SonarDiscordEchoFix.Fixer]::Apply($true, $false, (Get-TargetEndpointId))
    Write-Log $result
    $result
    exit 0
}

if ($UnmuteOnce) {
    $result = [SonarDiscordEchoFix.Fixer]::Apply($false, $false, (Get-TargetEndpointId))
    Write-Log ("Unmute: " + $result)
    $result
    exit 0
}

# --- Background mode: single instance, re-apply the mute whenever needed. ---
$mutex = New-Object System.Threading.Mutex($false, 'Local\SonarDiscordEchoFix')
$acquired = $false
try { $acquired = $mutex.WaitOne(0) }
catch [System.Threading.AbandonedMutexException] { $acquired = $true }
if (-not $acquired) {
    # Another copy is already running; nothing to do.
    exit 0
}

Write-Log 'Started (background mode).'
$lastReport = ''
$targetId = Get-TargetEndpointId
$tick = 0
try {
    while ($true) {
        try {
            $tick++
            if ($tick % 6 -eq 0 -or -not $targetId) { $targetId = Get-TargetEndpointId }
            $result = [SonarDiscordEchoFix.Fixer]::Apply($true, $false, $targetId)
            # Log only when something changed, to keep the log readable.
            if ($result -ne $lastReport) {
                Write-Log $result
                $lastReport = $result
            }
        } catch {
            Write-Log ("Loop error: " + $_.Exception.Message)
        }
        Start-Sleep -Seconds 5
    }
} finally {
    $mutex.ReleaseMutex()
    $mutex.Dispose()
}
