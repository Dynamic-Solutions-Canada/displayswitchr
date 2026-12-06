"""Interop check: Home Assistant's own ESPHome client (aioesphomeapi) against the app's ESPHome server.

Run by run-interop.sh, which starts the server (the EspHome harness in --serve mode) and this script in containers on
one Docker network. It does what Home Assistant does on connect, then the commands it sends, and the failure cases it
must report precisely. Exits non-zero on the first failed check.
"""

import asyncio
import sys

from aioesphomeapi import (
    APIClient,
    BinarySensorInfo,
    BinarySensorState,
    InvalidEncryptionKeyAPIError,
    RequiresEncryptionAPIError,
    SelectInfo,
    SelectState,
    SwitchInfo,
    SwitchState,
)

HOST = sys.argv[1]
PORT = int(sys.argv[2])
KEY = sys.argv[3]
WRONG_KEY = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA="


def check(condition: bool, what: str) -> None:
    if not condition:
        raise AssertionError(what)
    print(f"PASS: {what}", flush=True)


async def wait_for(condition, what: str, timeout: float = 5.0) -> None:
    deadline = asyncio.get_running_loop().time() + timeout
    while not condition():
        if asyncio.get_running_loop().time() > deadline:
            raise AssertionError(f"timed out waiting: {what}")
        await asyncio.sleep(0.05)
    print(f"PASS: {what}", flush=True)


async def main() -> None:
    # 1. Connect the way Home Assistant does: login=True, then device info and entities in one go.
    stops: list[bool] = []

    async def on_stop(expected_disconnect: bool) -> None:
        stops.append(expected_disconnect)

    client = APIClient(HOST, PORT, None, noise_psk=KEY, client_info="Home Assistant interop test")
    await client.connect(on_stop=on_stop, login=True)
    check(client.api_version is not None and client.api_version.major == 1, "the hello is accepted (API 1.x)")

    info, entities, _services = await client.device_info_and_list_entities()
    check(info.name == "displayswitchr-test", "device name")
    check(info.friendly_name == "Test PC", "friendly name")
    check(info.mac_address == "02:AB:CD:EF:01:23", "device id (mac)")
    check(info.manufacturer == "Test maker", "manufacturer")
    check(info.project_name == "test.displayswitchr", "project name")
    check(info.api_encryption_supported, "encryption supported")

    selects = [e for e in entities if isinstance(e, SelectInfo)]
    switches = [e for e in entities if isinstance(e, SwitchInfo)]
    sensors = [e for e in entities if isinstance(e, BinarySensorInfo)]
    check(len(selects) == 1 and selects[0].options == ["Desk", "TV"], "the select and its options")
    check(selects[0].name == "Setup" and selects[0].icon == "mdi:monitor", "the select's name and icon")
    check(len(switches) == 1 and switches[0].name == "Auto-switch", "the switch")
    check(len(sensors) == 1 and sensors[0].device_class == "running", "the binary sensor and its class")
    select_key = selects[0].key
    switch_key = switches[0].key

    # 2. Subscribe the way Home Assistant does: states, plus its own states and services (which the device ignores).
    states: dict[int, object] = {}
    client.subscribe_states(lambda state: states.__setitem__(state.key, state))
    client.subscribe_home_assistant_states_and_services(
        on_state=lambda state: None,
        on_service_call=lambda call: None,
        on_state_sub=lambda entity_id, attribute: None,
    )
    await wait_for(lambda: len(states) == 3, "every entity's state arrives")
    check(isinstance(states[select_key], SelectState) and states[select_key].state == "Desk", "the select's initial state")
    check(isinstance(states[switch_key], SwitchState) and states[switch_key].state, "the switch's initial state")
    check(any(isinstance(s, BinarySensorState) and not s.state for s in states.values()), "the binary sensor's initial state")

    # 3. Commands. The server echoes the select as a new state, as Home Assistant expects (it never updates optimistically).
    client.select_command(select_key, "TV")
    await wait_for(lambda: states[select_key].state == "TV", "a select command comes back as the new state")

    # 4. A ping round trip (Home Assistant pings every 20 s).
    await client.device_info()
    check(True, "requests still answered after commands")

    # 5. The server's relist: the interop server relists when the switch is turned off. aioesphomeapi must treat
    #    the device's disconnect request as expected, which is what makes Home Assistant reconnect and relist.
    client.switch_command(switch_key, False)
    await wait_for(lambda: len(stops) == 1, "the server's disconnect request closes the connection")
    check(stops[0] is True, "the disconnect counts as expected (Home Assistant reconnects after its cooldown)")

    # 6. A wrong key must be reported as exactly that, so Home Assistant asks the user for the key.
    wrong = APIClient(HOST, PORT, None, noise_psk=WRONG_KEY)
    try:
        await wrong.connect(login=True)
        raise AssertionError("a wrong key connected")
    except InvalidEncryptionKeyAPIError:
        check(True, "a wrong key is reported as an invalid encryption key")

    # 7. A client with no key must be told the device requires encryption.
    plain = APIClient(HOST, PORT, None)
    try:
        await plain.connect(login=True)
        raise AssertionError("a plaintext client connected")
    except RequiresEncryptionAPIError:
        check(True, "a client without a key is told encryption is required")

    print("All interop checks passed.", flush=True)


asyncio.run(main())
