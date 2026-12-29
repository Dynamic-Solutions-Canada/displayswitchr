// Stand-ins for the two types the linked files need besides the devices: the setup model's display
// description goes through the interface text, which these scenarios read only in English, and turning a hub
// off outside the demo goes through its permission. Same-named types in the same namespaces, so the
// production files compile here unchanged (IDE0130 is off for this file).
#pragma warning disable IDE0130

namespace WinUIAppKit.Localization
{
    /// <summary>Interface text: English only. Keys are the English text, as in the app's catalogs.</summary>
    public static class UiText
    {
        public static string Get(string key) => key;

        public static string Format(string key, params (string Name, object? Value)[] values)
        {
            string text = key;
            foreach (var (name, value) in values)
            {
                text = text.Replace("{{" + name + "}}", value?.ToString() ?? "");
            }

            return text;
        }
    }
}

namespace HubDisplaySwitch.Services.HubControl
{
    /// <summary>The scheduled tasks behind a hub's permission. The demo must never reach them.</summary>
    public static class HubPermissions
    {
        internal static Task<bool> StartTaskAsync(string deviceId, bool off) =>
            throw new InvalidOperationException("A hub task was started from the capture demo tests");
    }
}
