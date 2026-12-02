# Vitals

**Your computer's CPU and memory use at a glance**, with no need to open Activity Monitor or Task Manager. Vitals sits in the menu bar on a Mac or the taskbar on Windows, and as a tiny gauge in one corner of your screen. It stays out of the way.

<p>
  <img src="docs/mac/gauge.png" width="84" alt="The floating gauge: outer ring CPU, inner ring memory, a green dot in the centre">
  &nbsp;&nbsp;
  <img src="docs/mac/menubar.png" width="96" alt="Mac menu bar readout: 18% CPU · 38.6 GB memory used">
  &nbsp;&nbsp;
  <img src="docs/windows/pill.png" width="138" alt="PC Vitals floating gauge in pill style: 7% · 11.5G · 46°">
  &nbsp;&nbsp;
  <img src="docs/windows/tray.png" width="258" alt="Windows 11 taskbar corner with the single PC Vitals gauge icon next to the clock">
</p>

Free and open source (MIT). No account, no network access, no tracking.

## Download

| Your computer | Get it |
|---|---|
| **Mac**: Apple silicon or Intel, macOS 14 or later | `brew install --cask martinmrm34/tap/mac-vitals`, or the **MacVitals .dmg** from the [latest release](https://github.com/MartinMRM34/vitals/releases/latest) |
| **Windows PC**: Intel or AMD, Windows 10 or 11 | **PCVitals …-win-x64.zip** from the [latest release](https://github.com/MartinMRM34/vitals/releases/latest), extract it, then run `PCVitals.exe` |
| **Windows on Arm** (Snapdragon) | **PCVitals …-win-arm64.zip** from the [latest release](https://github.com/MartinMRM34/vitals/releases/latest) |

Vitals is free, so it isn't signed with a paid Apple or Microsoft certificate, and your computer asks once the first time you open it:
- **Mac:** open **System Settings → Privacy & Security** and click **Open Anyway**. Homebrew installs skip this step.
- **Windows:** when SmartScreen appears, click **More info → Run anyway**. Windows 11 then puts PC Vitals under the **^** arrow next to the clock, because new tray icons always start hidden there. PC Vitals has one tray icon: drag it from **^** onto the taskbar, or turn on **PC Vitals** under **Settings → Personalization → Taskbar → Other system tray icons**. Windows remembers this. [More on the taskbar icon](windows/README.md#keep-it-on-the-taskbar).

## What you get

- **CPU and memory, always visible:** a live gauge in the menu bar or taskbar, with optional numbers (`18% · 38.6G`). On Windows it's a single tray icon, and the floating gauge shows the numbers in its pill style.
- **A floating gauge:** the outer ring is CPU, the inner ring is memory, and the centre dot turns blue, then red, when your computer is under strain. Clicks pass through it, and it fades when your pointer comes near. On Windows it can also be a pill with the numbers, like the Mac menu bar.
- **A details view:** a 3-minute history, a memory breakdown (like Activity Monitor's or Task Manager's), memory pressure, and your busiest apps by CPU or memory.
- **Light on your computer:** it reads system counters every 2 seconds and barely registers in its own CPU list.
- **Temperature, if you want it:** an optional extra. On a Mac you can pick chip, body, SSD or GPU. On Windows it's off by default. GPU temperatures work as they are; for CPU, motherboard and SSD, install the free PawnIO driver and PC Vitals' optional [Sensor Helper](windows/README.md#optional-temperatures), so PC Vitals never has to run as administrator.

Details for each app:
- **[Mac Vitals](mac/README.md):** menu bar app, Swift and SwiftUI
- **[PC Vitals](windows/README.md):** taskbar app, C# and .NET

## Check a download is genuine

Every release is built by GitHub Actions from the tagged source, and each file comes with a signed build-provenance attestation. With the [GitHub CLI](https://cli.github.com):

```bash
gh attestation verify <downloaded file> --repo MartinMRM34/vitals
```

Each release also lists SHA-256 checksums in `SHA256SUMS.txt`.

## Repository layout

| Folder | What's in it |
|---|---|
| [`mac/`](mac) | The Mac app. Build it with `mac/scripts/build-app.sh` |
| [`windows/`](windows) | The Windows app. Build it with `windows/scripts/publish.sh` (needs the .NET 10 SDK) |
| [`release-notes/`](release-notes) | Notes for every release |
| `VERSION` | One version number, shared by both apps |

Found a problem or have an idea? Please [open an issue](https://github.com/MartinMRM34/vitals/issues).

## License

[MIT](LICENSE). The Windows app includes LibreHardwareMonitorLib and related libraries (MPL-2.0); see [windows/THIRD-PARTY-NOTICES.md](windows/THIRD-PARTY-NOTICES.md).
