# Home Assistant interop test

Runs Home Assistant's own ESPHome client library, aioesphomeapi, against the app's ESPHome server. The server is the protocol harness in `--serve` mode, built in the SDK image `global.json` pins; the client is `interop.py` in a throwaway Python container; both sit on a private Docker network that is removed afterwards.

Run with `npm run test:interop` after changing anything under `HubDisplaySwitch/Services/EspHome`. It needs Docker, so it is not part of `npm test` or `validate`, and it is named `run-interop.sh` rather than `*.test.sh` so the kit's test runner skips it.

Covers what Home Assistant does on connect and after:

- The encrypted handshake, the hello, and device info and entities fetched together: name, friendly name, device id, manufacturer, project name, encryption supported, and the select (with its options and icon), switch and binary sensor (with its class).
- Subscribing to states alongside Home Assistant's own state and service subscriptions, which the device ignores; every initial state.
- A select command coming back as the new state (Home Assistant never updates a select optimistically).
- The server's relist: its disconnect request closes the connection as an expected disconnect, which is what makes Home Assistant reconnect and read the entities again.
- A wrong key reported as an invalid encryption key, and a client with no key told encryption is required, which are what make Home Assistant ask the user for the key.

Does not prove:

- Discovery over mDNS, Home Assistant's config flow and entity registry, or the firewall. Those need a real Home Assistant instance and the installed app; see the manual checks in [docs/development.md](../../docs/development.md).

The aioesphomeapi version is pinned in `run-interop.sh` to the one Home Assistant pins in `homeassistant/components/esphome/manifest.json`; move it when Home Assistant does.
