# ESPHome protocol harness

Checks the ESPHome native API core behind Home Assistant control (`HubDisplaySwitch/Services/EspHome`). It links those files unchanged; they have no WinUI, kit or Windows-only code. The Home Assistant bridge, the key store and mDNS advertising (`Services/HomeAssistant`) are not linked.

Covers:

- The protobuf wire format: every field kind the app writes, read back; unknown fields skipped; truncated input refused.
- The `Noise_NNpsk0_25519_ChaChaPoly_SHA256` handshake: the same key gives matching transport ciphers, a different key fails to authenticate.
- A real server on a local socket, driven by a client written here from the protocol description: the server hello, hello, device info, the entity list, states on subscribe and on change, select and switch commands reaching the device in order, ping, a client's disconnect, the server's relist, the exact wrong-key text Home Assistant needs, and the reply that tells an unencrypted client encryption is required.

Does not prove:

- That Home Assistant's own client agrees. The client here is written from the same reading of the protocol as the server, so a shared misreading would pass. `npm run test:interop` runs Home Assistant's client library against the server; see `tests/HubDisplaySwitch.EspHome.Interop/README.md`.
- Discovery (mDNS through Windows' DNS-SD API), the firewall prompt, or anything the bridge does with setups and the engine. Those need the installed app and a Home Assistant instance; see the manual checks in [docs/development.md](../../docs/development.md).

Run with `npm test`, or alone with `external/winui-app-kit/scripts/dotnet run --project tests/HubDisplaySwitch.EspHome.Tests`. With `-- --serve <port> <base64 key>` it serves a test device until stopped instead, which the interop test uses.
