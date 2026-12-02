# PC Vitals

*The Windows app of [Vitals](../README.md). The Mac app is in [mac/](../mac/README.md).*

A tiny CPU and memory gauge for the Windows taskbar. The Windows sibling of [Mac Vitals](../mac/README.md): it lives in the notification area and, if you like, in one corner of your screen, and never gets in the way.

> The pictures below are **mockups** drawn from the app's own layout code. They will be replaced with real Windows screenshots.

<p>
  <img src="../docs/windows/gauge.png" width="220" alt="The floating gauge in its three states: green dot (normal), blue dot (warm), red dot (hot)">
</p>
<img src="../docs/windows/tray.png" width="420" alt="Windows 11 notification area with the PC Vitals gauge icon and the optional numbers 14 (CPU %) and 18 (GB of memory in use)">

<img src="../docs/windows/panel.png" width="380" alt="The details panel: CPU and memory gauges, a 3-minute history chart, the memory split, memory load, commit and uptime, the top apps, and the optional temperature card switched off">

- **Outer ring:** CPU use
- **Inner ring:** memory in use
- **Centre dot:** green when normal, blue when memory load is high, red when critical
- **Optional extra:** temperatures, off by default (see [Temperatures](#optional-temperatures))

## Features

- Live two-ring gauge in the notification area. Click it for the details panel, right-click for the menu.
- One tray icon, so there's only one to keep on the taskbar. It can show numbers instead of the rings: CPU %, memory in use (GB) and temperature, each marked in its own colour
- Floating gauge in any screen corner, always on top: the 64 px rings, or a pill like the Mac menu bar item, with a small gauge and the numbers (`13% · 19.1G · GPU 40°`). Clicks pass straight through it, and it fades away when your pointer moves over it.
- Details panel: CPU and memory gauges, a 3-minute history chart, Task Manager–style memory split (in use, modified, cached, free), memory load, committed memory, uptime, and your busiest apps by CPU or memory
- Follows Windows' light or dark mode, and stays sharp at any display scaling
- Open at Login, as a normal user
- No window in the taskbar and nothing in Alt+Tab
- Reads CPU and memory straight from Windows APIs, with no admin rights needed, and refreshes every 2 seconds
- Windows 10 and 11, x64 and Arm64

## Install

1. Download **PCVitals-x.y.z-win-x64.zip** from the [latest release](https://github.com/MartinMRM34/vitals/releases/latest). (On a Snapdragon / Arm PC, take **win-arm64**.)
2. Right-click the zip → **Extract All…** and put the folder somewhere permanent, for example `%LOCALAPPDATA%\PC Vitals` or `C:\Program Files\PC Vitals`.
3. Double-click **PCVitals.exe**. PC Vitals is free and not signed with a paid certificate, so Windows SmartScreen says *"Windows protected your PC"*. Click **More info → Run anyway**. You only do this once.
4. Windows 11 puts new tray icons under the **^** arrow next to the clock at first. To keep PC Vitals visible, see [Keep it on the taskbar](#keep-it-on-the-taskbar).

The floating gauge appears in the top-right corner. Everything else is in the right-click menu.

**Smaller download:** `PCVitals-x.y.z-win-x64-small.zip` is about 2 MB instead of 45 MB, but needs Microsoft's [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (`winget install Microsoft.DotNet.DesktopRuntime.10`).

### Keep it on the taskbar

Windows 11 puts every new tray icon in the hidden-icons panel under the **^** arrow next to the clock, and apps aren't allowed to move themselves out of it. So the first time you run PC Vitals, click **^** to find it. Then pick one of these:

- **Drag it out:** drag the PC Vitals icon from the **^** panel onto the taskbar, next to the clock.
- **Or use Settings:** open **Settings → Personalization → Taskbar → Other system tray icons** and turn on **PC Vitals**.

PC Vitals has just one tray icon, so you only do this once. Windows remembers your choice, also after restarts and PC Vitals updates, and when you switch the icon between the gauge and numbers.

| The icon shows | When |
|---|---|
| Two rings | Normally: outer ring CPU, inner ring memory. A small dot appears in the middle when something runs warm (blue) or hot (red). |
| One big number with a coloured line under it | One value is on under **Numbers in Taskbar Icon**: purple line for CPU %, teal for memory in use (GB), green, blue or red for temperature (°C) |
| Two or three small numbers, one per row | Two or three values are on. The coloured mark on the left of each row says which is which: purple CPU %, teal memory (GB), and green, blue or red temperature (°C). |

Left-click the icon for the details panel. Hover over it for every reading, for example *"CPU 14%  ·  RAM 23.2 of 31.7 GB"*.

### Check a download is genuine

Every release is built by GitHub Actions from the tagged source and comes with a signed build-provenance attestation. With the [GitHub CLI](https://cli.github.com):

```bash
gh attestation verify PCVitals-<version>-win-x64.zip --repo MartinMRM34/vitals
```

Each release also lists SHA-256 checksums in `SHA256SUMS.txt`. In PowerShell: `Get-FileHash PCVitals-<version>-win-x64.zip`.

## Using it

| Menu item | What it does |
|---|---|
| Open Details… | The details panel (same as left-clicking the icon). Esc or clicking elsewhere closes it. |
| Show Floating Gauge | Shows or hides the gauge |
| Gauge Position | Top right, top left, bottom right or bottom left |
| Gauge Style | **Circles** (the round gauge) or **Pill with Numbers**: a small gauge followed by CPU %, memory in use (GB) and, once temperatures are on, °C, like the Mac menu bar |
| Numbers in Taskbar Icon | Shows CPU %, memory in use (GB) and, once temperatures are on, °C inside the tray icon instead of the rings. Pick one, two or all three; it stays one icon. |
| Temperature (optional) | Off (the default), Auto, CPU, GPU, SSD or Board. See below. |
| Show CPU Temperature… | Shown while temperatures are on but the CPU can't be read; explains how to fix that |
| Open at Login | Starts PC Vitals as a normal user when you sign in |
| Restart as Administrator | Only needed for CPU, board and SSD temperatures. Asks for permission (UAC) and lasts until you quit. |

## About the readings

- **CPU** is the share of all cores in use over the last 2 seconds, split into user and system (kernel) time, from `GetSystemTimes`.
- **Memory in use** matches Task Manager's "In use": everything that isn't free, cached (standby) or waiting to be written to disk (modified).
- **Memory load** is Windows' own figure: Normal below 85 %, High from 85 %, Critical from 95 %.
- **Committed** is memory promised to programs, against the limit of RAM plus page file.
- **Top apps** covers every process, including system ones, read in one call the way Task Manager does. Processes with the same name are added together. CPU is a share of all cores, like Task Manager.

## Optional: temperatures

PC Vitals is about CPU and memory. Temperatures are an extra you can turn on: choose **Temperature (optional) → Auto** in the menu, or click the line at the bottom of the details panel. Then the panel gets a temperature card with a source picker (Auto, CPU, GPU, SSD, Board, Off) and fan speeds. The centre dot also turns blue or red when the chosen sensor runs warm or hot, and you can add °C to the numbers in the tray icon.

The readings come from [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor), which is built in:

- **GPU** temperatures (NVIDIA, AMD and Intel Arc) come from the graphics driver and work as a normal user.
- **CPU, motherboard and most SSD** sensors sit behind hardware registers that Windows only lets a driver read. PC Vitals uses **PawnIO**, a free, open-source, signed driver that LibreHardwareMonitor and FanControl also use. Install it once, then choose **Restart as Administrator** from the menu:

  ```powershell
  winget install namazso.PawnIO
  ```

- The dot turns blue at the first number and red at the second:

  | Sensor | Blue | Red |
  |---|---|---|
  | CPU | 80 °C | 95 °C |
  | GPU | 78 °C | 88 °C |
  | SSD | 60 °C | 70 °C |
  | Board | 55 °C | 70 °C |

- When temperatures are **Off**, PC Vitals doesn't read any sensors.
- **Each session.** Open at Login always starts PC Vitals as a normal user, where GPU temperatures work. CPU and board temperatures need **Restart as Administrator** each session; PC Vitals never starts itself as administrator without asking, because a program that starts elevated without a UAC prompt can be hijacked through per-user settings that any program can change.
- **While running as administrator** PC Vitals writes nothing to disk: settings you change last until you quit, and nothing goes to the error log. Links (Website, About PawnIO) are copied to the clipboard instead of opening your browser as administrator.
- **Upgrading from 0.1.0?** Version 0.1.0 could create a scheduled task that started PC Vitals as administrator at sign-in. Turn **Open at Login** off and PC Vitals offers to remove that task (Windows asks for permission once).

## Security

- No network access. No admin rights unless you choose Restart as Administrator, and never at sign-in.
- As administrator it writes no files and opens no browser windows (links are copied instead).
- The only program it runs is `schtasks.exe`, from System32, to find and remove the old 0.1.0 logon task.
- Not code-signed (no paid certificate), which is why SmartScreen asks once. Releases are verifiable with the attestation above.
- Settings and an error log (if anything goes wrong) live in `%APPDATA%\PC Vitals`.

Found a problem? Please open an issue, and attach `%APPDATA%\PC Vitals\error.log` if there is one.

## Build from source

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (the exact version is pinned in `global.json`; packages are pinned with hashes in `packages.lock.json`). It builds on Windows, macOS or Linux (the app itself runs on Windows only).

```bash
git clone https://github.com/MartinMRM34/vitals.git
cd vitals/windows
dotnet run --project src/PCVitals          # Windows: build and start it
./scripts/publish.sh                       # → dist/PCVitals-<version>-win-x64.zip, -win-arm64.zip, -win-x64-small.zip
```

`scripts/make-icon.sh` and `scripts/make-mockups.sh` redraw the icon and the README pictures (macOS, with Chrome).

## License

[MIT](../LICENSE). Includes LibreHardwareMonitorLib (MPL-2.0); see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
