using System.Runtime.InteropServices;
using System.Text;

namespace HubDisplaySwitch.Services;

/// <summary>
/// Reads Windows' device tree (cfgmgr32): who is plugged into what, whether a device works, and its properties.
/// Needs no rights, and each call takes microseconds. Never called in a capture demo; the callers check.
/// </summary>
internal static class PnpDevices
{
    const int Success = 0;
    const int BufferTooSmall = 0x1A;             // CR_BUFFER_SMALL
    const int NoSuchValue = 0x25;                // CR_NO_SUCH_VALUE: nothing matches the filter
    const int MaxIdLength = 201;                 // MAX_DEVICE_ID_LEN + 1
    const uint FilterEnumerator = 0x1;           // CM_GETIDLIST_FILTER_ENUMERATOR
    const uint FilterPresent = 0x100;            // CM_GETIDLIST_FILTER_PRESENT
    const uint FilterClass = 0x200;              // CM_GETIDLIST_FILTER_CLASS

    /// <summary>A device property (DEVPROPKEY).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct Property(string format, uint id)
    {
        readonly Guid _format = new(format);
        readonly uint _id = id;
    }

    const string DeviceProperties = "a45c254e-df1c-4efd-8020-67d146a850e0";
    internal static readonly Property Description = new(DeviceProperties, 2);
    internal static readonly Property HardwareIds = new(DeviceProperties, 3);
    internal static readonly Property CompatibleIds = new(DeviceProperties, 4);
    internal static readonly Property ClassId = new(DeviceProperties, 10);
    internal static readonly Property FriendlyName = new(DeviceProperties, 14);

    /// <summary>The name the device itself reports, such as "Keychron Receiver". Written by its maker: untrusted text.</summary>
    internal static readonly Property ReportedName = new("540b947e-8b40-45bc-a8a2-6a0b894cbda2", 4);

    /// <summary>Finds a present device by its instance id.</summary>
    public static bool TryFind(string deviceId, out uint node) => CM_Locate_DevNodeW(out node, deviceId, 0) == Success;

    /// <summary>The device's DN_ flags and its problem code (0 for none).</summary>
    public static bool TryGetStatus(uint node, out uint status, out uint problem) =>
        CM_Get_DevNode_Status(out status, out problem, node, 0) == Success;

    /// <summary>The device this one is plugged into; false at the top of the tree.</summary>
    public static bool TryGetParent(uint node, out uint parent) => CM_Get_Parent(out parent, node, 0) == Success;

    /// <summary>The devices directly under this one.</summary>
    public static IEnumerable<uint> Children(uint node)
    {
        for (int result = CM_Get_Child(out uint child, node, 0); result == Success; result = CM_Get_Sibling(out child, child, 0))
        {
            yield return child;
        }
    }

    /// <summary>The device's instance id, or an empty string when it is gone.</summary>
    public static string Id(uint node)
    {
        var buffer = new char[MaxIdLength];
        if (CM_Get_Device_IDW(node, buffer, (uint)buffer.Length, 0) != Success)
        {
            return "";
        }

        int end = Array.IndexOf(buffer, '\0');
        return new string(buffer, 0, end < 0 ? buffer.Length : end);
    }

    /// <summary>A text property, or an empty string when the device has none.</summary>
    public static string Text(uint node, Property property) => Texts(node, property).FirstOrDefault() ?? "";

    /// <summary>A property that is a list of texts; empty when the device has none.</summary>
    public static string[] Texts(uint node, Property property) =>
        Encoding.Unicode.GetString(Read(node, property)).Split('\0', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The device's setup class, such as keyboards; empty when it has none.</summary>
    public static Guid Class(uint node)
    {
        var data = Read(node, ClassId);
        return data.Length == 16 ? new Guid(data) : Guid.Empty;
    }

    /// <summary>The ids of the present devices of a setup class ("{guid}").</summary>
    public static string[] OfClass(string deviceClass) => List(deviceClass, FilterClass | FilterPresent);

    /// <summary>The ids of the present devices whose id starts with this enumerator, such as "USB".</summary>
    public static string[] OfEnumerator(string enumerator) => List(enumerator, FilterEnumerator | FilterPresent);

    /// <exception cref="InvalidOperationException">
    /// Windows couldn't list them. Never an empty list, which would look as if everything was unplugged.
    /// </exception>
    static string[] List(string filter, uint flags)
    {
        int result;
        do
        {
            result = CM_Get_Device_ID_List_SizeW(out uint length, filter, flags);
            if (result != Success)
            {
                break;
            }

            var buffer = new char[length];
            result = CM_Get_Device_ID_ListW(filter, buffer, length, flags);
            if (result == Success)
            {
                return new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
            }
        }
        while (result == BufferTooSmall);   // a device was plugged in between the two calls

        return result == NoSuchValue ? [] : throw new InvalidOperationException($"Windows couldn't list the devices of {filter} (error {result})");
    }

    static byte[] Read(uint node, Property property)
    {
        uint size = 0;
        CM_Get_DevNode_PropertyW(node, property, out _, null, ref size, 0);   // fails, but says how much room it needs
        if (size == 0)
        {
            return [];
        }

        var buffer = new byte[size];
        return CM_Get_DevNode_PropertyW(node, property, out _, buffer, ref size, 0) == Success ? buffer : [];
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern int CM_Locate_DevNodeW(out uint node, string deviceId, uint flags);

    [DllImport("cfgmgr32.dll")]
    static extern int CM_Get_DevNode_Status(out uint status, out uint problem, uint node, uint flags);

    [DllImport("cfgmgr32.dll")]
    static extern int CM_Get_Parent(out uint parent, uint node, uint flags);

    [DllImport("cfgmgr32.dll")]
    static extern int CM_Get_Child(out uint child, uint node, uint flags);

    [DllImport("cfgmgr32.dll")]
    static extern int CM_Get_Sibling(out uint sibling, uint node, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern int CM_Get_Device_IDW(uint node, [Out] char[] buffer, uint length, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern int CM_Get_Device_ID_List_SizeW(out uint length, string filter, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern int CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, uint length, uint flags);

    [DllImport("cfgmgr32.dll")]
    static extern int CM_Get_DevNode_PropertyW(uint node, in Property property, out uint type, [Out] byte[]? buffer, ref uint size, uint flags);
}
