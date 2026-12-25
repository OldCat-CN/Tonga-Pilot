<h1 align="center">
  <img src="src/TongaPilot.App/Assets/launcher-icon.svg" alt="Tonga-Pilot project icon" width="78" height="78"> <img src="src/TongaPilot.App/Assets/tonga-pilot-wordmark.svg" alt="TONGA PILOT" width="600">
</h1>

<p align="center">
  An independent open-source launcher for the TONGA runtime for <em>Battlefield V</em>, for <strong>Windows 10 / 11 x64</strong>
</p>

<p align="center">
  <a href="https://github.com/OldCat-CN/Tonga-Pilot/releases"><img src="https://img.shields.io/badge/version-1.2.11-blue?style=flat" alt="version 1.2.11"></a>
  <a href="https://dotnet.microsoft.com/en-us/download"><img src="https://img.shields.io/badge/.NET-%E2%89%A58.0-f97316?style=flat" alt=".NET ≥8.0"></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/OldCat-CN/Tonga-Pilot?label=license&amp;style=flat&amp;color=2ea44f" alt="license GPL-3.0"></a>
  <a href="https://github.com/OldCat-CN/Tonga-Pilot/stargazers"><img src="https://img.shields.io/github/stars/OldCat-CN/Tonga-Pilot?label=stars&amp;style=flat&amp;color=dfb317" alt="GitHub stars"></a>
  <a href="https://github.com/OldCat-CN/Tonga-Pilot/issues"><img src="https://img.shields.io/badge/issue-welcome-8b5cf6?style=flat" alt="Issue welcome"></a>
</p>

<p align="center">
  English | <a href="README.md">简体中文</a>
</p>

Tonga-Pilot no longer depends on the original `TongaLauncher.exe`: a single **Start Game** entry handles launch, runtime loading, and connection. You can then browse and join online servers, create and manage online or LAN rooms, adjust server settings, and use administrative tools. Online features are compatible with the original `Tonga.dll` and the official TONGA public directory; LAN play uses the bundled runtime. The interface uses a dark HUD style and supports Simplified Chinese and English.

> [!NOTE]
> **Version status**: latest release version `1.2.11` (see [Version history](docs/releases/版本更新说明.md); the linked document is in Simplified Chinese). Launcher automatic updates have been available since the `1.1.7` release.
>
> This project is only a launcher shell. Running it still requires *Battlefield V* and the Steam / EA launch environment installed on the same PC, and is subject to their original licenses.

---

## Usage Restrictions and Prohibitions

> **Read before use: this launcher and all of its features may only be used on TONGA servers and private LAN servers. They must not be used on official Battlefield V servers or official community servers.**

- **Permitted use**: This launcher and related features (including but not limited to launch and injection, temporary EAAC handling, RCON connections, room creation/joining, the room console, console, administrative commands, map rotation, server settings, and LAN discovery/direct connections) may only be used on:
  - TONGA servers accessed through the TONGA runtime;
  - Private LAN servers on the same private IPv4 subnet that you host yourself or that the server owner has explicitly authorized.
- **Prohibited use**: Do not use this launcher or any of its features on official Battlefield V servers, official community servers, or any other server outside the permitted scope above without the server owner's explicit authorization. Do not use this launcher to circumvent the terms of service, anti-cheat rules, or community guidelines of EA, Steam, any server, or TONGA.
- These restrictions do not change the original licenses and terms of *Battlefield V*, `Tonga.dll`, TONGA, or their services; this project's license or distribution does not grant permission to use any official server, official community server, or third-party server.

---

## Key Features

- **Upstream Bot behavior** preserves the original combat, navigation and objective decisions. The 20 controls adjust existing parameters. Manual population management can override automatic refill targets for the current level.

The bundled runtime supplies the native restriction UI state for TONGA rooms, allowing the game to calculate equipment-list locks, slot locks and deployment restrictions. Infantry requests retain forbidden items for server validation, preventing deployment through silently emptied slots. Vehicle and passenger requests handle unrelated infantry restrictions separately. Roster entries keep their native visibility, ownership and equipped state. Class rules use BFV's native kit numbering while preserving existing profile meanings. Each client needs the updated runtime. Separate boat and transport lists and arbitrary all-disabled combinations have partial coverage. See the [deployment restriction design](docs/装备禁用与部署修复.md). Automatically saved paths from older release folders no longer override the current bundled runtime. Manually selected paths retain priority.

- **One-click launch**: Click “Start Game” to launch the game through Steam/EA. After a successful connection, room, console, settings, and administration features unlock; they lock again if the connection drops.
- **Online server browsing**: Automatically loads the TONGA public server directory. The list shows map thumbnails, map/mode, tick rate, room state, player count, latency, and a NAT indicator. While visible, room details refresh every 30 seconds, show online and listed player counts separately, and retain the last successful response. Sending a join command displays the request state.
- **Room and server settings** cover 49 independent native GameSettings fields across Classes, Gadgets, Other, Rules, Vehicles, and Weapons. For online and LAN rooms, creating a room or starting the next round saves the profile and sends game rules with the map request. Rule requests follow TONGA's existing format so disabled options avoid the format that triggers a parser exception. The bundled runtime applies supported settings during host initialization. A failed save stops the request. The launcher warns when it cannot confirm the local settings. Round time supports up to 500%. Server rules use separate land and sea transport controls and one grenade control. Pre-round behavior is saved with the room. Unknown custom lines retained during import are export-only and are never executed.
- **Room console**: After creating a room, open the Room Console to edit room options, tickets and round time. Start Next Round applies the current options and saved rules. Restart Current Round remains available, and Mode Flags retains Disable Pre-Round. You can view the player list, switch sides, kick players, or close the room. Server Settings offers Save Rules, Load Current Configuration and Restore Defaults. The Room Console provides entries for map rotation, server settings, and the console. Logs are available in the console.
- **Map rotation preview**: 20 maps are available; Twisted Steel and Panzerstorm also have separate US versions. The Map Rotation page uses embedded map thumbnails to show the next map and the rest of the rotation queue.
- **LAN play**: Create, discover, and join LAN rooms on the same private IPv4 subnet. The host can edit room options, start the next round, restart the current round, manage players (switch sides/kick), and close the room.
- **Bot count management** adds or removes multiple bots with balanced or specific-team targeting. The result becomes the current level population target, so the previous automatic target cannot undo manual changes. Humans still receive room and a new level restores the configured automatic count.
- **Bot plugin status and updates** shows the installed local plugin commit and the latest remote commit on the Start page. When the local version is older, a green “Update available” label and an upward arrow appear, and “Check for updates” changes to “One-click update”: clicking it refreshes the baseline and installs the adapted plugin online without going through the “Update bot plugin” choice dialog. After checking, an uninstalled plugin offers “One-click install” to install the latest version. Once an update has been checked during this launcher run, one-click update reuses the fixed commit and source from that latest check and downloads that fixed commit directly for verification, generation and installation, without confirming the local baseline first or requesting remote refs again; restarting the launcher requires a new check. After uninstalling, the game plugin is removed and “Local” shows “Not installed” with the status “Uninstalled”. You can still choose “Update online” or “Use bundled” from the “Install bot plugin”/“Update bot plugin” entry; the bundled option generates and installs from the local baseline without network access. Integration is limited to behavior commands, the slider bridge and Add/Remove Bot. Custom repositories, backups and uninstall are supported.
- **Tonga launcher fixes**: Compared with the original launcher, adds LAN play, local persistent configuration storage, and other features; fixes broken room-setting changes, leftover Battlefield 1 settings, broken weapon list loading, broken team switching, and crashes when kicking bots.
- **Bot behavior tuning** provides 20 controls for both teams or either team. Entering a hosted match reads live values while retaining unapplied drafts. Parameters adjust existing upstream algorithms and preserve original thresholds at defaults. After installing or updating the plugin, start the game and enter a hosted match to confirm changes or restore defaults during play. See [Bot Behavior](docs/Bot行为控制.md), available in Simplified Chinese. Restarting the launcher restores all 20 upstream defaults and clears team overrides. Applied adjustments remain effective during the same launcher session.
- **Language support** covers Simplified Chinese and English through the single language selector in the bottom status bar.

---

## Quick Start

### Requirements

- **Operating system**: Windows 10 / 11 x64
- **Game**: *Battlefield V* installed (the launcher detects it automatically; you can also select `bfv.exe` manually in “Settings and Diagnostics”)
- **Runtime environment**:
  - **Framework-dependent** (`Tonga-Pilot`): requires the x64 **.NET Desktop Runtime 8 or later** (the highest installed major version is used)
  - **Self-contained** (`Tonga-Pilot-selfcontained`): includes the .NET 8 runtime and works out of the box
- **Permissions**: Before launch, the launcher temporarily renames `EAAntiCheat.GameServiceLauncher.exe` in the BFV folder; if the folder is not writable, run the launcher as administrator.

### Steps

1. **Fully exit the game processes**: Make sure no `bfv.exe` or EAAC process is running.
2. **Check paths (recommended for first use)**: Open `TongaPilotLauncher.exe`, click “Settings and Diagnostics”, and confirm that the `bfv.exe` and `Tonga.dll` paths are correct. The language can be changed at the far right of the bottom status bar or on the settings page. If you are unsure, click “Help” in the bottom status bar to see the buttons and functions of each module.
3. **Start the game**: Return to the Start page. Click the arrow on the right and choose Steam, EA, or the “Custom” entry and enter an ASCII URI with a scheme (for example `steam://...`; `file://` is not allowed); after entering it, click the circle in front of the entry to select it. Selecting a menu item only saves the launch method and does not start the game. After confirming the launch method, click “Start Game” on the left. The launcher handles pre-launch preparation, starts the launch chain, loads `Tonga.dll`, and connects to the control port. After a successful start, room, console, settings, and administration features unlock; they lock again when the connection is lost. If launch makes no progress for a long time or fails repeatedly, the status card can show “Clean Up Background Processes” as needed; confirm the cleanup and click “Start Game” again.
4. **Use the feature pages**: After connecting, you enter the Main Menu:
   - The 2×2 command deck on the left opens “Create Online Match”, “Join Online Match”, “Create LAN Match”, and “Browse LAN Matches”;
   - The server rules appear directly on the right side of the online and LAN room setup pages, so you can adjust them before creating a room. When the host starts the map, the bundled runtime applies the supported room rules before the game builds its initial settings batch. Select maps and game modes from the drop-down lists.
   - Click a room in the online room list to view details and join or spectate; after joining, you stay on the details page, “Console” appears at the top, and Back or Return to Main Menu asks for confirmation before leaving the room;
   - After hosting a server, you can enter the “Room Console”; creating a LAN match successfully opens the “LAN Room Control” page;
   - To adjust bots, open “Bot behavior” from the Main Menu or room control page; after installing or updating the plugin on the Start page, start the game and enter a hosted match to adjust values. Adjust values during play, click “Confirm and apply”, and wait for the game plugin to confirm. “Restore defaults” also requires confirmation.
5. **Update the launcher**: The update card on the right side of the Start page checks the latest Release automatically according to the setting; you can also click “Check for updates”. When an update is available, click “Update now”. Fully exit Battlefield V before updating. The launcher downloads and verifies the update, closes, replaces the launcher files and bundled `Tonga.dll`, then restarts automatically. The “Launcher Update” section of the settings page changes the GitHub update repository and turns automatic startup checks off. Updating does not modify the game directory, `%APPDATA%\TONGA`, launcher settings/logs, or the `bots\` plugin directory.
6. **Finishing and exiting**: From a page other than the Main Menu, use “Back” at the top to return step by step to the Main Menu, then click “Return to Launch Page” at the top of the Main Menu or close the launcher. Both disconnect the launcher and restore the anti-cheat file; the launcher does not force-close a running Battlefield V unless you confirm “Clean Up Background Processes” on the Start page.

> [!TIP]
> **LAN mode tip**: The host and all players must use the same version of Tonga-Pilot and the bundled `Tonga.dll` that supports LAN mode and ships with the launcher. Only the same private IPv4 subnet is supported; allow Private network access when Windows Firewall first prompts. The game still requires EA/Steam sign-in.

---

## Feature Support and Roadmap

- [x] TONGA public server directory loading, search, and joining
- [x] LAN room creation and direct LAN play
- [x] Fixed room-setting changes not taking effect
- [x] Fixed weapon list loading
- [x] Fixed in-match team switching
- [x] Fixed crashes when kicking bots
- [x] Room settings synced with the official Battlefield V configuration; removed leftover Battlefield 1 settings
- [x] 20 bot behavior controls and per-team application
- [x] Launcher automatic updates
- [ ] In-match state controls
- [ ] Assign vehicles to bots
- [ ] Restrict weapons/vehicles for bots
- [ ] Fix vehicle list loading
- [ ] Bot vehicle yielding
- [ ] Mod support

---

## File Layout and Data Locations

### Release Package Structure and Data Directories

```text
<launcher folder>/
├── TongaPilotLauncher.exe   # Main launcher executable
├── Tonga.dll                # Bundled TONGA runtime (Tonga-Admin-V9 + LAN patch + specialization reset fix; loaded first by default)
└── bots\\Tonga-Bots\\       # Bundled Bot plugin; install explicitly to adjust bots in a hosted match

%LOCALAPPDATA%\TongaPilot\   # Launcher-owned data
├── settings.json            # Global preferences (launch method, bot plugin repository, launcher update repository and auto-check, room list page size; no host or RCON passwords)
├── updates\                 # Launcher update downloads, staging, and result file (managed by the launcher)
├── profiles\
│   ├── room.json            # Room defaults (room name, map, mode, player count, tick rate, etc.; no join password)
│   └── server-settings.json # 49 independent native fields plus export-only unknown/custom lines
└── logs\launcher.log        # Launcher diagnostic log (no passwords or full RCON payloads)

%APPDATA%\TONGA\             # TONGA runtime-owned data (fixed location; not migrated by the launcher)
├── Tonga.cfg                # Original TONGA configuration; host defaults are read only on explicit import
├── ServerSettings.txt       # Original TONGA rules text; the launcher UI no longer reads or imports it
├── lan-mode.bin             # LAN runtime session file (temporary)
├── logs\*-TONGA.log         # Runtime logs
└── Profiles\, api-identity.pem, crashdumps\
```

- **Data locations and migration**: The launcher uses `%LOCALAPPDATA%\TongaPilot` by default. On first launch, it imports missing launcher data from the old program directory and the previous `%LOCALAPPDATA%\TongaLan`; the old files are kept. Map/mode/proxy options in old settings are migrated to room defaults. TONGA runtime data is not copied to the launcher directory; `Tonga.cfg` host defaults and `ServerSettings.txt` must be imported explicitly in the UI, and join passwords or RCON passwords are not imported.
- **`Tonga.dll` load priority**: `user-selected path` > `Tonga.dll beside the launcher` > `%APPDATA%\TONGA\Tonga.dll`. The current bundled copy is based on Tonga-Admin-V9 with the [TongaLanPatch](tools/TongaLanPatch/README.md) LAN patch and specialization reset fix applied. See [runtime/README.md](runtime/README.md) for the source, size, and SHA-256 checksum. Normal startup does not modify runtime files; launcher automatic updates replace only the bundled copy beside the launcher after Battlefield V has exited and the complete package has been verified, never the user-selected copy, `%APPDATA%\TONGA`, or files in the game directory.

---

## Build and Test

### Repository Layout

```text
TongaPilot.sln
├── src/
│   ├── TongaPilot.Core/          # UI-independent core logic
│   └── TongaPilot.App/           # WinForms shell and feature pages
│       ├── Pages/Online/         # Online room hosting, room console, and server list
│       ├── Pages/Lan/            # LAN room hosting and room browsing
│       └── Pages/Tools/          # Map rotation, server settings, console, and administration
├── runtime/                      # Bundled Tonga.dll and notes included with releases
├── scripts/                      # PowerShell scripts for build, test, publish, and more
├── tests/TongaPilot.Tests/       # Offline automated tests
├── tools/TongaLanPatch/          # LAN runtime patch source and build tools
└── docs/                          # Design documents and development records
```

### Build, Test, and Publish Commands

Requires Windows 10 / 11 x64 and **.NET SDK 8.0 or later** (including the Windows desktop development components). Run the following from the repository root (the folder containing `TongaPilot.sln`) in PowerShell. If `dotnet` is not on PATH, pass `-DotNetPath 'C:\Program Files\dotnet\dotnet.exe'` to the scripts. See [Build and Compilation](docs/编译与构建.md) for full environment requirements, project configuration, test and publish details, and troubleshooting; see [scripts/README.md](scripts/README.md) for script arguments.

```powershell
# 1. Check the build environment (read-only; can be run at any time)
.\scripts\check-environment.ps1

# 2. Build Debug and Release
.\scripts\build.ps1

# 3. Run the offline automated tests for Debug and Release (builds first by default)
.\scripts\test.ps1

# 4. Optional: run the Debug and Release UI smoke tests (one run per configuration)
.\scripts\ui-smoke-test.ps1

# 5. Publish the framework-dependent and self-contained builds under dist\
.\scripts\publish.ps1

# 6. Full pre-commit/pre-release verification (build, tests, UI smoke, publish, and artifact checks)
.\scripts\verify.ps1
```

The scripts build as needed and echo the full `dotnet` arguments; any failing command exits with a non-zero code. Use `-Configuration Debug` or `-Configuration Release` to select a single configuration (`build.ps1`, `test.ps1`, `ui-smoke-test.ps1`), `-NoBuild` with `test.ps1`, and `-Mode FrameworkDependent` or `-Mode SelfContained` with `publish.ps1` to publish only one variant. `verify.ps1` also supports `-SkipTests`, `-SkipUiSmoke`, and `-SkipPublish`. If your PowerShell execution policy blocks scripts, run `powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\verify.ps1`, or follow [Build and Compilation](docs/编译与构建.md) to run the commands manually.

Both publish directories contain `TongaPilotLauncher.exe` and a `Tonga.dll` beside it (`dist\` is not tracked). The framework-dependent build requires the .NET Desktop Runtime 8 or later installed on the PC; the self-contained build runs directly. See [CI and Merge Verification](docs/CI与合并验证.md) and [Build and Compilation](docs/编译与构建.md) for the full verification scope.

---

## Documentation Index and References

The design and development documents below are written in Simplified Chinese.

- **Project design and development documents**:
  - [Overall Design and Implementation](docs/整体设计与实现.md) — project scope, layered architecture, launch and protocol flow
  - [UI Design and Implementation](docs/UI设计与实现.md) — HUD theme, window structure, interaction rules, and localization
  - [Architecture and Collaborative Development](docs/架构与协同开发.md) — page modules, online/LAN separation, and version coordination
  - [CI and Merge Verification](docs/CI与合并验证.md) — automated checks, branch protection, and release builds
  - [TONGA Runtime Interface and Behavior Constraints](docs/TONGA运行时接口与行为约束.md) — injection timing, control protocol, and directory API
  - [LAN Runtime Mode](docs/局域网运行时模式.md) — LAN patch, session file, and verification scope
  - [TongaLanPatch Build Notes](tools/TongaLanPatch/README.md) — V9 baseline, patch build, and hashes
  - [Release Notes](docs/releases/版本更新说明.md) — summary of released versions
  - [Documentation Overview](docs/README.md) · [Historical Development and Verification Records](docs/development/README.md) · [Contributor Guidelines (AGENTS.md)](AGENTS.md)

---

## Acknowledgements

- [MarneBF/Tonga-Bots](https://github.com/MarneBF/Tonga-Bots) — bundled bot plugin and upstream behavior logic
- [MARNE / TONGA Launcher API Wiki](https://marne.io/wiki/launcher-api) — Tonga runtime and server API documentation
- [BFV-Tonga-Toolkit](https://github.com/mkswel/BFV-Tonga-Toolkit) — Tonga-Admin-V9 runtime baseline and Longa background reference

---

## License

The launcher source in this repository is licensed under the **[GNU GPL v3.0](LICENSE)**.  
*Battlefield V*, `Tonga.dll`, the official TONGA service, and related third-party components remain the property of their respective owners and are subject to their own licenses; this project's source license does not automatically cover those third-party components.

The launcher is intended for non-commercial community use. *Battlefield V* and related rights belong to Electronic Arts Inc. / DICE.

---

## Star History

<a href="https://www.star-history.com/?type=date&repos=OldCat-CN%2FTonga-Pilot">
 <picture>
   <source media="(prefers-color-scheme: dark)" srcset="https://api.star-history.com/chart?repos=OldCat-CN/Tonga-Pilot&type=date&theme=dark&legend=top-left" />
   <source media="(prefers-color-scheme: light)" srcset="https://api.star-history.com/chart?repos=OldCat-CN/Tonga-Pilot&type=date&legend=top-left" />
   <img alt="Star History Chart" src="https://api.star-history.com/chart?repos=OldCat-CN/Tonga-Pilot&type=date&legend=top-left" />
 </picture>
</a>
