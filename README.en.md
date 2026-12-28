<h1 align="center">
  <img src="src/TongaPilot.App/Assets/launcher-icon.svg" alt="Tonga-Pilot project icon" width="78" height="78"> <img src="src/TongaPilot.App/Assets/tonga-pilot-wordmark.svg" alt="TONGA PILOT" width="600">
</h1>

<p align="center">
  An independent open-source launcher for the TONGA runtime for <em>Battlefield V</em>, for <strong>Windows 10 / 11 x64</strong>
</p>

<p align="center">
  <a href="https://github.com/OldCat-CN/Tonga-Pilot/releases"><img src="https://img.shields.io/badge/version-1.4.0-blue?style=flat" alt="version 1.4.0"></a>
  <a href="https://dotnet.microsoft.com/en-us/download"><img src="https://img.shields.io/badge/.NET-%E2%89%A58.0-f97316?style=flat" alt=".NET ≥8.0"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-GPL--3.0-green?style=flat" alt="license GPL-3.0"></a>
  <a href="https://github.com/OldCat-CN/Tonga-Pilot/stargazers"><img src="https://img.shields.io/github/stars/OldCat-CN/Tonga-Pilot?label=stars&amp;style=flat&amp;color=dfb317" alt="GitHub stars"></a>
  <a href="https://github.com/OldCat-CN/Tonga-Pilot/issues"><img src="https://img.shields.io/badge/issue-welcome-8b5cf6?style=flat" alt="Issue welcome"></a>
</p>

<p align="center">
  English | <a href="README.md">简体中文</a>
</p>

Tonga-Pilot no longer depends on the original `TongaLauncher.exe`: a single **Start Game** entry handles launch, runtime loading, and connection. You can then browse and join online servers, create and manage online or LAN rooms, adjust server settings, and use administrative tools. Online features are compatible with the original `Tonga.dll` and the official TONGA public directory; LAN play uses the bundled runtime. The frontend has been rewritten in WinUI 3 while retaining the original dark HUD / Sci-Fi FUI interface, transparent command rail, chamfered cards and buttons, startup loading animation, HUD dialogs, page layout and artwork, and supports Simplified Chinese and English.

> [!NOTE]
> **Version status**: latest release version `1.4.0` (see [Version history](docs/releases/版本更新说明.md); the linked document is in Simplified Chinese).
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

- **One-click launch**: Supports launching the game through Steam/EA; after a successful launch, room, console, settings, and administration features unlock.
- **Online server browsing**: Supports the TONGA public server directory.
- **Room and server settings**: Supports online and LAN hosting with 49 Community Games settings, an editable primary map with a follow-up rotation queue, and room defaults.
- **LAN play**: Supports creating, discovering, and joining LAN rooms within the same private IPv4 subnet.
- **Bot behavior controls**: Supports 20 in-match bot behavior controls. See [Bot Behavior](docs/Bot行为控制.md).
- **Bot plugin status and updates**: Supports one-click updates to the latest bot plugin, custom code repositories and a configurable CNB mirror; when the primary repository is on GitHub, the CNB mirror is tried only if GitHub is unreachable, and the source actually used is shown; when upgrading from an older version, the old default repository is automatically switched to the current official repository (custom repositories are kept); the Start page action reads “Install bot plugin” or “Update bot plugin” according to the current installation state.
- **Tonga launcher fixes**: Compared with the original launcher, adds LAN play, local persistent configuration storage, and other features; fixes broken room-setting changes, leftover Battlefield 1 settings, broken weapon list loading, broken team switching, and crashes when kicking bots.
- **Language support**: Supports Simplified Chinese and English.

---

## Quick Start

### Requirements

- **Operating system**: Windows 10 / 11 x64
- **Game**: *Battlefield V* installed (the launcher detects it automatically; you can also select `bfv.exe` manually in “Settings and Diagnostics”)
- **Runtime environment**: Both editions ship the managed and native components required by Windows App SDK 1.8 / WinUI 3, so Windows App Runtime does not need to be installed separately.
  - **lite** (Release ZIP file name ends in `-win-x64-lite.zip`): requires the x64 **.NET Runtime 8 or later** (the highest installed major version is used). The native launcher in the root starts the WinUI payload under `runtime\app\`; copying only the root exe is not sufficient. If .NET is missing at startup, a system dialog offers the official .NET download page and the full release page; after installing it, select Check again.
  - **full** (Release ZIP file name ends in `-win-x64-full.zip`): the single-file exe embeds .NET 8 and the WinUI 3 / Windows App SDK payload and works out of the box; keep `Tonga.dll` and `bots` beside it.
- **Permissions**: Before launch, the launcher temporarily renames `EAAntiCheat.GameServiceLauncher.exe` in the BFV folder; if the folder is not writable, run the launcher as administrator.

### Steps

1. **Fully exit the game processes**: Make sure no `bfv.exe` or EAAC process is running.
2. **Check paths (recommended for first use)**: Open `TongaPilotLauncher.exe`, click “Settings and Diagnostics” on the Start page, and confirm that the `bfv.exe` and `Tonga.dll` paths are correct. Language can be switched immediately from the drop-down at the right of the bottom status bar; the current value stays visible and you can select languages repeatedly. If you are unsure, click “Help” in the bottom status bar to see the buttons and functions of each module.
3. **Start the game**: Click “Start Game” on the Start page to launch the game. The launcher automatically performs pre-launch preparation, starts the launch chain, loads `Tonga.dll`, and connects to the control port. After a successful launch, room, console, settings, and administration features unlock; they lock again when the connection is lost. When the running game exits or the control connection is lost unexpectedly, the launcher shows a corresponding confirmation notice, updates its status, and returns to the Start page. If launch makes no progress for a long time or fails repeatedly, the status card can show “Clean Up Background Processes” as needed; confirm the cleanup and click “Start Game” again.
4. **Use the feature pages**: After connecting you enter the Main Menu; the Online and LAN theaters on the left, together with the right-hand “More tools” card, lead to every feature page. The transparent HUD rail at the top provides Back, Return to Main Menu, Close Room and Return to Start Page in white at the upper right as appropriate:
   - The dual-theater deck groups actions by connection mode: the Online theater opens “Create Online Match” and “Join Online Match”, while the LAN theater opens “Create LAN Match” and “Browse LAN Matches”;
   - The server rules appear directly on the right side of the online and LAN room setup pages, so you can adjust them before creating a room. All rules are listed in six expanded groups (Classes, Gadgets, Other, Rules, Vehicles, Weapons); the category tabs show rule counts and jump to the matching group, and the list scrolls inside the rules panel when it is taller than the card. Ticket scale and round time are under Rules. Refresh rate, mode flags, and the online proxy option are in the room parameter editor and stay in effect until the next room is created. Room setup also shows a live parameter card on the left. Its bottom action bar places status messages on the left and Create Match on the right, keeping Game Mode and Maps as the secondary action before it; in narrow windows the buttons move below the status. The LAN room setup card hides its internal scrollbar while retaining wheel or touch scrolling when the window is narrow. The launcher automatically loads the saved default map for a room and falls back to a valid map when the saved value is missing or invalid. Game Mode and Maps always keeps one editable Starting Map/Current Map primary slot, so Create Match no longer requires a queued map. Each round plays one match, and the game swaps sides automatically when the next round starts; every rotation entry keeps its own round count (the number of consecutive matches on that map). The follow-up rotation may be empty; a non-empty queue cycles in order, and clearing it leaves only the current map to repeat. During a room, changes to the primary slot take effect only on the next Start next round. The two cards on Game Mode and Maps keep a fixed height: empty positions use the full width of the real queue rows, a longer queue scrolls only inside its viewport, and the left-hand spare space carries a low-contrast orbital decoration and ROTATION watermark behind the Current Cycle, Follow-up Queue and Queue End Behavior summaries. The Modify button sits at the right edge of the primary map card, and its status line shows only mode and rounds. US faction-swap map variants (Twisted Steel and Panzerstorm) are labelled “(US)” in the map list so they can be told apart from the standard levels of the same name.
   - The standalone “Server Settings” page shows all six categories and 49 rules in three equally tall columns: toggles use a two-column list, while percentage rules such as ticket scale and round time keep their slider and number box synchronized, with a `%` suffix beside each percentage number box. The configuration header and bottom action bar stay fixed, and only the rule board scrolls in a narrow window. Changes are marked Pending immediately and both the page and category summaries update; Restore Defaults, Load and Save stay visible.
   - Click a room in the online room list to view details and join or spectate. Joining or spectating first reads the room's latest details and asks for a password based on the latest state; the join is not sent when the current room state cannot be verified. The left side uses a compact parameter card with a map thumbnail and key values, followed by the full player list in four columns. The right side shows all 49 Battlefield V server rules in two columns; fields the TONGA public directory does not publish appear as “—”. In narrow windows, the player list switches to one column per team and scrolls inside the list area. While refreshing or searching, the directory count shows “Loading…” or load progress instead of “Not loaded”; later pages fill in filters, counts and pagination automatically as they arrive in the background.
   - In the LAN room list, select a room to open its details and confirm to join. Its detail page uses the same compact parameter card and map thumbnail, with join confirmation and broadcast information on the left and the host's broadcast of the 49 launcher rules on the right.
   - After hosting a server, you can enter the “Room Console”; creating a LAN match successfully opens the “LAN Room Control” page. Both room control pages use the same left-column layout: the upper room-parameter card shows the thumbnail, mode, player count, refresh rate and password state of the committed target map, marked “Game Loading” while the game is entering the map or switching after Start Next Round; the marker changes to “Current Map” once the runtime confirms it. Both cards also show a horizontal row of the primary map and the follow-up rotation. The control card below presents the description and tools compactly; LAN Room Control also shows the adapter address and no longer shows the Share Code or its copy button. Server Settings, Bot Behavior and Console are grouped into three equal-width compact tool tiles that stay on one row at the default window size. The fixed round-action footer keeps Save as Room Defaults, Game Mode and Maps, and Start Next Round from left to right, with Start Next Round emphasized. Room control no longer edits the server name, join password, refresh rate or mode flags. Those values come from room setup and remain in effect until the next room is created. The player list uses two fixed-height columns with a central VS divider and a dedicated member-action panel below. Teams refresh with the round and runtime state, and adding, removing, switching or changing a player's statistics updates the existing list in place to avoid rebuilding and flickering the whole roster. The two team headings use the real factions reported by the runtime and fall back to “Team 1 / Team 2” when they cannot be identified; they are never inferred from the map name. The add/remove Bot dialog still lets you choose a count plus Balance teams, Team 1 or Team 2.
   - To adjust bots, open “Bot behavior” from the Main Menu or the online or LAN room control page; all entries use the same page. Switch categories at the top and compare the selected group side by side: the left panel shows Current values with a “Live” badge, while the right panel edits the Draft with sliders. Each row keeps only its name, a short “Higher / Lower” effect sentence and values, with no underlying parameters. The server instance folder at the top is read-only and cannot be changed on this page. Apply to offers Both teams or one team: Both teams shows only a Current value shared by both teams. When the teams differ, that row shows “— / Teams differ” without a delta, but the right-hand slider can still set a unified target; once Save and apply is confirmed, both teams use it. A team page changes only Team 1 or Team 2 and marks a row “Team-specific” when its value differs from the global value. Dragging edits only the draft and shows Pending; the Current values under “Live” still do not change while dragging—they synchronize only after “Save and apply” is confirmed. Without a room, this only saves the profile for the next hosted online or LAN session. “Restore defaults” marks only controls whose current effective value differs from the default as Pending; values that already match are not changes. “Restore defaults” and “Discard changes” edit only the draft and still require “Save and apply”.
5. **Update the launcher**: The Start page first shows the cached release notes in the current UI language with headings, paragraphs, lists and inline code rendered as formatted text, and switches to the matching text immediately when the language changes; then it automatically checks for the latest Release according to the setting, or you can click “Check for updates”. Unchanged notes are not downloaded again. When an update is available, click “Update now”. Fully exit Battlefield V before updating. The launcher downloads and verifies the update, then installs it and restarts automatically. The “Launcher Update” section of the settings page lets you change the GitHub update repository, set a CNB mirror repository (default `https://cnb.cool/OldCat-CN/Tonga-Pilot`; leave empty to disable fallback), and turn automatic startup checks off. The mirror is tried only when GitHub is unreachable, and Save Changes is available at the top right of the settings page.
6. **Finishing and exiting**: Click “Return to Launch Page” at the top of the Main Menu to open a confirmation. After you choose “Close Game and Return”, the launcher closes the Battlefield V instance launched by this launcher (force-ending it if it does not respond) and returns to the launch page once it exits, without ending Steam or EAAC services. Closing a room repeats the return-to-lobby command so Battlefield V reaches the lobby. If the game cannot be closed, the launcher stays on the current page and shows a warning. When closing the launcher while the Battlefield V process tracked by this launcher is still running, a confirmation offers “Close Game and Exit” and “Cancel”. Confirming closes the game (force-ending it if it does not respond), waits for it to exit, and then closes the launcher; Cancel keeps the launcher open. Games not tracked by this launcher are not closed.

> [!TIP]
> **LAN mode tip**: Tonga-Pilot 1.5.0 upgrades LAN LL1 to v3, which is incompatible with the old v2 used by 1.4.0. Hosts using 1.5.0 cannot discover or join older hosts, and older hosts or players cannot discover or join a 1.5.0 room. The host and all players need to use the same version of Tonga-Pilot and the bundled `Tonga.dll` that supports LAN mode. Only the same private IPv4 subnet is supported; allow Private network access when Windows Firewall first prompts. The game still requires EA/Steam sign-in.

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
lite (framework-dependent)/
├── TongaPilotLauncher.exe   # Native bootstrap (checks .NET, then starts the managed payload)
└── runtime\
    ├── Tonga.dll            # Bundled TONGA runtime (Tonga-Admin-V9 + LAN patch + specialization reset fix)
    └── app\                 # Managed WinUI 3 payload, Windows App SDK local files and XAML resources

full (self-contained)/
├── TongaPilotLauncher.exe   # Self-contained single-file launcher
└── Tonga.dll                # Bundled TONGA runtime

```

- **Data locations and migration**: The launcher uses `%LOCALAPPDATA%\TongaPilot` by default. On first launch, it imports missing launcher data from the old program directory and the previous `%LOCALAPPDATA%\TongaLan`; the old files are kept. Map/mode/proxy options in old settings are migrated to room defaults. TONGA runtime data is not copied to the launcher directory; `Tonga.cfg` host defaults and `ServerSettings.txt` must be imported explicitly in the UI, and join passwords or RCON passwords are not imported.
- **`Tonga.dll` load priority**: `user-selected path` > the bundled `Tonga.dll` shipped with the launcher > `%APPDATA%\TONGA\Tonga.dll`. The lite copy lives at `runtime\Tonga.dll`; the full copy sits beside the main executable. The current bundled copy is based on Tonga-Admin-V9 with the [TongaLanPatch](tools/TongaLanPatch/README.md) LAN patch and specialization reset fix applied. See [runtime/README.md](runtime/README.md) for the source, size, and SHA-256 checksum. Normal startup does not modify runtime files; launcher automatic updates replace only the release payload in the installation directory after Battlefield V has exited and the complete package has been verified, never the user-selected copy, `%APPDATA%\TONGA`, or files in the game directory.
- **Automatic updates and file cleanup**: After fully verifying a new lite package, the updater prepares a candidate installation directory and switches the bootstrap and `runtime\` trees as a unit. Bot plugin sources are downloaded by the user into `%LOCALAPPDATA%\TongaPilot\bot-plugin` and are never included in launcher releases or overwritten by launcher updates. User settings, logs, update caches and Bot data remain outside the installation directory.

---

## Build and Test

### Repository Layout

```text
TongaPilot.sln
├── src/
│   ├── TongaPilot.Core/          # UI-independent core logic
│   ├── TongaPilot.Application/  # UI-framework-independent application services, sessions/gates, view-model base and presentation models
│   └── TongaPilot.App/           # WinUI 3 entry point, window shell, platform adapters, view models and XAML pages
│       ├── Platform/             # Theme/backdrop, dialogs, file pickers, clipboard and UI dispatch adapters
│       ├── ViewModels/           # Page state, commands, validation and lifecycle
│       ├── Views/                # XAML for Start, Settings, Help, Main Menu, online/LAN and tool pages
│       └── Controls/             # Shared XAML host settings, server rules and player roster panels
├── runtime/                      # Bundled Tonga.dll and notes included with releases
├── scripts/                      # PowerShell scripts for build, test, publish, and more
├── tests/TongaPilot.Tests/       # Offline automated tests
├── tools/TongaLanPatch/          # LAN runtime patch source and build tools
└── docs/                          # Design documents and development records
```

### Build, Test, and Publish Commands

Requires Windows 10 1809 / 11 x64 and **.NET SDK 8.0 or later**. Windows App SDK 1.8 and Windows SDK BuildTools, required by WinUI 3, are restored from NuGet at pinned versions. Run the following from the repository root (the folder containing `TongaPilot.sln`) in PowerShell. If `dotnet` is not on PATH, pass `-DotNetPath 'C:\Program Files\dotnet\dotnet.exe'` to the scripts. See [Build and Compilation](docs/编译与构建.md) for full environment requirements, project configuration, test and publish details, and troubleshooting; see [scripts/README.md](scripts/README.md) for script arguments.

```powershell
# 1. Check the build environment (read-only; can be run at any time)
.\scripts\check-environment.ps1

# 2. Build Debug and Release
.\scripts\build.ps1

# 3. Run the offline automated tests for Debug and Release (builds first by default)
.\scripts\test.ps1

# 4. Optional: run the Debug and Release UI smoke tests (core profile by default, one run per configuration)
.\scripts\ui-smoke-test.ps1

# 5. Publish the lite and full staging builds under dist\
.\scripts\publish.ps1

# 6. Full pre-commit/pre-release verification (build, tests, UI smoke, publish, and artifact checks)
.\scripts\verify.ps1
```

The scripts build as needed and echo the full `dotnet` arguments; any failing command exits with a non-zero code. Use `-Configuration Debug` or `-Configuration Release` to select a single configuration (`build.ps1`, `test.ps1`, `ui-smoke-test.ps1`), `-NoBuild` with `test.ps1`, and `-Mode FrameworkDependent` or `-Mode SelfContained` with `publish.ps1` to publish only one variant. `verify.ps1` also supports `-SkipTests`, `-SkipUiSmoke`, and `-SkipPublish`. `ui-smoke-test.ps1` runs only the lightweight `core` smoke by default; add `-Profile Full` for all detailed regressions, or `-Detail popup,styles,settings-layout,release-notes,main-menu,lan-mode` to select individual groups. `verify.ps1` automatically runs `full` on one selected build configuration and `core` on the other build outputs and both publish directories. If your PowerShell execution policy blocks scripts, run `powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\verify.ps1`, or follow [Build and Compilation](docs/编译与构建.md) to run the commands manually.

Both publish directories contain `TongaPilotLauncher.exe` (`dist\` is not tracked). The Release ZIP assets are named `Tonga-Pilot-x.y.z-win-x64-lite.zip` and `Tonga-Pilot-x.y.z-win-x64-full.zip`. The lite root contains the native bootstrap and `runtime\`; its bundled runtime is `runtime\Tonga.dll` and its managed payload is under `runtime\app\`, and it requires the .NET Runtime 8 or later installed on the PC. The full build is a single-file exe that keeps `Tonga.dll` beside it and runs directly. Both editions include the Windows App SDK 1.8 / WinUI 3 app-local runtime. See [CI and Merge Verification](docs/CI与合并验证.md) and [Build and Compilation](docs/编译与构建.md) for the full verification scope.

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

- [MarneBF/Tonga-Bots](https://github.com/MarneBF/Tonga-Bots) — original bot plugin repository and source of the upstream behavior logic
- [mkswel/Tonga-Bots](https://github.com/mkswel/Tonga-Bots) — the original repository adapted for this launcher; the plugin is downloaded by the user through the launcher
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
