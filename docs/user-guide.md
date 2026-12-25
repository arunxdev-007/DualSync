# DualSync user guide

## First run

1. Open **Devices**. Available outputs appear first. Click **Add output** beside the speakers to turn the control green and show **Selected**. Click again to remove the tick.
2. The Windows default is already playing. It and unavailable devices have no checkbox. If no checkbox appears, connect another output and press **Refresh devices**.
3. Choose **Apply selection**. On **Overview**, choose **Start routing**. The active count stays at zero until routing starts. The selection lasts for this session unless saved in a profile.
4. Use each output card to adjust its volume, mute state, and fixed delay offset.

Windows continues playing normally on the default endpoint. DualSync captures that system mix and opens independent playback streams for the selected additional endpoints. A device can be listed but unavailable to route while disabled, disconnected, becoming the default, or rejected by its driver.

## Delay and audio timing

The delay slider adds a fixed queue offset from 0 to 5000 ms. It is a manual adjustment value, not measured latency. DualSync does not currently measure device clocks, Bluetooth codec buffering, end-to-end latency, or drift. Different Bluetooth devices can remain audibly out of sync even with the slider.

## Profiles

In **Profiles**, enter a name and choose **Save as new** to save the current selected endpoints and their volume, mute, and delay settings. Select a saved profile to edit its name, **Save changes**, **Load**, or **Delete** it. Loading a profile updates the selected endpoints and makes that profile the default profile for the next launch. Unavailable or newly-primary endpoints are not routed automatically.

## Diagnostics

The **Diagnostics** page shows capture/routing state, input activity, buffer occupancy, dropped frames, underruns, and recent log messages. **Export diagnostics** writes a report to a location you choose. The report contains endpoint names/IDs and current output settings.

Log files are stored under `%LocalAppData%\DualSync\Logs`. Profile and application settings are stored under `%LocalAppData%\DualSync\dualsync.db`.

## Tray and startup

- **Minimize to system tray** hides the main window when its close button is used. Use **Open DualSync** from the tray menu to restore it.
- **Start minimized** starts with a minimized window; if minimize-to-tray is enabled, it starts hidden in the tray.
- **Start with Windows** writes or removes the current user's `DualSync` Run entry.
- **Show notifications** enables tray balloons for routing failures.
- The tray menu can start/stop routing or exit DualSync.

## Known limitations

Both three-tone runs reached the Realtek loopback while OnePlus Nord Buds 3r was the Windows multimedia default. The listener confirmed hearing the tones on both devices in both runs. Timing was not measured. Disconnect recovery, additional formats and Windows 10 remain open. See [hardware compatibility](hardware-compatibility.md).
