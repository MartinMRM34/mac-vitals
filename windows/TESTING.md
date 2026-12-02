# Testing PC Vitals on the Windows PC

PC Vitals was written and cross-compiled on a Mac, so **nothing in it has run on Windows yet**. This checklist is the first real run. Test PC: i7-13700K, RTX 5070, 32 GB, Windows 11 Pro.

Tick each box. When something fails, note what you saw and attach `%APPDATA%\PC Vitals\error.log` if it exists (paste `%APPDATA%\PC Vitals` into Explorer's address bar).

## 0. Get a build onto the PC

Pick one:

- **A. GitHub Actions build (after the code is pushed).** Repo → Actions → **Build** → latest run → download the **PCVitals-test-build** artifact → extract → you get the three zips.
- **B. Copy from the Mac.** On the Mac run `./scripts/publish.sh` (needs `~/.dotnet/dotnet`, or `DOTNET=~/.dotnet/dotnet ./scripts/publish.sh`), then copy `dist/PCVitals-0.1.0-win-x64.zip` over (USB stick, AirDrop to phone, cloud drive…).
- **C. Build on the PC.** `winget install Microsoft.DotNet.SDK.10`, clone the repo, then `dotnet run --project src/PCVitals`.

Then: right-click the zip → **Extract All…** → into `%LOCALAPPDATA%\PC Vitals`.

## 1. First start

- [ ] Double-click `PCVitals.exe`. SmartScreen shows *"Windows protected your PC"* → **More info → Run anyway** works.
- [ ] Starts within ~2 seconds (the self-contained exe unpacks on first start).
- [ ] A floating gauge appears in the **top-right corner**, below nothing and clear of the taskbar.
- [ ] The gauge icon is in the tray, or in the `^` overflow. Turn it on in **Settings → Personalization → Taskbar → Other system tray icons → PC Vitals** and confirm it stays on the taskbar.
- [ ] Starting `PCVitals.exe` a second time does nothing (no second icon).
- [ ] Task Manager shows **PCVitals** using under ~1 % CPU and under ~100 MB memory after a minute.

## 2. Tray icon

- [ ] The two rings are white on the dark taskbar and readable at your display scaling (check 100 %, 125 %, 150 % if you can: Settings → System → Display → Scale).
- [ ] Outer ring follows CPU: start a heavy job (e.g. a game, a build, or `winsat cpuformal` in an admin terminal) and watch it grow within 2–4 seconds.
- [ ] Inner ring follows memory, roughly Task Manager → Performance → Memory "In use" ÷ total.
- [ ] Hover: tooltip reads `PC Vitals` / `CPU 12% · RAM 17.6 of 31.8 GB`, with no temperature (temperatures are off by default).
- [ ] Switch Windows to **light** mode (Settings → Personalization → Colors → Light). The icon turns black on the light taskbar within a few seconds. Switch back.
- [ ] Right-click menu opens, looks dark (in dark mode), and every item does what its name says.
- [ ] There is exactly one PC Vitals tray icon, always the two-ring gauge, easy to spot even when CPU and memory are low. The tooltip lists every reading.
- [ ] If you had pinned the icon to the taskbar with an older version, it is still pinned after updating.
- [ ] **Quit PC Vitals** removes the icon immediately (no ghost icon left until you hover).

## 3. Details panel

- [ ] Left-click the tray icon: the panel opens just above the taskbar near the icon, with rounded corners, and takes focus.
- [ ] Click the icon again: it closes (and does not instantly reopen).
- [ ] Click anywhere else, or press **Esc**: it closes.
- [ ] Header shows `Intel Core i7-13700K · 32 GB · Windows 11 Pro <version>`.
- [ ] Order is CPU and memory first: gauges, history, memory, chips, top apps. The last card is a one-line **Temperature · optional — Off** (nothing is read from sensors by default).
- [ ] CPU gauge and % match Task Manager within a few points. The user/system split looks plausible.
- [ ] Memory gauge: "17.6 GB of 31.8 GB in use" matches Task Manager → Memory → In use.
- [ ] **Last 3 minutes** chart fills from the right over time and keeps both lines; the CPU spike from section 2 shows.
- [ ] Memory card: In use / Modified / Cached / Free add up to about the total, and match Task Manager's memory composition bar (hover it in Task Manager).
- [ ] Memory load, Committed (vs Task Manager → Committed) and Uptime (vs Task Manager → CPU → Up time) are right.
- [ ] **Top apps** lists your busiest apps by CPU, with `(n)` counts for grouped processes. Switch to **Memory** and compare with Task Manager → Processes sorted by Memory (roughly; Task Manager shows the same private working set).
- [ ] The CPU/Memory choice is remembered after quitting and restarting.
- [ ] Text is crisp at your scaling; nothing overlaps or is cut off. Note any clipped text.
- [ ] If the panel is taller than the screen (small laptop screens), the mouse wheel scrolls it.
- [ ] In light mode the panel is light, in dark mode dark.

## 4. Optional temperatures as a normal user

- [ ] Click the **Off. Turn on…** line at the bottom of the panel (or menu → **Temperature (optional) → Auto**). The card grows into the full temperature card.

- [ ] Within ~5 seconds, the Temperature card shows **GPU** (RTX 5070) in °C, close to what NVIDIA's overlay / GPU-Z / HWiNFO shows. **Important: this is the first check of LibreHardwareMonitor on the RTX 50 series.**
- [ ] CPU, SSD and Board show `—`, and the hint *"CPU, board and SSD sensors need PawnIO and admin rights. How to turn on…"* appears and opens the help dialog.
- [ ] With **Auto**, the card's top-right shows `GPU 44 °C`, the tray tooltip adds `GPU 44 °C`, and the pill style of the floating gauge adds `· GPU 44°`.
- [ ] Picking **Off** in the card shrinks it back to the one-line card, greys out the °C number option, and `PCVitals` CPU use drops slightly. Pick **Auto** again for section 5.
- [ ] GPU fan speed shows on the Fans line when the GPU fans spin (RTX cards stop their fans when cool — then nothing is shown, which is correct).

## 5. CPU, board and SSD temperatures (PawnIO + admin)

- [ ] Open the help dialog (menu → **Show CPU Temperature…**). **Copy install command** copies `winget install namazso.PawnIO`.
- [ ] Run it in Terminal; accept the UAC prompt. (Or install from https://pawnio.eu.)
- [ ] Menu → **Restart as Administrator** → UAC prompt → the app restarts, the header says **Administrator**, and there is still only one tray icon.
- [ ] Cancelling the UAC prompt leaves the current copy running.
- [ ] **CPU** now shows the i7-13700K package temperature, close to HWiNFO's "CPU Package". Auto switches the headline to CPU.
- [ ] **SSD** shows the warmest NVMe drive; **Board** shows a motherboard temperature (depends on the board's Super I/O chip; note the board model if it stays `—`).
- [ ] The Fans line shows CPU/system fans in rpm.
- [ ] Stress the CPU: the centre dot of the floating gauge turns **blue at 80 °C** and **red at 95 °C** (the 13700K can reach 95+ under an all-core load). The tray icon shows a small coloured dot while warm/hot.
- [ ] Windows Security shows **no** vulnerable-driver or Defender warning for PawnIO or PC Vitals.
- [ ] Still as administrator: move the floating gauge to another corner and switch **Top apps** to Memory. Quit and start PC Vitals normally: those changes are **not** kept (an elevated copy writes no files). `settings.json`'s modified time in `%APPDATA%\PC Vitals` did not change.
- [ ] **About PC Vitals** says it is running as administrator. **Website** does not open a browser: a notification says the link was copied, and pasting into the browser gives the repo URL. Same for **About PawnIO** in the help dialog.
- [ ] Without PawnIO, or if the sensors fail to open: the card says **Sensors unavailable. Trying again later.** instead of "Reading sensors…" forever, and `error.log` (as a normal user) has at most one "Temperature read failed" entry.

## 5b. Sensor Helper (CPU temperatures as a normal user)

Run PC Vitals as a normal user (not Restart as Administrator) for all of these.

- [ ] Without PawnIO: **Temperature → Install Sensor Helper…** says to install PawnIO first and asks nothing else.
- [ ] With PawnIO: **Install Sensor Helper…** → one UAC prompt → "Sensor Helper installed". `services.msc` shows **PC Vitals Sensor Helper**, Running, Automatic, Local System. `%ProgramFiles%\PC Vitals\Sensor Helper` holds the exe.
- [ ] Within a few seconds, **CPU**, **SSD** and **Board** show values, and GPU still does. **Restart as Administrator** is gone from the menu.
- [ ] Cancelling the UAC prompt changes nothing and shows no dialog.
- [ ] Reboot, sign in (Open at Login on): CPU temperature shows without any prompt.
- [ ] Stop the service in `services.msc`: within a few seconds PC Vitals falls back to GPU only, with no error dialog. Start it again: CPU comes back.
- [ ] With a newer PC Vitals build: the menu shows **Update Sensor Helper (old → new)…**, and after it the item is gone. An older build doesn't offer it.
- [ ] **Remove Sensor Helper…** → UAC → "removed". The service and `%ProgramFiles%\PC Vitals` are gone; the menu offers Install again.
- [ ] A program that creates a pipe named `PCVitals.Sensors` while the service is stopped (e.g. a PowerShell `NamedPipeServerStream` as a normal user) is ignored: no made-up readings.
- [ ] Two users signed in at once, both running PC Vitals: both get CPU temperatures.

## 6. Floating gauge

- [ ] Three rings look like the Mac version: indigo CPU outside, teal memory inside, green dot.
- [ ] Clicks pass through it to the window underneath (try clicking a browser tab under it).
- [ ] Moving the pointer over it fades it almost completely; moving away brings it back.
- [ ] It stays on top of normal windows, and of the taskbar when that is at the same corner.
- [ ] It does **not** appear in Alt+Tab, Win+Tab or as a taskbar button.
- [ ] **Gauge Position**: all four corners work and sit just inside the work area (the bottom ones above the taskbar).
- [ ] **Gauge Style → Pill with Numbers**: the gauge becomes a dark pill with white rings and `13% · 19.1G` (plus `· GPU 40°` once temperatures are on), like the Mac menu bar. It stays in its corner as the numbers change, fades on hover, lets clicks through, and is sharp at 100 %, 125 % and 150 %. **Circles** brings the round gauge back, and the choice is remembered after restart.
- [ ] Changing display scaling, or plugging/unplugging a monitor, keeps it in the right corner of the main screen at the right size.
- [ ] A borderless-fullscreen game: the gauge shows on top. (Exclusive-fullscreen games may hide it — note which.)
- [ ] **Show Floating Gauge** off/on works and is remembered after restart.

## 7. Open at Login

Open at Login always starts PC Vitals as a **normal user** (a per-user Run entry). CPU and board temperatures need **Restart as Administrator** each session.

- [ ] Turn on **Open at Login**, sign out and back in: PC Vitals starts, not elevated (no **Administrator** in the panel header; GPU temperature only).
- [ ] The menu shows it ticked. Turn it off, sign out/in: it doesn't start.
- [ ] Turn it on from an elevated copy (after Restart as Administrator): after sign-in it still starts as a normal user.
- [ ] Opening the right-click menu is instant, also right after start (no schtasks call on the menu).
- [ ] Task Scheduler (`taskschd.msc`) has **no** PC Vitals task after any of the above.

Upgrading from 0.1.0 (only if 0.1.0 created the elevated task on this PC; skip otherwise):

- [ ] With the old **PC Vitals** task still in Task Scheduler, start this version as a normal user. **Open at Login** shows ticked.
- [ ] Turn it off: a dialog offers to remove the old administrator task. **Remove task** → one UAC prompt → the task is gone from Task Scheduler.
- [ ] Repeat with the task present and cancel the UAC prompt: a dialog says the task is still there and how to remove it by hand.
- [ ] **Keep it** leaves the task and the menu item ticked.

## 8. Settings, About, errors

- [ ] **About PC Vitals** shows version 0.1.0; **Website** opens the repo; **Open settings folder** opens `%APPDATA%\PC Vitals` with `settings.json`.
- [ ] `error.log` is absent or empty after all of the above. If not, send it.
- [ ] Edit `settings.json` by hand: set `"Corner": 2` (a number) or `"TempSource": "Nonsense"`, then restart: PC Vitals starts with defaults (top-right gauge, temperatures off) and doesn't crash. Put `"Corner": "BottomLeft"` back to check names still work.

## 9. Arm64 and small builds (optional)

- [ ] `PCVitals-0.1.0-win-x64-small.zip`: without the .NET 10 Desktop Runtime it offers to download it; after `winget install Microsoft.DotNet.DesktopRuntime.10` it runs the same as the full build.
- [ ] `win-arm64` only matters on a Snapdragon PC.

## Report back

For each failed box: section number, what you expected, what happened, a screenshot (Win+Shift+S), and `error.log`. Real screenshots of the tray, panel and gauge can replace the mockups in `docs/` (same file names: `tray.png`, `panel.png`, `gauge.png`).
