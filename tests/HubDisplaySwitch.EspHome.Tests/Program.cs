// Portable harness for the app's ESPHome native API core (Services/EspHome): the protobuf wire format, the Noise
// handshake, and a real server on a local socket driven by a small client written here. It proves the pieces agree
// with each other and with the protocol as documented; that Home Assistant's own client agrees too is proved by the
// interop test in tests/HubDisplaySwitch.EspHome.Interop. Exits non-zero on the first failed check.
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using HubDisplaySwitch.EspHome.Tests;
using HubDisplaySwitch.Services.EspHome;

// Server mode for the interop test (tests/HubDisplaySwitch.EspHome.Interop/run-interop.sh): serve the test device
// until stopped, so Home Assistant's own client can be pointed at it. Never used by npm test.
if (args is ["--serve", var servePort, var serveKey])
{
    using var served = new InteropDevice(int.Parse(servePort), Convert.FromBase64String(serveKey));
    Console.WriteLine("Serving the test device on port " + served.Server.Port);
    await Task.Delay(Timeout.Infinite);
}

var scenarios = new List<(string Name, Func<Task> Body)>
{
    ("protobuf fields written are read back", ProtobufRoundTrip),
    ("protobuf reading skips unknown fields and rejects truncated input", ProtobufUnknownAndTruncated),
    ("a handshake with the same key gives matching transport ciphers", HandshakeSameKey),
    ("a handshake with a different key fails to authenticate", HandshakeWrongKey),
    ("a client with the key connects and reads the device and its entities", ClientReadsDevice),
    ("a subscribed client gets every state, then each change", ClientGetsStates),
    ("select and switch commands reach the device", CommandsReachDevice),
    ("ping is answered and a client's disconnect is acknowledged", PingAndDisconnect),
    ("a relist asks the client to disconnect", RelistAsksToDisconnect),
    ("a client with a different key is told the key is wrong", WrongKeyRejected),
    ("an unencrypted client is told encryption is required", PlaintextRefused),
};

foreach (var (name, body) in scenarios)
{
    try
    {
        await body().WaitAsync(TimeSpan.FromSeconds(20));
    }
    catch (Exception ex)
    {
        Console.WriteLine("FAIL: " + name);
        Console.WriteLine("  " + ex);
        return 1;
    }

    Console.WriteLine("PASS: " + name);
}

Console.WriteLine($"All {scenarios.Count} scenarios passed.");
return 0;

// ── Wire format ─────────────────────────────────────────────────────────

Task ProtobufRoundTrip()
{
    var bytes = new ProtoWriter()
        .UInt(1, 300)
        .Bool(2, true)
        .Fixed32(3, 0xDEADBEEF)
        .String(4, "Écran télé")
        .Strings(5, ["a", "b"])
        .UInt(6, 0)
        .ToArray();
    var fields = ProtoFields.Parse(bytes);

    Check(fields.Number(1) == 300, "a multi-byte varint");
    Check(fields.Bool(2), "a bool");
    Check(fields.Fixed32(3) == 0xDEADBEEF, "a fixed32");
    Check(fields.String(4) == "Écran télé", "a UTF-8 string");
    Check(fields.String(5) == "b", "the last value of a repeated field");
    Check(fields.Number(6) == 0 && fields.String(7) == "", "absent fields read as defaults");
    return Task.CompletedTask;
}

Task ProtobufUnknownAndTruncated()
{
    // Field 9 as fixed64 and field 10 as a long string are not asked for, and must not stop field 1 being read.
    var bytes = new byte[] { 0x49, 1, 2, 3, 4, 5, 6, 7, 8, 0x52, 3, (byte)'a', (byte)'b', (byte)'c', 0x08, 0x2A };
    Check(ProtoFields.Parse(bytes).Number(1) == 42, "known fields after unknown ones are read");

    bool threw = false;
    try
    {
        ProtoFields.Parse([0x22, 10, (byte)'x']);
    }
    catch (InvalidDataException)
    {
        threw = true;
    }

    Check(threw, "a string longer than the message is refused");
    return Task.CompletedTask;
}

// ── Noise handshake ─────────────────────────────────────────────────────

Task HandshakeSameKey()
{
    var key = RandomNumberGenerator.GetBytes(32);
    byte[] prologue = [.. "NoiseAPIInit"u8, 0, 0];
    using var client = new NoiseHandshake(key, prologue);
    using var server = new NoiseHandshake(key, prologue);

    server.ReadMessageA(client.WriteMessageA());
    client.ReadMessageB(server.WriteMessageB());
    var (clientSend, clientReceive) = client.Split();
    var (serverReceive, serverSend) = server.Split();

    var message = Encoding.UTF8.GetBytes("hello");
    Check(serverReceive.Decrypt(clientSend.Encrypt(message)).SequenceEqual(message), "client to server decrypts");
    Check(clientReceive.Decrypt(serverSend.Encrypt(message)).SequenceEqual(message), "server to client decrypts");
    Check(serverReceive.Decrypt(clientSend.Encrypt(message)).SequenceEqual(message), "the counters advance together");
    return Task.CompletedTask;
}

Task HandshakeWrongKey()
{
    byte[] prologue = [.. "NoiseAPIInit"u8, 0, 0];
    using var client = new NoiseHandshake(RandomNumberGenerator.GetBytes(32), prologue);
    using var server = new NoiseHandshake(RandomNumberGenerator.GetBytes(32), prologue);

    bool threw = false;
    try
    {
        server.ReadMessageA(client.WriteMessageA());
    }
    catch (CryptographicException)
    {
        threw = true;
    }

    Check(threw, "message A does not authenticate");
    return Task.CompletedTask;
}

// ── Server ──────────────────────────────────────────────────────────────

async Task ClientReadsDevice()
{
    using var device = new FakeDevice();
    await using var client = await TestClient.ConnectAsync(device.Server.Port, device.Key);

    Check(client.ServerName == device.Identity.Name, "the server hello names the device");
    Check(client.ServerMac == device.Identity.MacHex, "the server hello carries the device id");

    await client.SendAsync(ApiMessages.HelloRequest, new ProtoWriter().String(1, "test").UInt(2, 1).UInt(3, 13).ToArray());
    var hello = await client.ExpectAsync(ApiMessages.HelloResponse);
    Check(hello.Number(1) == 1 && hello.Number(2) == 13, "the hello reports API 1.13");
    Check(hello.String(4) == device.Identity.Name, "the hello names the device");

    await client.SendAsync(ApiMessages.DeviceInfoRequest);
    var info = await client.ExpectAsync(ApiMessages.DeviceInfoResponse);
    Check(info.String(3) == "02:AB:CD:EF:01:23", "the device info carries the id in colon form");
    Check(info.String(8).Contains('.'), "the project name has the dot Home Assistant splits on");
    Check(info.String(12) == "Test maker" && info.String(13) == "Test PC", "manufacturer and friendly name are sent");
    Check(info.Bool(19), "encryption is reported as supported");

    await client.SendAsync(ApiMessages.ListEntitiesRequest);
    var select = await client.ExpectAsync(ApiMessages.ListEntitiesSelectResponse);
    Check(select.Fixed32(2) == FakeDevice.SetupKey && select.String(3) == "Setup", "the select is listed with its key and name");
    var toggle = await client.ExpectAsync(ApiMessages.ListEntitiesSwitchResponse);
    Check(toggle.Fixed32(2) == FakeDevice.AutoKey, "the switch is listed");
    var sensor = await client.ExpectAsync(ApiMessages.ListEntitiesBinarySensorResponse);
    Check(sensor.Fixed32(2) == FakeDevice.SwitchingKey && sensor.String(5) == "running", "the binary sensor is listed with its class");
    await client.ExpectAsync(ApiMessages.ListEntitiesDoneResponse);
}

async Task ClientGetsStates()
{
    using var device = new FakeDevice();
    await using var client = await TestClient.ConnectAsync(device.Server.Port, device.Key);

    await client.SendAsync(ApiMessages.SubscribeStatesRequest);
    var setup = await client.ExpectAsync(ApiMessages.SelectStateResponse);
    Check(setup.String(2) == "Desk" && !setup.Bool(3), "the select's state is the current option");
    var auto = await client.ExpectAsync(ApiMessages.SwitchStateResponse);
    Check(auto.Bool(2), "the switch's state is sent");
    var switching = await client.ExpectAsync(ApiMessages.BinarySensorStateResponse);
    Check(!switching.Bool(2), "the binary sensor's state is sent");

    device.Server.Publish(new EspHomeSelectState(FakeDevice.SetupKey, "TV"));
    var changed = await client.ExpectAsync(ApiMessages.SelectStateResponse);
    Check(changed.String(2) == "TV", "a change is pushed");

    device.Server.Publish(new EspHomeSelectState(FakeDevice.SetupKey, null));
    var missing = await client.ExpectAsync(ApiMessages.SelectStateResponse);
    Check(missing.Bool(3), "no option is sent as a missing state");
}

async Task CommandsReachDevice()
{
    using var device = new FakeDevice();
    await using var client = await TestClient.ConnectAsync(device.Server.Port, device.Key);

    await client.SendAsync(ApiMessages.SelectCommandRequest, new ProtoWriter().Fixed32(1, FakeDevice.SetupKey).String(2, "TV").ToArray());
    await client.SendAsync(ApiMessages.SwitchCommandRequest, new ProtoWriter().Fixed32(1, FakeDevice.AutoKey).Bool(2, false).ToArray());
    // A ping round trip proves the commands before it were handled.
    await client.SendAsync(ApiMessages.PingRequest);
    await client.ExpectAsync(ApiMessages.PingResponse);

    Check(device.Commands.SequenceEqual(["select 1 TV", "switch 2 False"]), "both commands arrived in order: " + string.Join(", ", device.Commands));
}

async Task PingAndDisconnect()
{
    using var device = new FakeDevice();
    await using var client = await TestClient.ConnectAsync(device.Server.Port, device.Key);
    await WaitUntil(() => device.Server.ConnectedClients == 1, "the client counts as connected");

    await client.SendAsync(ApiMessages.PingRequest);
    await client.ExpectAsync(ApiMessages.PingResponse);

    await client.SendAsync(ApiMessages.DisconnectRequest);
    await client.ExpectAsync(ApiMessages.DisconnectResponse);
    Check(await client.ReadAsync() == null, "the server closes after acknowledging");
    await WaitUntil(() => device.Server.ConnectedClients == 0, "the client no longer counts as connected");
}

async Task RelistAsksToDisconnect()
{
    using var device = new FakeDevice();
    await using var client = await TestClient.ConnectAsync(device.Server.Port, device.Key);
    await WaitUntil(() => device.Server.ConnectedClients == 1, "the client counts as connected");

    device.Server.Relist();
    await client.ExpectAsync(ApiMessages.DisconnectRequest);
    await client.SendAsync(ApiMessages.DisconnectResponse);
    Check(await client.ReadAsync() == null, "the server closes once the client acknowledges");
}

async Task WrongKeyRejected()
{
    using var device = new FakeDevice();
    bool threw = false;
    try
    {
        await using var client = await TestClient.ConnectAsync(device.Server.Port, RandomNumberGenerator.GetBytes(32));
    }
    catch (HandshakeRejectedException ex)
    {
        threw = ex.Reason == "Handshake MAC failure";
    }

    Check(threw, "the reject carries the exact text Home Assistant treats as a wrong key");
}

async Task PlaintextRefused()
{
    using var device = new FakeDevice();
    using var tcp = new TcpClient();
    await tcp.ConnectAsync("127.0.0.1", device.Server.Port);
    var stream = tcp.GetStream();
    // A plaintext HelloRequest: preamble 0x00, length 0, type 1.
    await stream.WriteAsync(new byte[] { 0x00, 0x00, 0x01 });
    var reply = new byte[3];
    await stream.ReadExactlyAsync(reply);
    Check(reply.SequenceEqual(new byte[] { 0x01, 0x00, 0x00 }), "the reply is the empty Noise frame that means encryption is required");
}

// ── Helpers ─────────────────────────────────────────────────────────────

static void Check(bool condition, string what)
{
    if (!condition)
    {
        throw new Exception("Check failed: " + what);
    }
}

static async Task WaitUntil(Func<bool> condition, string what)
{
    for (int i = 0; i < 100 && !condition(); i++)
    {
        await Task.Delay(20);
    }

    Check(condition(), what);
}
