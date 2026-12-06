# Home Assistant

DisplaySwitchr can show up in Home Assistant as an ESPHome device, so you can switch setups from a dashboard, an automation or a voice assistant. You don't need any USB hubs for this: turn off "Switch to this setup automatically" on each setup and let Home Assistant choose. It needs no MQTT broker and no ESPHome add-on: Home Assistant's built-in ESPHome integration finds the PC by itself.

<p align="center">
  <img src="images/home-assistant-device.png" alt="The DisplaySwitchr device page in Home Assistant's app, in the dark theme: device info (DisplaySwitchr by Dynamic Solutions), an Auto-switch toggle and a Setup list showing Desk under Controls, a Switching sensor reading Not running, and the related automation." width="300">
  &nbsp;
  <img src="images/home-assistant-dashboard.png" alt="A Living Room dashboard in Home Assistant's app: lights, a thermostat, a PC screen tile showing the Desk setup with a list to pick another, and cards for the TV and Google TV." width="300">
</p>

## Set it up

1. In DisplaySwitchr, open Settings and turn on **Let Home Assistant switch setups**.
2. Make sure Windows treats your network as **Private** (Settings, Network & internet, your Wi-Fi or Ethernet connection, Network profile type). On a Public network Home Assistant can't connect, and DisplaySwitchr's Settings page says so.
3. In Home Assistant, open Settings, Devices & services. DisplaySwitchr appears as a discovered ESPHome device named after your PC. Select **Add**.
4. When Home Assistant asks for the encryption key, use **Copy key** in DisplaySwitchr's Settings and paste it.

If Home Assistant doesn't discover the PC (for example, it is on another network segment), add it by hand: in Devices & services, **Add integration**, **ESPHome**, then enter the PC's name or IP address and the port DisplaySwitchr's Settings shows under "Listening on port". That is 6720 unless another program already uses it. Earlier versions used port 6053: a device Home Assistant discovered moves to the new port by itself, but one you added by hand needs its port changed once (in the device's ESPHome entry, **Reconfigure**).

The device has three entities:

| Entity | What it does |
| --- | --- |
| Setup (select) | Lists your setups in DisplaySwitchr's order and shows the active one. Picking one switches to it, like picking it from the tray, even while the PC is locked. |
| Auto-switch (switch) | The same as the tray's Auto-switch toggle: off pauses switching when hubs connect or disconnect. While no setup uses a hub there is nothing to pause, so it stays on and turning it off does nothing. |
| Switching (binary sensor) | On while a switch is running. |

Home Assistant builds the entity ids from the device's name and area, for example `select.office_displayswitchr_setup` for a PC in the Office area. Find yours on the device page, and use it in place of that id in the examples below.

Renaming, adding or removing a setup reaches Home Assistant within about 10 seconds. **New key**, in DisplaySwitchr's Settings, makes Home Assistant ask for the key again and keeps the same device and entities.

## A switcher card for your dashboard

This tile shows the active setup. Tap it to move to the next setup, or pick one from its list. Add it with a dashboard's **Add card**, **Manual**, and paste:

```yaml
type: tile
entity: select.office_displayswitchr_setup
name: PC screen
icon: mdi:monitor-multiple
features_position: inline
features:
  - type: select-options
tap_action:
  action: perform-action
  perform_action: select.select_next
  target:
    entity_id: select.office_displayswitchr_setup
  data:
    cycle: true
hold_action:
  action: more-info
grid_options:
  columns: full
```

## An automation: follow the TV

This automation switches to the **TV** setup while the TV is on with the PC's input selected, and back to **Desk** when the TV turns off or moves to another input. It waits 3 seconds after a change, because a TV reports its power and its input a moment apart, and it checks again when the PC comes back online, in case the TV changed while the PC was asleep. It acts only on a change, so a setup you pick by hand stays until the TV next changes.

Add it with Settings, Automations & scenes, **Create automation**, the menu, **Edit in YAML**, and paste. Change the four marked values to your TV's media player, the TV's name for the PC's input (in the media player's Source list), and your setups' names.

```yaml
alias: "DisplaySwitchr: follow the TV"
description: >-
  Switches the PC to its TV setup while the TV is on with the PC input, and back to Desk when the TV turns off or changes
  input. Also checks again when the PC comes back online.
mode: restart
triggers:
  # 1. Your TV's media player, in both TV triggers and in "wanted" below.
  - trigger: state
    entity_id: media_player.living_room_tv
    to: null
    not_from:
      - unavailable
      - unknown
  - trigger: state
    entity_id: media_player.living_room_tv
    attribute: source
  # 2. DisplaySwitchr's Setup entity, here and in the actions.
  - trigger: state
    entity_id: select.office_displayswitchr_setup
    from: unavailable
actions:
  # The TV reports power and input a moment apart; restart mode keeps only the last change.
  - delay:
      seconds: 3
  # 3. The TV's name for the PC's input ('PC'); 4. your setups' names ('TV' and 'Desk').
  - variables:
      wanted: >-
        {{ 'TV' if not is_state('media_player.living_room_tv', ['off', 'unavailable', 'unknown'])
           and state_attr('media_player.living_room_tv', 'source') == 'PC' else 'Desk' }}
  - if:
      - condition: template
        value_template: >-
          {{ states('select.office_displayswitchr_setup') not in ['unavailable', 'unknown', wanted] }}
    then:
      - action: select.select_option
        target:
          entity_id: select.office_displayswitchr_setup
        data:
          option: "{{ wanted }}"
```

A pick from Home Assistant works like a pick from the tray: it stays until DisplaySwitchr's own hub rules next change their choice. So if a couch hub is still plugged in when the TV turns off, the PC goes to Desk and stays there until that hub is unplugged and plugged in again.

## Privacy

Everything stays on your local network: DisplaySwitchr announces the PC there and accepts connections on port 6720 (or another free port, shown in Settings, when a different program already uses that one), encrypted with your key, and sends nothing to the internet. Turning the setting off stops both. The [privacy policy](https://www.dynamic-solutions.ca/privacy/displayswitchr) has the details.
