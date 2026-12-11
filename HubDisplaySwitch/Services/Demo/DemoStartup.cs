using HubDisplaySwitch.Classes.Settings;
using WinUIAppKit;

namespace HubDisplaySwitch.Services.Demo;

/// <summary>
/// Turns the capture demo on at start-up when the kit allows it: a build signed with the shared
/// development certificate, with <c>capture-demo.json</c> in the app's data folder (see the kit's
/// <see cref="CaptureDemo"/>). Store builds and unpackaged runs always use the real devices.
/// </summary>
public static class DemoStartup
{
    /// <summary>
    /// Read the fixture and, when there is one this build may use, switch every device facade to it and
    /// start the plug trigger. Call once, before anything reads a display, audio or USB device (the
    /// settings load reads them when it migrates an old file).
    /// </summary>
    public static void TryStart()
    {
        if (!CaptureDemo.TryLoad<DemoFixture>(SettingsManager.DataFolderName, out var fixture) || fixture == null)
        {
            return;
        }

        DemoHardware.Start(fixture);
        DemoPlugTrigger.Start();
    }
}
