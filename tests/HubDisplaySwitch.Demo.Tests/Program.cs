// Portable harness for the capture demo: the Store capture's fixture, and the app's real device facades
// (DisplayConfig, AudioDevices, UsbDevices) answering from it. It runs on Linux, where user32, Core Audio
// and WMI don't exist, so any facade call that reached Windows would throw here: a scenario that switches
// and passes shows the switch changed only the demo's in-memory state. Exits non-zero on the first failure.
using System.Text.Json;
using System.Text.Json.Nodes;
using HubDisplaySwitch.Models;
using HubDisplaySwitch.Services;
using HubDisplaySwitch.Services.Demo;
using HubDisplaySwitch.Services.HubControl;

const string DeskId = @"\\?\DISPLAY#RHT1234#4&320cebab&0&UID0#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}";
const string TvId = @"\\?\DISPLAY#MTT1337#1&28a6823a&0&UID256#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}";
const string SpeakersId = "{0.0.0.00000000}.{40dd834a-9fff-4f49-b322-8e1ec4bc1ee8}";
const string TvAudioId = "{0.0.0.00000000}.{6436cf1d-b090-4e40-9114-33431f972c3b}";
const string HubId = @"USB\VID_0409&PID_55AA\MSFT20314159-0000:00:02.0-2";

// The kit's CaptureDemo reads the fixture with these options; kept the same here so a fixture that
// passes here also loads in the app.
var fixtureOptions = new JsonSerializerOptions
{
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
};

string captureFolder = FindCaptureFolder();

var scenarios = new List<(string Name, Action Body)>
{
    ("the capture's fixture reads as a DemoFixture with what the screenshots show", FixtureShowsTheShots),
    ("the fixture has the ids settings.base.json's setups use", FixtureMatchesSettings),
    ("property names are read without regard to case", FixtureIgnoresCase),
    ("at the start the Desk setup is in place and the hub is out", DeskInPlaceAtStart),
    ("switching to the TV through the real facades changes only the demo's state", SwitchToTv),
    ("a captured arrangement is applied, and refused for a resolution the display doesn't offer", Arrangement),
    ("a display that isn't there throws MonitorNotFoundException unless it may be skipped", MissingDisplay),
    ("making a display main moves the arrangement with it", SetPrimaryKeepsArrangement),
    ("plugging the hub in raises the change once, and it is then present", PlugAndUnplug),
    ("turning the hub off changes only the demo's hub, which stays present, and plugging it in again turns it on", TurnHubOff),
    ("a call that would change Windows' settings is refused while the demo is on", NativeRefused),
    ("with the demo off the facades go to Windows (which throws here)", OffReachesWindows),
};

foreach (var (name, body) in scenarios)
{
    try
    {
        DemoHardware.Stop();
        body();
    }
    catch (Exception ex)
    {
        Console.WriteLine("FAIL: " + name);
        Console.WriteLine("  " + ex.Message);
        return 1;
    }

    Console.WriteLine("PASS: " + name);
}

Console.WriteLine($"All {scenarios.Count} scenarios passed.");
return 0;

// ── Scenarios ───────────────────────────────────────────────────────────

void FixtureShowsTheShots()
{
    var f = LoadFixture();
    Expect(f.Displays.Select(d => d.Name).SequenceEqual(new[] { "DELL U2723QE", "LG TV" }), "the displays are the DELL U2723QE and the LG TV");
    var desk = f.Displays[0];
    var tv = f.Displays[1];
    Expect(desk.Active && desk.X == 0 && desk.Y == 0, "the desk monitor starts on, as the main display");
    Expect(!tv.Active, "the TV starts off");
    Expect(tv.Width == 3840 && tv.Height == 2160, "the TV is 3840 x 2160, as the setup shot's map says");
    Expect(tv.RefreshRates.Contains(120) && tv.Hz < 120, "the TV offers 120 Hz but starts below it, so the switch sets it");
    Expect(f.Audio.Count(a => a.Default && !a.Recording) == 1 && f.Audio.Single(a => a.Default).Id == SpeakersId, "the desk speakers start as the default");
    Expect(f.Hub?.DeviceId == HubId && f.Hub.Name.Length > 0, "the hub has the model and name the TV setup uses");
    Expect(!f.HubPluggedIn, "the hub starts out");
}

void FixtureMatchesSettings()
{
    var f = LoadFixture();
    var settings = JsonNode.Parse(File.ReadAllText(Path.Combine(captureFolder, "settings.base.json")))!;
    foreach (var setup in settings["Setups"]!.AsArray())
    {
        string setupName = (string)setup!["Name"]!;
        foreach (var display in setup["Displays"]!.AsArray())
        {
            string id = (string)display!["Id"]!;
            Expect(f.Displays.Any(d => d.Id == id && d.Name == (string)display["Name"]!), $"{setupName}'s display {id} is in the fixture with the same name");
        }

        string audioId = (string)setup["AudioId"]!;
        Expect(f.Audio.Any(a => a.Id == audioId), $"{setupName}'s playback device {audioId} is in the fixture");
        foreach (var hub in setup["Hubs"]!.AsArray())
        {
            string hubId = (string)hub!["DeviceId"]!;
            Expect(f.Hub != null && UsbDevices.IsPresent(new[] { new UsbDevice(f.Hub.DeviceId, f.Hub.Name) }, hubId, (bool)hub["ExactPort"]!),
                   $"{setupName}'s hub {hubId} matches the fixture's hub");
        }
    }
}

void FixtureIgnoresCase()
{
    const string json = """{ "displays": [ { "id": "a", "NAME": "LG TV", "refreshrates": [120, 60], "active": true, }, ], "hub": { "deviceid": "USB\\VID_1&PID_2\\3" } }""";
    var f = JsonSerializer.Deserialize<DemoFixture>(json, fixtureOptions)!;
    Expect(f.Displays.Single().Name == "LG TV" && f.Displays[0].RefreshRates.Count == 2 && f.Displays[0].Active, "the display's fields were read");
    Expect(f.Hub?.DeviceId == @"USB\VID_1&PID_2\3", "the hub's id was read");
}

void DeskInPlaceAtStart()
{
    DemoHardware.Start(LoadFixture());
    var monitors = DisplayConfig.GetMonitors();
    Expect(monitors.Count == 2, "both displays are connected");
    Expect(monitors.Single(m => m.Active).Id == DeskId, "only the desk monitor is on");
    Expect(DisplayConfig.IsPrimary(DeskId, "DELL U2723QE"), "the desk monitor is the main display");
    Expect(!DisplayConfig.RefreshRateNeedsChange(DeskId, "DELL U2723QE", 0), "the desk monitor is at its highest rate already");
    Expect(AudioDevices.CurrentDefault(AudioFlow.Output)?.Id == SpeakersId, "the desk speakers are the default");
    Expect(AudioDevices.List(AudioFlow.Output).All(d => d.Active), "every playback endpoint is active");
    Expect(AudioDevices.CurrentDefault(AudioFlow.Input) == null, "there is no recording default");
    Expect(UsbDevices.List().Count == 0 && UsbDevices.Recent().Count == 0, "no USB device is plugged in");
    var layout = DisplayConfig.CaptureLayout();
    Expect(layout.Displays.Single().Placement is { X: 0, Y: 0, Width: 3840, Height: 2160 }, "the captured layout is the desk monitor at the origin");
}

void SwitchToTv()
{
    DemoHardware.Start(LoadFixture());
    DisplayConfig.SetActive(new[] { ((string?)TvId, "LG TV") }, mirror: false);
    Expect(DisplayConfig.GetMonitors().Single(m => m.Active).Id == TvId, "only the TV is on");
    Expect(DisplayConfig.GetRefreshRates(TvId, "LG TV").SequenceEqual(new[] { 120, 60 }), "the TV offers 120 and 60 Hz, highest first");
    Expect(DisplayConfig.GetRefreshRates(DeskId, "DELL U2723QE").Count == 0, "the desk monitor, now off, offers none");

    Expect(DisplayConfig.RefreshRateNeedsChange(TvId, "LG TV", 0), "the TV needs its highest rate");
    Expect(DisplayConfig.ApplyRefreshRate(TvId, "LG TV", 0) is { } change && change.Contains("120"), "the TV is set to 120 Hz");
    Expect(DisplayConfig.GetCurrentRefreshRate(TvId, "LG TV") == 120, "the TV reads 120 Hz");
    Expect(DisplayConfig.ApplyRefreshRate(TvId, "LG TV", 0) == null, "a second pass changes nothing");

    Expect(AudioDevices.SetDefault(AudioFlow.Output, TvAudioId, "") == AudioResult.Done, "the TV's audio becomes the default");
    Expect(AudioDevices.SetDefault(AudioFlow.Output, "", "LG TV (High Definition Audio Device)") == AudioResult.AlreadySet, "matched by name, it is already set");
    Expect(AudioDevices.SetDefault(AudioFlow.Output, "missing", "Missing") == AudioResult.NotFound, "an unknown endpoint is not found");
    Expect(AudioDevices.CurrentDefault()?.Id == TvAudioId, "the default follows");

    var states = DisplayConfig.GetDisplayStates();
    Expect(states.Single(s => s.Id == TvId) is { Active: true, Hz: 120, MaxHz: 120, Width: 3840 }, "the TV's state reads on at 120 Hz");
    Expect(states.Single(s => s.Id == DeskId) is { Active: false, Hz: 0 }, "the desk monitor's state reads off");
}

void Arrangement()
{
    DemoHardware.Start(LoadFixture());
    var tvAtOrigin = new DisplayPlacement { X = 0, Y = 0, Width = 3840, Height = 2160 };
    Expect(DisplayConfig.ApplyArrangement(new[] { ((string?)TvId, "LG TV", tvAtOrigin) }), "the TV's arrangement is applied");
    var layout = DisplayConfig.CaptureLayout();
    Expect(layout.Displays.Single().Id == TvId && layout.Displays[0].Placement!.SameAs(tvAtOrigin), "it reads back as applied");

    tvAtOrigin.X = 100;
    Expect(DisplayConfig.CaptureLayout().Displays[0].Placement!.X == 0, "changing the caller's placement afterwards changes nothing");

    var wrongSize = new DisplayPlacement { Width = 1280, Height = 720 };
    Expect(!DisplayConfig.ApplyArrangement(new[] { ((string?)DeskId, "DELL U2723QE", wrongSize) }), "a resolution the display doesn't offer is refused");
    Expect(DisplayConfig.GetMonitors().Single(m => m.Active).Id == TvId, "a refused arrangement leaves the displays as they were");
}

void MissingDisplay()
{
    DemoHardware.Start(LoadFixture());
    var missing = Throws<MonitorNotFoundException>(() => DisplayConfig.SetActive(new[] { ((string?)"nope", "Projector") }, mirror: false));
    Expect(missing.DisplayName == "Projector", "the exception names the missing display");
    Throws<MonitorNotFoundException>(() => DisplayConfig.SetActive(new[] { ((string?)TvId, "LG TV"), ("nope", "Projector") }, mirror: false));
    Expect(DisplayConfig.GetMonitors().Single(m => m.Active).Id == DeskId, "a failed switch changes nothing");

    DisplayConfig.SetActive(new[] { ((string?)TvId, "LG TV"), ("nope", "Projector") }, mirror: false, skipMissing: true);
    Expect(DisplayConfig.GetMonitors().Single(m => m.Active).Id == TvId, "skipping the missing display turns on the rest");
    Throws<MonitorNotFoundException>(() => DisplayConfig.SetPrimary(DeskId, "DELL U2723QE"));
    Throws<MonitorNotFoundException>(() => DisplayConfig.ApplyArrangement(new[] { ((string?)"nope", "Projector", new DisplayPlacement()) }));
}

void SetPrimaryKeepsArrangement()
{
    DemoHardware.Start(LoadFixture());
    DisplayConfig.SetActive(new[] { ((string?)DeskId, "DELL U2723QE"), (TvId, "LG TV") }, mirror: false);
    Expect(DisplayConfig.IsPrimary(DeskId, "") && !DisplayConfig.IsPrimary(TvId, ""), "the first display is main");
    DisplayConfig.SetPrimary(TvId, "LG TV");
    var layout = DisplayConfig.CaptureLayout().Displays;
    Expect(layout[0].Id == TvId && layout[0].Placement is { X: 0, Y: 0 }, "the TV is main, at the origin");
    Expect(layout[1].Placement is { X: -3840, Y: 0 }, "the desk monitor kept its place beside it");
}

void PlugAndUnplug()
{
    DemoHardware.Start(LoadFixture());
    var usb = new UsbDevices();
    int changes = 0;
    usb.Changed += () => changes++;
    Expect(!UsbDevices.IsPresent(HubId, exactPort: false), "the hub starts out");

    DemoUsb.Plug();
    Expect(changes == 1, "plugging it in raised one change");
    Expect(UsbDevices.IsPresent(HubId, exactPort: true) && UsbDevices.Recent().Any(d => d.DeviceId == HubId), "the hub is present");
    DemoUsb.Plug();
    Expect(changes == 1, "plugging in a hub that is in raised nothing");

    DemoUsb.Unplug();
    Expect(changes == 2 && !UsbDevices.IsPresent(HubId, exactPort: false), "unplugging it raised a change and it is out");

    usb.Dispose();
    DemoUsb.Plug();
    Expect(changes == 2, "a disposed watcher hears nothing");
}

void TurnHubOff()
{
    DemoHardware.Start(LoadFixture());
    Expect(HubSwitch.State(HubId) == HubState.Absent, "a hub that is out is absent");
    DemoUsb.Plug();
    Expect(UsbTree.Hubs(UsbTreeReader.Read()).Single() is { DeviceId: HubId, IsEmpty: true }, "the hub picker lists the demo's hub, not the PC's");
    HubSwitch.Set(HubId, off: true);
    Expect(HubSwitch.State(HubId) == HubState.Off && UsbDevices.IsPresent(HubId, exactPort: true), "it is off, and still present");
    HubSwitch.Set(HubId, off: false);
    Expect(HubSwitch.State(HubId) == HubState.On, "it is on again");
    HubSwitch.Set(HubId, off: true);
    DemoUsb.Unplug();
    DemoUsb.Plug();
    Expect(HubSwitch.State(HubId) == HubState.On, "plugging it in again turned it on");
}

void NativeRefused()
{
    DemoHardware.RefuseNative("SetDisplayConfig");
    DemoHardware.Start(LoadFixture());
    Throws<InvalidOperationException>(() => DemoHardware.RefuseNative("SetDisplayConfig"));
}

void OffReachesWindows()
{
    Expect(!DemoHardware.On, "the demo is off");
    Throws<Exception>(() => DisplayConfig.GetMonitors());
    Throws<Exception>(() => AudioDevices.List());
    Throws<Exception>(() => UsbDevices.List());
}

// ── Helpers ─────────────────────────────────────────────────────────────

/// <summary>The Store capture's fixture, store-assets/capture/demo-hardware.json, as the app reads it.</summary>
DemoFixture LoadFixture() =>
    JsonSerializer.Deserialize<DemoFixture>(File.ReadAllText(Path.Combine(captureFolder, "demo-hardware.json")), fixtureOptions)
    ?? throw new InvalidOperationException("demo-hardware.json is empty");

/// <summary>store-assets/capture, found from the working folder upwards (npm test runs from the repo root).</summary>
static string FindCaptureFolder()
{
    for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir != null; dir = dir.Parent)
    {
        string candidate = Path.Combine(dir.FullName, "store-assets", "capture");
        if (File.Exists(Path.Combine(candidate, "demo-hardware.json")))
        {
            return candidate;
        }
    }

    throw new DirectoryNotFoundException("store-assets/capture/demo-hardware.json not found above " + Directory.GetCurrentDirectory());
}

/// <summary>Throws with <paramref name="what"/> unless <paramref name="condition"/> holds.</summary>
static void Expect(bool condition, string what)
{
    if (!condition)
    {
        throw new InvalidOperationException("expected: " + what);
    }
}

/// <summary>Runs <paramref name="action"/> and returns the exception it threw, which must be a <typeparamref name="T"/>.</summary>
static T Throws<T>(Action action) where T : Exception
{
    try
    {
        action();
    }
    catch (T ex)
    {
        return ex;
    }
    catch (Exception ex)
    {
        throw new InvalidOperationException($"expected {typeof(T).Name}, got {ex.GetType().Name}: {ex.Message}");
    }

    throw new InvalidOperationException($"expected {typeof(T).Name}, nothing was thrown");
}
