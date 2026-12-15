# Heart Rate Monitor 0.24.0

A Windows app that receives your heart rate from a Bluetooth sensor, records it, charts it, and sends it to VRChat over OSC. No account or cloud service is needed, and all recordings stay on your PC.

[日本語](README.md)

## Features

- **Recording and charts**: See your current heart rate and how it has changed over time.
- **VRChat output**: Send your heart rate to avatar parameters over OSC.
- **Sleep recording and analysis**: Work with OyasumiVR's sleep mode to summarise sleep duration and average sleeping heart rate.
- **CSV export**: Export recordings for a chosen period or interval.
- **Tray residency and automatic connection**: Stay in the system tray and connect or reconnect to your sensor automatically.
- **Display options**: Use Japanese or English, with a light, dark, or Windows-matched theme.

> [!IMPORTANT]
> This app is not a medical device. Do not use its values for medical decisions (see the [Disclaimer](#disclaimer)).

## Ask an AI Instead

Before reading the whole thing, please submit a prompt to an AI agent such as Claude Code, Codex or Antigravity.

```
Please read the following README and summarise its contents.
https://raw.githubusercontent.com/akvtr/hr-monitor/refs/heads/main/README.en.md
```

## Contents

**Using the app**

- [Getting Started](#getting-started)
- [Using the Screens](#using-the-screens)
- [Sending Your Heart Rate to VRChat](#sending-your-heart-rate-to-vrchat)
- [Recording Sleep with OyasumiVR](#recording-sleep-with-oyasumivr)
- [Settings Overview](#settings-overview)
- [Storing and Deleting Data](#storing-and-deleting-data)
- [Troubleshooting](#troubleshooting)

**In depth**

- [Detailed Specifications](#detailed-specifications) (connection, charts, CSV, OSC, sleep, settings recovery, updates, and logs)
- [Disclaimer](#disclaimer)
- [Data Handling](#data-handling)
- [Licence](#licence)
- [For Developers](#for-developers)

---

## Getting Started

### Requirements

| Item | Requirement |
| --- | --- |
| OS | 64-bit Windows 10 or Windows 11 |
| Runtime | .NET Framework 4.8 |
| Bluetooth | An adapter that supports Bluetooth LE (Low Energy) |
| Heart-rate sensor | A device that supports the standard BLE Heart Rate Service |

The app is intended for sensors such as the COOSPO HW706. It is not limited to any manufacturer or model, but compatibility needs to be checked with the actual device.

### From Launch to Recording

1. Download the ZIP package from [Releases](https://github.com/akvtr/hr-monitor/releases) and extract it to any folder.
2. Turn on Bluetooth in Windows, put on the sensor, and switch it on.
3. Run `HeartRateMonitor.exe`. It searches for the sensor and connects automatically.
4. When your heart rate appears on **Live**, you are ready. Received values are recorded automatically.

If it does not connect, see [Troubleshooting](#troubleshooting).

> [!TIP]
> The app starts in Japanese. To switch to English, choose **設定 → 一般 → 表示言語 → English**, then press **保存して適用** (Save & apply).

### Stopping and Resuming the Connection

**Stop** in the **Sensor** section at the bottom of the left column halts discovery, connection, and automatic reconnection. **Connect** resumes them.

Open **Details** to choose a sensor yourself, scan again, or reconnect.

### Closing and Exiting

The close button does not exit the app. It keeps recording and sending OSC from the system tray (you can change this in Settings).

- **Restore the window**: Double-click the tray icon, or right-click it and choose **Open window**. Running the EXE again also restores it.
- **Exit completely**: Right-click the tray icon and choose **Exit**.

### Updating to a New Version

The app checks for a new version at startup and every 24 hours. When it finds one, it tells you with a tray notification and a button at the top of the window. It never installs an update on its own.

1. Open **Version X.Y.Z available** at the top of the window, or **Settings → Updates**. To check straight away, press **Check now**.
2. Read what has changed, then press **Update & restart**.

Your settings and recordings are kept. Recording and OSC output pause until the restart finishes. You can turn off automatic checks in **Settings → Updates**.

---

## Using the Screens

### Live

Shows your current heart rate and a chart of recent values.

- Set the time span with the **10 min**, **30 min**, and **1 hour** buttons or the slider (1 minute to 1 hour).
- The minimum, average, and maximum for the displayed period are also shown. A dashed line on the chart marks the average.
- Only values received since the app was launched appear here. Use **History** for earlier recordings.

### History

Shows past recordings as a chart. The time span starts at 10 minutes and ranges from 1 minute to **All**.

| To do this | Do this |
| --- | --- |
| View a particular day | Choose a date in the monthly calendar (recorded days have a highlight and a **•**) |
| Start from a particular date and time | Enter a date and start time under **Find by date / time**, then press **Go to date / time** or Enter |
| Move through time | Scroll the wheel over the chart (up for earlier, down for later), or use **Previous** and **Next** |
| Return to the newest recording | **Latest recordings** |

### Common Chart Controls

| To do this | Do this |
| --- | --- |
| Inspect a value | Hover over the chart |
| Zoom in or out | `Ctrl`+wheel |
| Find the average, minimum, maximum, and count for an interval | Drag horizontally across the chart |
| Clear the selected interval | Press `Esc`, click, right-click, or change the displayed period |

### Exporting to CSV

History can export two different ranges.

- **Export range to CSV**: Exports the period currently displayed.
- **Export interval to CSV**: Exports the interval you selected by dragging on the chart.

See [CSV Format](#csv-format) for the columns. The app cannot import CSV files.

---

## Sending Your Heart Rate to VRChat

OSC output is enabled from the start and targets VRChat on the same PC (UDP `127.0.0.1:9000`).

1. Enable OSC in VRChat.
2. Add one or both of the following parameters to your avatar.
3. Connect your sensor. Your heart rate is sent each time a value is received.

| Type | Default parameter name | Value sent |
| --- | --- | --- |
| Int | `VRCOSC/Heartrate/Value` | Heart rate, limited to 0–255 |
| Float | `HRPercent` | Heart rate converted to 0.0–1.0 (0–200 bpm by default) |

You can change the destination, parameter names, and conversion range in Settings.

### Testing Transmission

**Send test** under **Settings → Transmission & test** sends a heart rate of your choice once. OSC transmission must be enabled and saved first. Test values are never added to your recordings.

> [!NOTE]
> **UDP sent** only means that Windows accepted the data for sending. Check VRChat's OSC debug display to confirm that it arrived.

### When Readings Stop

By default, the app sends 0 to both Int and Float after 5 seconds without a notification from the sensor. You can change the delay and the values, or keep the last value instead. See [OSC Output on Timeout and Exit](#osc-output-on-timeout-and-exit) for details.

---

## Recording Sleep with OyasumiVR

The app automatically records the time [OyasumiVR](https://github.com/Raphiiko/OyasumiVR)'s sleep mode is on as sleep labels. It does not infer sleep from your heart rate.

### Setup

1. Run OyasumiVR on the same PC and enable its OSC server.
2. Check the status under **Settings → OyasumiVR integration** in this app. Integration is enabled from the start.

If automatic discovery fails, enter the **OSCQuery (HTTP) port** shown in OyasumiVR and save. This is not the same as its OSC UDP port. VRChat need not be running, and OSC forwarding destinations need no changes.

### Viewing Your Sleep

The **Sleep** screen summarises the last 7 days, 30 days, or a custom range of up to 366 days.

- **Overview**: Average sleeping heart rate, average sleep duration, and typical sleep hours
- **Rhythm**: Each day's sleep as horizontal bars. The line inside a bar is the heart rate during that sleep, on one scale for all the nights shown. Use the arrows to move 7 days at a time
- **Records**: Sleep labels, newest first

Select an interval in **Rhythm** or a row in **Records** to see its heart-rate chart and average below. Sleep labels also appear on the **History** chart as "Sleep · OyasumiVR".

### Deleting a Sleep Label

Select a label in **Records**, press **Delete label…**, and check its date and time before deleting it.

> [!WARNING]
> Deleting a sleep label cannot be undone. The heart-rate readings for that time are kept.

---

## Settings Overview

All settings are on one page. Use the section names at the top to jump to a section, make your changes, and press **Save & apply**. Unsaved input is kept when you switch screens.

| Section | What you can set |
| --- | --- |
| General | Theme, display language, and whether the close button keeps the app in the tray |
| Heart-rate sensor | Automatic connection on startup and reconnection after disconnection |
| Data storage | Retention period, data location (view only), and **Open log folder** |
| OyasumiVR integration | Integration on or off, OSCQuery port, and the hour a sleep day starts |
| Destination & parameters | Destination IP address, port, and Int and Float parameter names |
| Values & timeout behavior | Float conversion range, and the action, delay, and fallback values on timeout |
| Transmission & test | Transmission status, last sent values, and test transmission |
| Updates | Automatic checks for new versions, manual checks, and installing an update |

The sun/moon icon at the top of the window also switches between light and dark, and saves the change immediately. To match Windows again, choose **Follow Windows** as the theme in Settings.

---

## Storing and Deleting Data

### Data Location

Data is stored in `%LOCALAPPDATA%\HeartRateMonitor\`.

| File | Contents |
| --- | --- |
| `heartrate.db` | Heart-rate readings and sleep labels (SQLite) |
| `settings.json` | Settings and details of the previously connected sensor |
| `settings.json.bak` | Settings as they were before the latest change |
| `logs\app-YYYY-MM-DD.log` | Daily diagnostic logs |

### Retention Period

Data is kept indefinitely by default. Under **Settings → Data storage**, you can change this to 1, 7, 30, 90, or 365 days. The current retention period appears in the status bar at the bottom of every page.

> [!WARNING]
> With a retention period set, heart-rate readings and sleep labels older than that period are deleted automatically, **including existing ones**. **Deleted records cannot be recovered or exported, and returning to Unlimited does not restore them.** Export any readings you need to CSV before changing the period.

Unlimited storage keeps growing, so keep an eye on free disk space. Deleting records does not necessarily shrink the database file straight away.

### Backup and Restore

There is no built-in backup or restore screen. Copy the folder instead.

- **Back up**: Exit the app from the tray, then copy the entire data folder.
- **Restore**: Exit the app and move the current folder somewhere safe. Replace it with the backup, then start the app. The retention period in the restored settings applies from startup.

CSV files are for exporting readings and cannot be used to restore them.

### Deleting All Data

Exit the app from the tray, then delete the data folder. **This cannot be undone.**

---

## Troubleshooting

### The Sensor Is Not Found or Does Not Connect

1. Check the sensor's power, battery, and distance, and that you are wearing it as its instructions describe.
2. Check that Bluetooth is on in Windows.
3. Disconnect the sensor from any phone or other app.
4. Open **Details** in the **Sensor** section of the left column, press **Scan**, choose your sensor from the list, and press **Connect selected**.

"Connected · awaiting data" means that the connection succeeded but no heart rate has arrived yet.

### Readings Stop and Reconnection Fails Until the PC Restarts

With some Bluetooth adapters, readings have been observed to stop several seconds to tens of seconds after VRChat / SteamVR starts, with reconnection then failing until the PC is restarted ([Issue #27](https://github.com/akvtr/hr-monitor/issues/27)).

**You may have this problem if all of these apply**

- The diagnostic log shows `No notifications for 20 seconds`, followed by repeated `Getting the heart-rate service: timed out` or `Unreachable` entries.
- The sensor is found by scanning, but connecting to it fails. Moving it closer or removing its Windows pairing does not help.
- Another device, such as a phone, can connect to the same sensor.

**What to do**

1. Disable automatic power management for your base stations and turn them on manually. In OyasumiVR, turn off automatic power management for Base Stations.
2. If reconnection is already failing, restart the PC. Disabling and re-enabling the adapter in Device Manager may not help and may prompt for a restart.
3. To keep using automatic power management, try a Bluetooth adapter with a different chip. Whether this resolves the problem is untested.

**What we have confirmed about the cause**

When SteamVR starts, a base station power management tool (confirmed with OyasumiVR's Base Stations feature) connects to Base Station 2.0 units (devices whose BLE names start with `LHB-`) through the same adapter. Immediately afterwards, the adapter's BLE processing stalled and the heart-rate sensor was disconnected too.

This was confirmed with a BARROT Bluetooth 6.0 Adapter (driver 11.8.41.844), Windows 11, and a COOSPO HW706. Whether it happens with other adapters is unconfirmed.

**Finding the tool responsible**

Check the diagnostic log for the time of the disconnection and the step that failed, then use this PowerShell command to find processes that started just before it. Replace `<shortly before the disconnection>` with a date and time such as `2026-01-31 20:13:00`.

```powershell
Get-Process | Where-Object { $_.StartTime -gt (Get-Date '<shortly before the disconnection>') } | Sort-Object StartTime
```

### Heart Rate Does Not Appear in VRChat

- Check that OSC is enabled in VRChat.
- Check that the destination IP address and port are correct, that the parameter names and types match your avatar, and that the settings are saved.
- Check VRChat's OSC debug display to see whether values are arriving.

### A Warning Says Settings Could Not Be Loaded

The app has started with OSC disabled for safety. Correct the settings and press **Save & apply**. To restore them from the backup, see [Settings Recovery](#settings-recovery).

### Recordings Cannot Be Saved

Check the free disk space and access permissions for the data folder.

### An Update Fails

If an update fails, you can keep using the current version. Check the reason shown in **Settings → Updates**.

| Message | What to do |
| --- | --- |
| Could not connect to GitHub, the connection was interrupted, or it did not respond in time | Check the network connection and press **Check now** or **Update & restart** again |
| The GitHub API rate limit was reached | Try again after the time shown |
| The app folder is not writable | Move the EXE to a writable folder, or update manually |
| The previous version could not be deleted | Exit any other running copy of Heart Rate Monitor and try again |
| The downloaded file could not be verified | Try again; if it keeps failing, update manually |

**Update manually**: Exit the app from the tray, extract the ZIP from [Releases](https://github.com/akvtr/hr-monitor/releases), and replace the EXE.

**Return to the previous version**: If the app does not start after an update, for example, exit it, delete `HeartRateMonitor.exe` in the app folder, and rename `HeartRateMonitor.exe.old` to `HeartRateMonitor.exe`.

### Checking the Diagnostic Logs

Open **Logs** on the left to see the diagnostic logs since startup. The list follows new entries automatically, and warnings and errors are highlighted with a background color.

| To do this | Do this |
| --- | --- |
| Narrow down the logs | Combine **Search**, **Severity**, and **Category** (the search includes exception details and highlights matches) |
| See details such as exceptions | Select an entry (`Esc` clears the selection) |
| Read older entries | Scroll up. The list stays in place when new entries arrive while you are reading or have an entry selected |
| Return to the newest entries | Press **Latest entries** or scroll to the bottom |
| Copy logs | **Copy shown** or **Copy this entry** |

For logs from earlier runs, use **Settings → Data storage → Open log folder**. Logs survive restarts of the PC and the app, and are deleted after 14 days.

Logs retain details such as the sensor name and the times you used the app. See [Information in Logs](#information-in-logs) before sharing them.

### Known Limitations

- The tray menu uses the standard Windows appearance and does not follow the app's theme.
- Automated tests cannot establish sensor compatibility, recovery from sleep, long-running operation, or delivery into VRChat. These need checking with real hardware.

---

## Detailed Specifications

You do not need this section for everyday use. Refer to it for exact conditions and values.

In this section, "valid readings" excludes 0 bpm and readings for which the sensor explicitly reported no contact. A range written `[from, to)` includes the start time and excludes the end time.

### Sensor Connection

**Supported devices**: Devices that provide Heart Rate Measurement notifications (UUID `0x2A37`) through the Heart Rate Service (UUID `0x180D`).

**Order of connection attempts**

1. The verified device from the last successful connection. A direct connection is attempted even if scanning does not find it.
2. Devices advertising the standard heart-rate service, or registered in Windows with that service.

No manufacturer or model is favoured. A matching name alone, or an unverified saved address, never qualifies a device. After a disconnection, the app keeps trying the same device.

**Timing**

| Condition | Behaviour |
| --- | --- |
| No notification for 5 seconds | The heart rate on Live changes to "—" |
| No notification for 20 seconds | Disconnects, then retries if automatic reconnection is enabled |
| Length of one scan | About 8 seconds |
| Delay between retries | 5 seconds |

Pressing **Stop**, or being denied permission for Bluetooth discovery, halts the process without attempting a direct connection. Denied permission also stops automatic retries.

### Charts and History

- **Statistics**: The minimum, average, maximum, and count use valid readings only. For a selected interval, they use the original readings in `[from, to)`.
- **Live range**: Live shows up to 1 hour of readings held in memory and keeps the newest time at the right edge.
- **Aggregated display**: Over wide periods, readings are grouped. A line shows the average, and thin vertical lines show the minimum to maximum.
- **Wheel movement**: In History, each wheel notch moves by 10% of the time span. `Ctrl`+wheel zooms around the cursor.
- **Previous and Next**: These move by one time span. **Latest recordings** reloads the data before moving.
- **Time axis**: History shows the time and date (`yyyy/MM/dd`) on two lines.

**Monthly calendar**

- Choosing a day shows midnight to the following midnight in the PC's local time. Days on which daylight saving time changes need not last 24 hours.
- Days without recordings can also be chosen. Hover over a recorded day to see its number of valid readings. Counts cover only the displayed month.
- You can also press `Tab` to reach the calendar, then use the arrow keys and Enter.

**Find by date / time**

- Enter the date as `yyyy/MM/dd` or `yyyy-MM-dd` and the time as `HH:mm` or `HH:mm:ss`. Dates more than a year ago are accepted.
- The chart starts at the requested time and keeps the current time span.
- Times are in the PC's local time zone. A time skipped by daylight saving shows an error, and a repeated time uses the earlier occurrence.

### CSV Format

Files are UTF-8 with a BOM. They contain the original readings in `[from, to)` in time order, including 0 bpm and no-contact readings. Sleep labels are not included.

```csv
utc_time,local_time,bpm,contact,rr_ms,energy_kj,device,session
```

| Column | Contents |
| --- | --- |
| `utc_time` | UTC time in ISO 8601 format (e.g. `2026-10-31T05:30:00.0000000+00:00`) |
| `local_time` | Time in the current time zone as Gregorian `yyyy-MM-dd HH:mm:ss.fff`, regardless of the OS calendar and display settings |
| `bpm` | Heart rate (integer) |
| `contact` | `1` for contact, `0` for no contact, or empty if unknown |
| `rr_ms` | RR intervals in milliseconds |
| `energy_kj` | Energy expended in kJ |
| `device` | Device identifier string |
| `session` | Connection session identifier |

- **Export interval to CSV** is available only while an interval is selected. It exports the interval as it was when the save dialog opened.
- Overwriting database files (`heartrate.db`, `-wal`, `-shm`, `-journal`, and so on) is rejected.
- The app finishes writing a temporary file before replacing the destination, so the destination is never overwritten with partial content. A temporary file can remain if its clean-up fails.

### OSC Values

| Item | Accepted values | Default |
| --- | --- | --- |
| Destination | IPv4 or IPv6 address (no hostnames) | `127.0.0.1` |
| Port | 1–65535 | `9000` |
| Int parameter | A name that follows the rules below | `/avatar/parameters/VRCOSC/Heartrate/Value` |
| Float parameter | A name that follows the rules below | `/avatar/parameters/HRPercent` |
| Float conversion range | `0 <= minimum < maximum <= 65535` | 0–200 bpm |

- **Float conversion**: `clamp((bpm - minimum) / (maximum - minimum), 0.0, 1.0)`
- **Naming rules**: Use ASCII names under `/avatar/parameters/`. Spaces, `//`, and the wildcards `#*,?[]{}` are not allowed. Names without a leading `/` are prefixed with `/avatar/parameters/`. Int and Float must have different names.
- **What is sent**: Valid readings only. Values of 0 bpm or without contact are recorded but not sent.
- **Test transmission**: Accepts 1–65535 (default 80) and sends Int and Float once each using the saved settings.

### OSC Output on Timeout and Exit

Choose one of these under **Settings → Values & timeout behavior**.

| Option | Behaviour |
| --- | --- |
| Send fallback values on timeout (default) | Sends the fallback values once when no notification arrives within the set time |
| Keep last value | Sends nothing, leaving the receiver's last value unchanged |

**Fallback settings**

| Item | Range | Default |
| --- | --- | --- |
| Delay | 1–3600 seconds | 5 seconds |
| Int fallback | 0–255 | 0 |
| Float fallback | 0.0–1.0 | 0.0 |

**When fallback values are sent**

- Fallback values are sent as entered, without heart-rate conversion or limiting. They are not added to your recordings. The transmission status shows "Timeout fallback sent via UDP".
- This also applies before the first notification after launch and while the connection is stopped manually. Nothing is sent while OSC is disabled.
- Every notification, including 0 bpm and no contact, restarts the delay. Changing the PC's clock has no effect on it.
- Test transmissions do not restart the delay, so fallback values can replace a test value while readings are absent.
- Normal output resumes when a valid reading arrives.

**If sending fails**

The app shows the error and retries, starting after 1 second and doubling the delay up to 60 seconds. Each retry sends both Int and Float, because the Int value may already have gone out. Once sending succeeds, it is not repeated.

**When settings change**

- If the delay has already passed when settings are applied, the fallback values are sent afterwards.
- Changing and saving the fallback values while readings are absent sends the new values once. Saving unchanged settings does not resend them.
- Settings from older versions without this option use the default (send fallback values after 5 seconds). A saved option and delay are kept. If only the fallback values are missing, both are sent as 0.

**When the app exits**

- With either option, the app processes the notifications already received, then sends 0 to Int and Float once. It does not use the fallback values or add anything to your recordings.
- Nothing is sent if OSC is disabled, or if the close button only hides the app in the tray.
- A forced termination or crash cannot send these values.

### Sleep Recording

- **Reading the state**: The app reads OyasumiVR's [official address](https://github.com/Raphiiko/OyasumiVR/blob/develop/src-ui/app/services/osc-control/methods/sleep-mode.osc-method.ts), `/OyasumiVR/SleepMode`, every 2 seconds through OSCQuery. It never changes OyasumiVR's state.
- **Connection target**: Always `127.0.0.1`. With the default port of `0`, the app finds the ports on which the OyasumiVR process is listening.
- **Start and end**: An interval runs from the first time sleep mode is confirmed on until it is confirmed off.
- **Unconfirmed time**: If the state cannot be read, for example because of a communication error, the interval ends at the last confirmed time. **Unconfirmed time is never filled in as sleep.** Checking resumes automatically after recovery.
- **What splits an interval**: A gap of more than 10 seconds between checks (for example, while the PC is asleep), restarting this app, changing the integration target, or disabling integration.
- **Relation to readings**: Sleep labels and heart-rate readings are independent. Labels for times without readings can still be viewed and selected in History.
- **Integration status**: Shown in Settings and History. Errors are also written to the diagnostic log.

### Sleep Statistics

| Metric | Calculation |
| --- | --- |
| Average sleep duration | Total recorded time across days ÷ number of days with records |
| Average sleeping heart rate | Mean of valid readings in the included intervals, without weighting by sampling interval |
| Typical sleep hours | Median start and end times of each day's longest continuous record |

- **Not included in averages**: Days without records, intervals still being recorded, and excluded intervals. Days without records are not counted as zero hours.
- **How intervals are counted**: Intervals that cross the edge of the summary period count only for the part inside it. Overlapping intervals are not counted twice.
- **Without heart-rate data**: The average heart rate shows "—". The number of days included is shown separately for sleep and heart rate.
- **Reading typical sleep hours**: These can differ from reality on days with naps or records split by communication gaps. Check them alongside the bars in **Rhythm**.

**Sleep day start**

By default, a day runs from midnight to midnight. Choose any hour from 00:00 to 23:00 under **Settings → OyasumiVR integration → Sleep day starts at**. Each day is labelled with the date on which it starts. When a chart crosses into another date, an emphasised vertical line marks midnight.

**Working with sleep labels**

- In **Rhythm**, use `Tab` to focus the chart and the arrow keys, Home, and End to move between intervals.
- Cancel a deletion with **Cancel** or `Esc`.
- A label still being recorded cannot be deleted.
- Labels excluded from averages in earlier versions stay excluded. There is no action to exclude or include labels.
- Manual notes from earlier versions remain in the database but are not displayed.

### Retention and Automatic Deletion

- Checks run at startup, after the retention period changes, and every minute while the app is running.
- Readings older than 24 hours × the number of days are deleted. Large deletions proceed in small batches, so recording and OSC output continue.
- Sleep labels that end at or before the cutoff are deleted. Labels that cross it keep their original times.
- Settings from older versions without a retention period are treated as Unlimited.

### Database and Saving on Exit

- The database uses SQLite in WAL mode with `FULL` synchronisation. Its tables are `readings` (readings), `sleep_intervals` (sleep labels), and `sleep_management` (management data).
- A dedicated index of valid readings speeds up statistics and charts. For a database from an older version, it is built once at first launch. This can briefly delay startup and adds roughly 15% to the file size.
- On exit, the app waits for received readings to be saved and for any CSV export in progress to finish. A large export can delay exit.
- A crash or sudden power loss can lose readings still waiting to be saved.

### Settings Recovery

If settings cannot be loaded, the app shows a warning and starts with OSC disabled.

- Until **Save & apply** succeeds, automatic saving of settings is suspended and the original `settings.json` and `settings.json.bak` are kept. Theme changes made from the top of the window during this time are not saved.
- The first save after recovery also keeps the existing backup. Normal behaviour then resumes.

**Restoring from the backup**

1. Exit the app from the tray.
2. Copy `settings.json` and `settings.json.bak` somewhere safe.
3. Copy a valid `settings.json.bak` to `settings.json`. Leave the backup in place rather than moving or renaming it.
4. Start the app.

### Updates

- The GitHub Releases API is asked for the newest final release. Prereleases are not offered.
- A failed automatic check is only logged. A failure is shown on screen only after **Check now**. Automatic checks do not run while settings cannot be loaded.
- Saving with automatic checks newly turned on, or saving over settings that could not be loaded, checks once right away.
- The release notes are shown formatted from their Markdown (headings, lists, bold, code, quotes, GitHub alerts, tables and more). Links and images show only their text, and HTML tags are removed; use **Open release page** to see the release on GitHub.
- The downloaded ZIP is used only if it matches the size and SHA-256 published by GitHub and the EXE inside has the same version as the release. A release without this information is offered for manual update only.
- This detects damaged or substituted files. The EXE is not code-signed, however, so a compromise of the publisher's GitHub account itself would not be detected.
- The running EXE is renamed with `.old` added, and the new EXE takes its place. The previous version is put back if the replacement fails or the new EXE cannot be started. Problems after it has started are not rolled back automatically.
- The `.old` file is kept as the previous version until the next update.
- Only the EXE is replaced. The packaged READMEs are not updated.
- The app restarts with the same data folder after received readings are saved and any CSV export in progress has finished.

### Diagnostic Logs

**What is logged**

- App startup and exit
- Sensor discovery, connection, disconnection, and reconnection
- The start of recording, and storage errors
- The start of OSC transmission, fallback values sent, and OSC errors
- OyasumiVR integration status
- History, CSV export, and settings errors
- The results of checking for and installing updates

**Format**

- Each line has the form "time (Gregorian, with UTC offset) [level] [category] message". The level is `DEBUG`, `INFO`, `WARNING`, or `ERROR`. Files are UTF-8 with a BOM.
- Messages in the log files are in English regardless of the display language. The **Logs** screen shows and copies them in the display language, and existing entries switch with it. Error text returned by Windows or .NET may remain in the Windows language. Exception details follow on indented lines.
- While the same storage or OSC error continues, only its first occurrence is logged. The number of failures is logged on recovery.

**Storage and deletion**

- When a file reaches 10 MB, logging continues in a numbered file such as `app-YYYY-MM-DD.1.log`.
- Files older than 14 days, and the oldest files beyond about 50 MB in total, are deleted automatically. This is independent of the retention period for readings.
- While files cannot be written, the latest 250 entries stay in memory and are saved once writing works again. They are lost if the app exits first. **Open log folder** retries the save and shows an error in Settings if it fails. The **Logs** screen also shows an error while files cannot be written.
- The **Logs** screen shows the latest 2000 entries since startup. Viewing, searching, and filtering never change the log files.
- The `connection.log` file from earlier versions is no longer used. It is not deleted automatically, so delete it yourself if you do not need it.

### Information in Logs

| Information | Treatment |
| --- | --- |
| Received heart rates | Never logged |
| Bluetooth addresses | Masked except for the last four digits |
| Windows user folder names | Fully masked |
| Heart-rate sensor names | Kept as they are |
| OSC destination and parameter names | Kept as they are |
| Times the app was used and OyasumiVR sleep mode changed | Kept as they are |

---

## Disclaimer

- **Not for Medical Use**: This application is not a medical device and is not intended to diagnose, treat, or prevent any disease or to assess health conditions. Do not use the heart rate, average sleeping heart rate, sleep duration, or any other displayed or recorded value for medical decisions. Consult a medical professional if you feel unwell.
- **Measurement Accuracy**: Heart rate values are recorded and displayed as received from the sensor. Their accuracy depends on the sensor, how it is worn, and connection quality; this application does not guarantee their accuracy or completeness. Sleep labels reflect OyasumiVR's sleep mode state and do not determine or guarantee actual sleep.
- **No Warranty**: This application is provided "as is", without warranty of any kind, express or implied, including merchantability, fitness for a particular purpose, uninterrupted operation, or reliable storage and transmission of data.
- **Limitation of Liability**: To the maximum extent permitted by law, the author accepts no liability for any damages arising from the use of or inability to use this application, including but not limited to data loss or corruption, undelivered or incorrect OSC transmissions, malfunctions of devices or software, and decisions about health. Use this application at your own risk.
- **Unofficial Tool**: This is an unofficial tool and is not affiliated with, endorsed by, or sponsored by VRChat, OyasumiVR, the Bluetooth SIG, or any sensor manufacturer. Product and service names mentioned are trademarks or registered trademarks of their respective owners.

## Data Handling

- **Local Storage Only**: Heart rate readings, sleep labels, settings, and diagnostic logs are stored only in the data folder on this PC (normally `%LOCALAPPDATA%\HeartRateMonitor\`). The application does not send this data to the author or any third-party server, and does not collect usage telemetry.
- **Stored Information**: Readings such as timestamps and heart rate, sleep labels, application settings, the name, Bluetooth address, and device ID of the previously connected sensor, and diagnostic logs about connection, recording, and transmission. The database and settings files are not encrypted, so anyone with access to the PC can read them.
- **Data Sent Outside the Application**: When OSC output is enabled, heart rate values are sent over UDP to the configured destination (by default `127.0.0.1:9000` on the same PC). If you change the destination to another PC or network address, heart rate values travel over the network unencrypted. The OyasumiVR integration only reads the sleep mode state from OyasumiVR on the same PC (`127.0.0.1`) and does not send heart rate values.
- **Connections to GitHub**: The application connects to GitHub to check for and download new versions. It does not send heart rates, sleep records, settings, or other data, but GitHub necessarily receives your IP address and the application version. Automatic checks are on by default and can be turned off in **Settings → Updates**. While they are off, the application connects only when you press **Check now** or **Update & restart**.
- **Your Responsibility**: You are responsible for storing, sharing, and deleting exported CSV files, folder backups, and diagnostic logs. Heart rate and sleep records are personal health-related information; review them before giving them to anyone else.

## Licence

This application is released under the [MIT License](LICENSE).

---

## For Developers

### Build Requirements

- x64 Windows 10 / 11 and .NET Framework 4.8
- .NET SDK (for the Roslyn compiler)
- Windows SDK (for its metadata)

The UI uses WPF, communication uses the Windows WinRT BLE APIs, and the database uses the `winsqlite3.dll` supplied with the OS. There are no NuGet packages.

### Building and Testing

Exit any running copy of the app from the tray, then run this from the repository root. Always include `-Test`.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Test
```

Output goes directly under `artifacts/` and overwrites the previous build.

| File | Contents |
| --- | --- |
| `HeartRateMonitor.exe` | The app, which runs on its own |
| `README.md`, `README.en.md` | Packaged documentation |
| `HeartRateMonitor-win-x64.zip` | Distribution ZIP containing the EXE and both READMEs |

**SDK selection**

- The compiler comes from the SDK that `dotnet` on PATH selects within the repository (`tools/resolve-build-sdk.ps1`). Preview versions and `global.json` follow the .NET CLI.
- The newest installed UnionMetadata from the Windows SDK is used (`tools/resolve-windows-metadata.ps1`). Versions are compared numerically and Facade metadata is excluded. The older SDK layout directly under `UnionMetadata` is also supported.

### Automated Tests

`tests/Tests.cs` runs the suites in `tests/Tests.*.cs` in order, with no external packages or hardware. They cover notification parsing, connection control, OSC, settings, SQLite and CSV, retention, history, and analysis.

`build.ps1 -Test` also runs `tests/build-sdk.ps1`, which checks .NET SDK discovery, and `tests/build-metadata.ps1`, which checks Windows SDK selection.

### Verifying the UI

After changing the UI, run both of these on an interactive Windows desktop.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\ui-smoke.ps1
.\artifacts\HeartRateMonitor.exe --data-dir .\artifacts\logs\verification\render --smoke-test
```

- `tests/ui-smoke.ps1`: Uses temporary data labelled `ISOLATED UI TEST` to exercise screen switching, sliders, the calendar, the sleep screen, saving settings, language switching, and tray residency.
- `--smoke-test`: Renders each screen in Japanese and English with the light, dark, and Windows-matched themes, and writes PNGs and `smoke-checks.txt`.

**Launch option notes**

- `--data-dir <path>` changes where data is stored. Because `--smoke-test` saves test settings, always give it a folder other than the normal data location. The app refuses to start if the option is omitted or points to the normal location.
- Windows 8.3 short paths count as the same location as their long form. A short path cannot be used to select the normal location or to start a second instance on the same data folder.
- A missing `--data-dir` value, a repeated `--data-dir`, or an unknown argument causes a startup error.

### Bluetooth Hardware Diagnostic

`-Diagnostic` builds and runs `BluetoothDiagnostic.exe`, which uses the real Bluetooth adapter.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Test -Diagnostic
```

It lists both devices and heart-rate services, trying each even if the other fails. An error or cancellation returns exit code 1 and fails the build. Finding nothing without an error is not a failure.

### Where Generated Files Go

| Location | Purpose |
| --- | --- |
| Directly under `artifacts/` | The latest development build; do not create directories such as `artifacts/dev-*` |
| `artifacts/logs/` | Logs and verification files |
| `artifacts/backups/` | Repository maintenance backups |
| `artifacts/versions/version-X.Y.Z/` | Finalised versions, created only when explicitly instructed |
| `artifacts/versions/version-0.0.0/` | Legacy artefacts of unknown version |

Building and verifying never change the product version. The current product version is `0.24.0`.

### Code Structure

| Component | Responsibility |
| --- | --- |
| `BluetoothMonitor`, `GattAccess`, `AutoConnector` | BLE communication, discovery, and reconnection |
| `RecordingEngine` | Accepting received data and coordinating recording and transmission |
| `Store` (including its partial files) | Persistence, history and sleep intervals, and CSV export |
| `OscSender` | Building and sending OSC packets |
| `UpdateService`, `UpdateRelease`, `UpdateDownload` | Checking for, downloading, and verifying new versions, and replacing the EXE |
| `ReleaseNotes` | Reading release-note Markdown for display |
| `AppLog`, `LogRedaction` | Storing, rotating, and deleting diagnostic logs, and masking personal information |
| `LogMessage`, `LogRecord`, `LogFilter`, `LogRow` | Data and filtering for the diagnostic logs shown on the **Logs** screen |
| `MainWindow.*` | Display and interaction |
