using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using HubDisplaySwitch.Classes.Settings;
using HubDisplaySwitch.Models;
using HubDisplaySwitch.Services.Demo;

namespace HubDisplaySwitch.Services.HubControl;

public enum HubPermissionResult { Granted, Declined, Failed }

/// <summary>
/// The one-time administrator approval that lets the app turn a hub off and on: asking for it, checking it is there,
/// and giving it up. An approval is a pair of scheduled tasks (<see cref="HubTaskScripts"/>), kept by Windows for
/// this user and this exact hub and port.
/// </summary>
public static class HubPermissions
{
    private static readonly NLog.Logger Logger = NLog.LogManager.GetCurrentClassLogger();

    /// <summary>ShellExecute's error when the user answers No to the administrator prompt.</summary>
    const int ErrorCancelled = 1223;

    /// <summary>
    /// How long giving up an approval waits for the hub to come back on first. One that is just being forced off takes
    /// the longest.
    /// </summary>
    static readonly TimeSpan BackOnWait = TimeSpan.FromSeconds(30);

    static string UserSid => WindowsIdentity.GetCurrent().User?.Value ?? "";

    /// <summary>True when both of the hub's tasks exist. Starts processes, so never call it on the UI thread's hot path.</summary>
    public static async Task<bool> IsGrantedAsync(string deviceId)
    {
        if (DemoHardware.On)
        {
            return true;
        }

        foreach (bool off in new[] { true, false })
        {
            if (await RunSchtasksAsync("/query", "/tn", HubTaskScripts.TaskPath(deviceId, UserSid, off)) != 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Ask Windows for the approval of all these hubs at once: one administrator prompt, for Windows PowerShell, which
    /// creates each hub's two tasks. The caller explains first why the prompt is about to appear.
    /// </summary>
    public static async Task<HubPermissionResult> RequestAsync(IReadOnlyCollection<HubRef> hubs)
    {
        string ids = string.Join(", ", hubs.Select(h => h.DeviceId));
        if (DemoHardware.On)
        {
            return HubPermissionResult.Granted;
        }

        try
        {
            var start = new ProcessStartInfo(SystemTool(@"WindowsPowerShell\v1.0\powershell.exe"))
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
                Arguments = HubTaskScripts.ApprovalArguments(hubs, UserSid),
            };

            // ShellExecute returns only once the prompt is answered, so it must not run on the UI thread.
            using var process = await Task.Run(() => Process.Start(start));
            if (process == null)
            {
                return HubPermissionResult.Failed;
            }

            await process.WaitForExitAsync();
            bool granted = process.ExitCode == 0;
            foreach (var hub in hubs)
            {
                granted = granted && await IsGrantedAsync(hub.DeviceId);
            }

            Logger.Info("Permission to turn off {Hubs}: {Result} (exit code {Code})", ids, granted ? "granted" : "failed", process.ExitCode);
            return granted ? HubPermissionResult.Granted : HubPermissionResult.Failed;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            Logger.Info("Permission to turn off {Hubs} was declined", ids);
            return HubPermissionResult.Declined;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Couldn't ask for permission to turn off {Hubs}", ids);
            return HubPermissionResult.Failed;
        }
    }

    /// <summary>
    /// Give up the approvals of hubs that no setup turns off any more, after they were taken off a setup, or their
    /// setup was deleted or reset. Needs no administrator prompt. A hub that is still off keeps its tasks, because the
    /// "turn on" one is what brings it back.
    /// </summary>
    /// <param name="hubs">The hubs that were removed; ones another setup still lists are skipped.</param>
    /// <param name="isTurningOff">Tells whether a hub, by its device id, can still go off (<see cref="SwitchEngine.IsTurningOff"/>).</param>
    public static async Task ReleaseUnusedAsync(IEnumerable<HubRef> hubs, Func<string, bool> isTurningOff)
    {
        if (DemoHardware.On)
        {
            return;
        }

        foreach (string id in hubs.Select(h => h.DeviceId).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
        {
            if (IsInUse(id))
            {
                continue;
            }

            if (!await WaitUntilBackOnAsync(id, isTurningOff))
            {
                Logger.Warn("{Hub} is still off; keeping its tasks so it can be turned on", id);
                continue;
            }

            // It can have been added again during the wait.
            if (IsInUse(id))
            {
                continue;
            }

            foreach (bool off in new[] { true, false })
            {
                await RunSchtasksAsync("/delete", "/f", "/tn", HubTaskScripts.TaskPath(id, UserSid, off));
            }

            Logger.Info("Removed the permission to turn off {Hub}", id);
        }
    }

    static bool IsInUse(string deviceId) =>
        SettingsManager.Current.Setups
            .SelectMany(s => s.ControlledHubs)
            .Any(h => h.DeviceId.Equals(deviceId, StringComparison.OrdinalIgnoreCase));

    /// <summary>Start one of a hub's tasks. Returns without waiting for the hub; false when the task can't be started.</summary>
    internal static async Task<bool> StartTaskAsync(string deviceId, bool off) =>
        await RunSchtasksAsync("/run", "/tn", HubTaskScripts.TaskPath(deviceId, UserSid, off)).ConfigureAwait(false) == 0;

    static async Task<bool> WaitUntilBackOnAsync(string deviceId, Func<string, bool> isTurningOff)
    {
        var deadline = DateTime.UtcNow + BackOnWait;
        while (isTurningOff(deviceId) || HubSwitch.State(deviceId) is HubState.Off or HubState.Changing)
        {
            if (DateTime.UtcNow >= deadline)
            {
                return false;
            }

            await Task.Delay(200);
        }

        return true;
    }

    /// <summary>Runs Windows' schtasks with no window and returns its exit code, or -1 when it can't run.</summary>
    static async Task<int> RunSchtasksAsync(params string[] arguments)
    {
        try
        {
            var start = new ProcessStartInfo(SystemTool("schtasks.exe")) { UseShellExecute = false, CreateNoWindow = true };
            foreach (string argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }

            using var process = await Task.Run(() => Process.Start(start)).ConfigureAwait(false);
            if (process == null)
            {
                return -1;
            }

            await process.WaitForExitAsync().ConfigureAwait(false);
            return process.ExitCode;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "schtasks {Action} failed", arguments[0]);
            return -1;
        }
    }

    /// <summary>A program in System32 by its full path, so nothing else on the search path can stand in for it.</summary>
    static string SystemTool(string relativePath) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), relativePath);
}
