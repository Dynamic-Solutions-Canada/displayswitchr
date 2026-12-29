using System.Security.Cryptography;
using System.Text;
using HubDisplaySwitch.Models;

namespace HubDisplaySwitch.Services.HubControl;

/// <summary>
/// The two Windows scheduled tasks that turn one USB hub off and on, and the script that creates them. Stopping a
/// device needs administrator rights, so the user approves each hub once, several in one go if they like (<see cref="HubPermissions"/>); after that
/// the app only starts these tasks.
/// <para>
/// Why it is built this way:
/// <list type="bullet">
/// <item>Disabling a device (<c>pnputil /disable-device</c>) is refused for any hub with a keyboard on it. Stopping
/// it in place (<c>CM_Query_And_Remove_SubTree</c> without a restart) works, needs no reboot, uninstalls nothing, and
/// lasts until it is started again, unplugged or the PC restarts. No tool in Windows does that, so the tasks run a
/// short fixed script. When Windows refuses even that, the script forces it (<see cref="TaskBody"/>).</item>
/// <item>The tasks run as SYSTEM, not as the elevated user: an elevated process of the user's would read the user's
/// own environment variables, which any program of theirs can change. The script writes nothing to disk either.</item>
/// <item>Each task works on one hub, written into it at approval. It takes no arguments, and the user may only run,
/// read or delete it.</item>
/// <item>A USB device supplies its own name and serial number (part of its id), so neither is ever placed in a
/// script as text: both travel as base64.</item>
/// </list>
/// </para>
/// Free of Windows calls, so the portable harness can check what is generated.
/// </summary>
public static class HubTaskScripts
{
    /// <summary>The Task Scheduler folder that holds every task.</summary>
    public const string Folder = "DisplaySwitchr";

    /// <summary>
    /// What each task runs, after a line that sets <c>$id</c>, <c>$off</c> and <c>$t</c> (the name of the "turn off" task). Exits with the Configuration Manager
    /// result: 0 when done. Flags 3 are CM_REMOVE_UI_NOT_OK and CM_REMOVE_NO_RESTART. The Windows functions are
    /// declared in memory, because Add-Type would compile a file in a temporary folder.
    /// <para>
    /// Windows refuses to stop a hub (result 23) while any program has a device on it open, and many do without
    /// letting go. Then the hub is forced: its port is power-cycled (IOCTL_USB_HUB_CYCLE_PORT, 0x220444), which
    /// programs see as unplugging, and the hub is stopped as it returns, before they open anything again. Never with a
    /// drive on the hub (USBSTOR or SCSI): forcing that could lose files that are being written.
    /// </para>
    /// <para>
    /// Turning on waits for a "turn off" task that is still running, which could otherwise stop the hub right after,
    /// when the app has exited and nothing would start it again.
    /// </para>
    /// </summary>
    const string TaskBody = """
        $m=[AppDomain]::CurrentDomain.DefineDynamicAssembly((New-Object Reflection.AssemblyName 'DisplaySwitchr'),'Run').DefineDynamicModule('DisplaySwitchr').DefineType('Cfg','Public')
        function Import($n,$a,$l='cfgmgr32.dll',$r=[int]){$f=$m.DefinePInvokeMethod($n,$l,'Public,Static,PinvokeImpl','Standard',$r,[Type[]]$a,'Winapi','Unicode');$f.SetImplementationFlags('PreserveSig')}
        $u=[uint32];$o=$u.MakeByRefType();$z=[IntPtr]
        Import 'CM_Locate_DevNodeW' @($o,[string],$u)
        Import 'CM_Query_And_Remove_SubTreeW' @($u,$z,$z,$u,$u)
        Import 'CM_Setup_DevNode' @($u,$u)
        Import 'CM_Get_Parent' @($o,$u,$u)
        Import 'CM_Get_Child' @($o,$u,$u)
        Import 'CM_Get_Sibling' @($o,$u,$u)
        Import 'CM_Get_Device_IDW' @($u,[Text.StringBuilder],$u,$u)
        Import 'CM_Get_DevNode_Registry_PropertyW' @($u,$u,$z,$o,$o,$u)
        Import 'CreateFileW' @([string],$u,$u,$z,$u,$u,$z) 'kernel32.dll' $z
        Import 'DeviceIoControl' @($z,$u,[uint32[]],$u,[uint32[]],$u,$o,$z) 'kernel32.dll'
        Import 'CloseHandle' @($z) 'kernel32.dll'
        $c=$m.CreateType()
        function Find{$script:d=[uint32]0;$c::CM_Locate_DevNodeW([ref]$script:d,$id,0)}
        function Stop-Hub{$c::CM_Query_And_Remove_SubTreeW($d,0,0,0,3)}
        function Get-Id($n){$t=New-Object Text.StringBuilder 400;[void]$c::CM_Get_Device_IDW($n,$t,400,0);"$t"}
        function Test-Drive($n){
        if((Get-Id $n) -match '^(USBSTOR|SCSI)\\'){return $true}
        $k=[uint32]0
        $e=$c::CM_Get_Child([ref]$k,$n,0)
        while($e -eq 0){if(Test-Drive $k){return $true};$e=$c::CM_Get_Sibling([ref]$k,$k,0)}
        $false
        }
        function Restart-Port{
        $p=[uint32]0;$port=[uint32]0;$l=[uint32]4
        if($c::CM_Get_Parent([ref]$p,$d,0) -or $c::CM_Get_DevNode_Registry_PropertyW($d,29,0,[ref]$port,[ref]$l,0)){return $false}
        $h=$c::CreateFileW('\\?\'+(Get-Id $p).Replace('\','#')+'#{f18a0e88-c30c-11d0-8815-00a0c906bed8}',0x40000000,3,0,3,0,0)
        if([long]$h -eq -1){return $false}
        $b=[uint32[]]($port,0)
        $ok=$c::DeviceIoControl($h,0x220444,$b,8,$b,8,[ref]$l,0)
        [void]$c::CloseHandle($h)
        [bool]$ok
        }
        if(!$off){
        $s=New-Object -ComObject Schedule.Service
        $s.Connect()
        $n=$s.GetFolder('\DisplaySwitchr').GetTask($t)
        for($i=0;$i -lt 250 -and $n.GetInstances(0).Count;$i++){Start-Sleep -m 100}
        $e=Find
        if($e -eq 0){$e=$c::CM_Setup_DevNode($d,0)}
        exit $e
        }
        $e=Find
        if($e -eq 0){$e=Stop-Hub}
        if($e -eq 23 -and !(Test-Drive $d) -and (Restart-Port)){
        $w=[Diagnostics.Stopwatch]::StartNew()
        while((Find) -eq 0 -and $w.ElapsedMilliseconds -lt 1500){Start-Sleep -m 5}
        do{Start-Sleep -m 5;$e=Find;if($e -eq 0){$e=Stop-Hub}}while($e -and $w.ElapsedMilliseconds -lt 12000)
        }
        exit $e
        """;

    /// <summary>
    /// Starts the "turn on" task where the app can't: at every boot, including a Fast Startup one, which resumes
    /// Windows' saved state and could bring the hub back still off, and when the user signs out, because Windows starts
    /// no new programs for a session that is ending. Either way the hub works at the sign-in screen.
    /// </summary>
    /// <param name="userSid">Only this user's sign-out counts: somebody else's must not turn the hub on.</param>
    static string TurnOnTriggers(string userSid) =>
        "<Triggers><EventTrigger><Subscription>&lt;QueryList&gt;&lt;Query Id=\"0\" Path=\"System\"&gt;"
        + "&lt;Select Path=\"System\"&gt;*[System[Provider[@Name='Microsoft-Windows-Kernel-Boot'] and EventID=27]]&lt;/Select&gt;"
        + "&lt;Select Path=\"System\"&gt;*[System[Provider[@Name='Microsoft-Windows-Winlogon'] and EventID=7002]"
        + $" and EventData[Data[@Name='UserSid']='{userSid}']]&lt;/Select&gt;"
        + "&lt;/Query&gt;&lt;/QueryList&gt;</Subscription></EventTrigger></Triggers>";

    /// <summary>The full path of the task that turns a hub off or on, as <c>schtasks /tn</c> takes it.</summary>
    /// <param name="deviceId">The hub's PnP instance id.</param>
    /// <param name="userSid">The user the approval is for: each Windows user approves their own.</param>
    public static string TaskPath(string deviceId, string userSid, bool off) => $@"\{Folder}\{TaskName(deviceId, userSid, off)}";

    static string TaskName(string deviceId, string userSid, bool off) => $"Turn hub {(off ? "off" : "on")} {Key(deviceId, userSid)}";

    /// <summary>A short stable name for one hub and user; device ids hold characters task names can't.</summary>
    static string Key(string deviceId, string userSid)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{deviceId.ToUpperInvariant()}|{userSid}"));
        return Convert.ToHexString(hash)[..16];
    }

    /// <summary>
    /// The command line for the elevated Windows PowerShell that creates both tasks for each hub, replacing earlier
    /// ones. It exits with 0 only when all were created.
    /// </summary>
    /// <param name="hubs">The hubs; their names go into the tasks' descriptions.</param>
    /// <param name="userSid">The user who may run and delete the tasks.</param>
    public static string ApprovalArguments(IEnumerable<HubRef> hubs, string userSid) =>
        "-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand " + Encode(ApprovalScript(hubs, userSid));

    /// <summary>The script behind <see cref="ApprovalArguments"/>.</summary>
    /// <exception cref="ArgumentException"><paramref name="userSid"/> isn't a SID; it goes into the script as text.</exception>
    internal static string ApprovalScript(IEnumerable<HubRef> hubs, string userSid)
    {
        if (userSid.Length == 0 || !userSid.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
        {
            throw new ArgumentException("Not a SID", nameof(userSid));
        }

        return $$"""
            $ErrorActionPreference='Stop'
            $triggers='{{TurnOnTriggers(userSid).Replace("'", "''")}}'
            $body='{{TaskBody.Replace("'", "''")}}'
            $s=New-Object -ComObject Schedule.Service
            $s.Connect()
            $root=$s.GetFolder('\')
            try{$folder=$root.GetFolder('{{Folder}}')}catch{$folder=$root.CreateFolder('{{Folder}}')}
            function Add-Task($name,$off,$what,$triggers){
            $code="`$id=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('$id'));`$off=`$$off;`$t='$stop'`n$body"
            $code=[Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($code))
            $xml="<Task version=`"1.2`" xmlns=`"http://schemas.microsoft.com/windows/2004/02/mit/task`"><RegistrationInfo><Description>DisplaySwitchr: $what $hub</Description></RegistrationInfo>$triggers<Principals><Principal id=`"A`"><UserId>S-1-5-18</UserId></Principal></Principals><Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><ExecutionTimeLimit>PT1M</ExecutionTimeLimit><Priority>4</Priority></Settings><Actions Context=`"A`"><Exec><Command>%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe</Command><Arguments>-NoProfile -NonInteractive -EncodedCommand $code</Arguments></Exec></Actions></Task>"
            [void]$folder.RegisterTask($name,$xml,6,'S-1-5-18',$null,5,'{{Access(userSid)}}')
            }
            {{string.Join("\n", hubs.Select(h => AddTasks(h, userSid)))}}
            exit 0
            """;
    }

    /// <summary>The script's part for one hub.</summary>
    static string AddTasks(HubRef hub, string userSid) => $"""
        $id='{Base64(hub.DeviceId)}'
        $stop='{TaskName(hub.DeviceId, userSid, off: true)}'
        $hub=[Security.SecurityElement]::Escape([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{Base64(hub.Name)}')))
        Add-Task $stop 'true' 'turns off' ''
        Add-Task '{TaskName(hub.DeviceId, userSid, off: false)}' 'false' 'turns on' $triggers
        """;

    /// <summary>Who may do what: SYSTEM and administrators everything; the user read, run and delete, but not change.</summary>
    static string Access(string userSid) => $"D:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;GRGXSD;;;{userSid})";

    static string Base64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));

    /// <summary>PowerShell's <c>-EncodedCommand</c> form: base64 of UTF-16.</summary>
    static string Encode(string script) => Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
}
