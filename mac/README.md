# Mac Vitals

*The Mac app of [Vitals](../README.md). The Windows app is in [windows/](../windows/README.md).*

See your Mac's CPU and memory use at a glance, without opening Activity Monitor. Mac Vitals lives in the menu bar and in one corner of your screen, and never gets in the way.

<p>
  <img src="../docs/mac/gauge.png" width="84" alt="The floating gauge: outer ring CPU, inner ring memory, green dot">
  &nbsp;&nbsp;
  <img src="../docs/mac/menubar.png" width="96" alt="Menu bar readout: 18% CPU · 38.6 GB memory used">
</p>

<img src="../docs/mac/details.png" width="330" alt="The details window with CPU and memory gauges, a 3-minute history, the memory breakdown, memory pressure and swap">

- **Outer ring:** CPU use
- **Inner ring:** memory in use
- **Centre dot:** green when all is well, blue when memory pressure or heat is rising, red when the Mac is struggling
- **Optional extra:** a temperature reading (chip, body, SSD, or GPU with [macmon](https://github.com/vladkens/macmon)) if you want one

## Features

- Floating 64 pt gauge in any screen corner, on every desktop and over full-screen apps
- Clicks pass straight through it, and it fades away when your pointer moves over it
- Live mini gauge in the menu bar, with optional numbers (`13% · 27.6G`, plus a temperature if you turn one on)
- Details window: CPU and memory gauges, a 3-minute history chart, Activity Monitor–style memory breakdown, memory pressure, swap and load, and your busiest apps by CPU or memory
- Optional temperature readings and fan speeds
- Open at Login
- Menu bar only: no Dock icon, nothing in the app switcher
- Reads the kernel directly, with no admin password. It refreshes every 2 seconds and is about 2 MB on disk
- Universal: Apple silicon and Intel, macOS 14 Sonoma or later

## Install

### With Homebrew

```bash
brew install --cask martinmrm34/tap/mac-vitals
```

That's it: the cask clears macOS's download quarantine for you, so there is no "Open Anyway" step. Update later with `brew upgrade --cask mac-vitals`.

### Manually

1. Download **MacVitals-x.y.z.dmg** from the [latest release](https://github.com/MartinMRM34/vitals/releases/latest).
2. Open it and drag **Mac Vitals** into **Applications**.
3. Open Mac Vitals. macOS will say it can't check the app for malicious software, because Mac Vitals is free and not signed with a paid Apple Developer ID. Click **Done**.
4. Open **System Settings → Privacy & Security**, scroll down to the message about Mac Vitals and click **Open Anyway**. Confirm with your password, then click **Open**.

You only do this once. If you prefer the Terminal, this does the same:

```bash
xattr -dr com.apple.quarantine "/Applications/Mac Vitals.app"
```

The gauge appears in the top-right corner, and its icon appears in the menu bar. Everything else is in that menu.

### Check a download is genuine

Every release is built by GitHub Actions from the tagged source and comes with a signed build-provenance attestation. With the [GitHub CLI](https://cli.github.com):

```bash
gh attestation verify MacVitals-<version>.dmg --repo MartinMRM34/vitals
```

Each release also lists SHA-256 checksums in `SHA256SUMS.txt`.

## Using it

| Menu item | What it does |
|---|---|
| Show Floating Gauge (⌘G) | Shows or hides the gauge |
| Gauge Position | Top right, top left, bottom right or bottom left |
| Show Numbers in Menu Bar | Adds `CPU% · GB used` next to the menu bar icon |
| Open Details… (⌘D) | The full window with history, memory breakdown and top apps |
| Temperature Sensor | Choose which temperature the menu bar and centre dot follow: Chip, Graphics, Body or SSD. Shows every reading and the fan speeds |
| Open at Login | Starts Mac Vitals when you log in |

## About the readings

- **CPU** is the share of all cores in use over the last 2 seconds, split into user and system time.
- **Memory used** is app memory + wired + compressed, the same as Activity Monitor's "Memory Used". Cached files are not counted, because macOS frees them the moment an app needs the space.
- **Thermal state** is macOS's own level (Normal, Fair, Serious, Critical), the one it uses to decide when to slow the chip down.
- **Temperatures in °C.** macOS shares three sensor groups with any app, no password needed, and Mac Vitals reads them directly:

  | Sensor | What it is | Blue (warm) from | Red (hot) from |
  |---|---|---|---|
  | Chip (CPU) | The hottest of the chip's die sensors | 80 °C | 95 °C |
  | Body | The battery sensor, which sits under the palm rest and trackpad, so it follows how warm the case feels | 40 °C | 45 °C |
  | SSD | The internal storage | 60 °C | 70 °C |
  | Graphics (GPU) | Needs macmon, see below | 80 °C | 95 °C |

  Body is the default (Macs without a battery fall back to Chip). Pick another under **Temperature Sensor** in the menu, or click a row in the details window. Your choice shows in the menu bar numbers and colours the centre dot. The aluminium case is the Mac's heat sink, so a warm body reading under load is normal; charging also warms it.
- **GPU temperature and fan speeds (optional).** macOS keeps these for admin tools. The free, open-source [macmon](https://github.com/vladkens/macmon) reads them without a password. Install it and Mac Vitals picks it up automatically (open the menu once, or relaunch):

  ```bash
  brew install macmon
  ```

  Mac Vitals runs one `macmon pipe` process, which reports every 2 seconds, only while GPU is the chosen sensor or the details window is open. macmon reads Apple silicon sensors only, so it isn't offered on Intel Macs.
- **Top apps** lists your own apps. macOS only lets admin tools read system processes such as WindowServer.

## Security

- No network access, no admin rights, no entitlements, no third-party libraries. Hardened runtime is on.
- Not sandboxed, because the sandbox would stop it reading other apps' CPU and memory use.
- The optional macmon helper is only run from Homebrew's install folder, after checking the owner and permissions of the binary and every folder above it in the Cellar.
- The temperature sensors' private macOS functions are looked up at run time. If a future macOS removes one, temperatures disappear instead of the app failing to open.
- Not notarized (no paid Apple Developer ID), which is why macOS asks you to allow it once. Releases are verifiable with the attestation above.

Found a problem? Please open an issue.

## Build from source

Needs Xcode 16 or later (or the Swift toolchain) on macOS 14+.

```bash
git clone https://github.com/MartinMRM34/vitals.git
cd vitals/mac
./scripts/build-app.sh          # → build/Mac Vitals.app, dist/MacVitals-<version>.dmg and .zip
open "build/Mac Vitals.app"
```

For quick iteration, `swift run` starts it straight from the package.

## License

[MIT](../LICENSE)
