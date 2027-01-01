<h1 align="center">
  <img src="src/TongaPilot.App/Assets/launcher-icon.svg" alt="Tonga-Pilot project icon" width="78" height="78"> <img src="src/TongaPilot.App/Assets/tonga-pilot-wordmark.svg" alt="TONGA PILOT" width="600">
</h1>

<p align="center">
  An independent open-source launcher for the TONGA runtime for <em>Battlefield V</em>, for <strong>Windows 10 / 11 x64</strong>
</p>

<p align="center">
  <a href="https://github.com/OldCat-CN/Tonga-Pilot/releases"><img src="https://img.shields.io/badge/version-1.6.0-blue?style=flat" alt="version 1.6.0"></a>
  <a href="https://dotnet.microsoft.com/en-us/download"><img src="https://img.shields.io/badge/.NET-%E2%89%A58.0-f97316?style=flat" alt=".NET ≥8.0"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-GPL--3.0-green?style=flat" alt="license GPL-3.0"></a>
  <a href="https://github.com/OldCat-CN/Tonga-Pilot/stargazers"><img src="https://img.shields.io/github/stars/OldCat-CN/Tonga-Pilot?label=stars&amp;style=flat&amp;color=dfb317" alt="GitHub stars"></a>
  <a href="https://github.com/OldCat-CN/Tonga-Pilot/issues"><img src="https://img.shields.io/badge/issue-welcome-8b5cf6?style=flat" alt="Issue welcome"></a>
</p>

<p align="center">
  English | <a href="README.md">简体中文</a>
</p>

Tonga-Pilot no longer depends on the original `TongaLauncher.exe`: a single **Start Game** entry handles launch, runtime loading, and connection. You can then browse and join online servers, create and manage online or LAN rooms, adjust server settings, and use administrative tools. Online features are compatible with the original `Tonga.dll` and the official TONGA public directory. The frontend has been rewritten in WinUI 3 and supports Simplified Chinese and English.

> [!NOTE]
> **Version status**: latest release version [`1.6.0`](https://github.com/OldCat-CN/Tonga-Pilot/releases/tag/v1.6.0) (see [Version history](docs/releases/版本更新说明.md); the linked document is in Simplified Chinese).
>
> This project is only a launcher shell. Running it still requires *Battlefield V* and the Steam / EA launch environment installed on the same PC, and is subject to their original licenses.


## Usage Restrictions and Prohibitions

> **Read before use: this launcher and all of its features may only be used on TONGA servers and private LAN servers. They must not be used on official Battlefield V servers or official community servers.**

> **Going offline after launch is mandatory and cannot be disabled.** Before launching or connecting, the launcher verifies that the selected `Tonga.dll` supports the forced-offline handshake and refuses to continue otherwise. Forced offline only changes the BFV/EA online status display; it does not bypass EA/Steam sign-in or the server restrictions below.

- **Permitted use**: This launcher and related features (including but not limited to launch and injection, temporary EAAC handling, RCON connections, room creation/joining, the room console, console, administrative commands, map rotation, server settings, and LAN discovery/direct connections) may only be used on:
  - TONGA servers accessed through the TONGA runtime;
  - Private LAN servers on a private IPv4 network or on a joined virtual LAN (for example, Radmin VPN) that you host yourself or that the server owner has explicitly authorized.
- **Prohibited use**: Do not use this launcher or any of its features on official Battlefield V servers, official community servers, or any other server outside the permitted scope above without the server owner's explicit authorization. Do not use this launcher to circumvent the terms of service, anti-cheat rules, or community guidelines of EA, Steam, any server, or TONGA.
- These restrictions do not change the original licenses and terms of *Battlefield V*, `Tonga.dll`, TONGA, or their services; this project's license or distribution does not grant permission to use any official server, official community server, or third-party server.


## Introduction Video

- [Watch the Tonga-Pilot introduction video on Bilibili](https://www.bilibili.com/video/BV1jV2wzNEUq/) (Simplified Chinese)


## Key Features

- **One-click launch**: Supports launching the game through Steam/EA (Epic Games Store installations are detected automatically and launched through EA); after a successful launch, room, console, settings, and administration features unlock.
- **Mandatory go-offline after launch**: There is no auto-offline switch. After connecting and once the game reaches the main menu, the launcher automatically asks TONGA to put BFV offline. If the selected `Tonga.dll` does not support the forced-offline handshake, the launcher refuses to launch or connect. This only changes the online status display; the game is not fully offline and EA/Steam sign-in is still required. Do not use the launcher to join official or official community servers.
- **MOD management**: The Start page MOD card shows only the number of enabled MODs, and displays a notice only when imported local updates exist, enabled plugins have not been installed, the enabled list has uninstalled changes, or the installed record is invalid; no notice is shown when there is nothing to report. Importing, installing, enabling, ordering, uninstalling, and applying updates happen on the dedicated MOD Management page. The page has two columns. In both lists, the title prefers the catalog title in the current interface language when catalog metadata matches the current source and full file hash; otherwise it falls back to the title embedded in the `.fbmod` package. The Local Plugin Catalog on the left stores original `.fbmod` files directly and provides a local-plugin search box plus “Import” (`.fbmod` only), “Open Plugin Folder”, “Refresh”, local plugin selection, and per-row “Delete”. The search filters the left list immediately by title, author, category, or file name; it changes only what is displayed, keeps selections and queue order intact, and Save Changes still uses the complete pending install queue. Checking an uninstalled local plugin immediately appends it to the end of the unified right-hand list with the status “Waiting to install”; it can be dragged anywhere among installed plugins, reordered with the arrows, or removed with “Remove” without a separate install step. The actual order of the right-hand list is the final installation order. Save Changes saves and installs enabled plugins and pending plugins in that listed order. The button stays visible at the top-right of the right column and is disabled whenever there is nothing to save, including an empty right column; an empty right column shows a centered geometric emblem with “No plugins installed”. The bottom-right corner of the MOD Management page reminds you to read the MOD description on the details page or source page before use; report issues related to running on GitHub and contact the original author for MOD-specific issues. You can also drop `.fbmod` files into `%LOCALAPPDATA%\TongaPilot\mods` and click “Refresh”. The unified list on the right contains both installed plugins and pending plugins. Installed rows provide enable/disable, apply update, and “Uninstall”; all right-hand rows can be dragged or reordered with the arrows. “Save Changes” applies right-side enable and order changes together with pending plugins. Selecting plugins or changing the order immediately checks declared incompatibilities, required dependencies and version ranges, load-order constraints, duplicate files, and multiple versions of the same plugin. Dependency versions prefer the standardized catalog version (for example v1 is equivalent to 1.0.0) and remain compatible with older package-version text. Declared incompatibilities, missing dependencies, dependency version mismatches, and load-order violations are shown as risks that require confirmation when you click “Save Changes”; the dialog lets you choose “Install with Risks” or “Cancel”. Duplicate file names and multiple versions of the same plugin still block saving. Manually imported or dropped plugins without catalog metadata remain installable and show a notice that those checks could not be completed. Unsaved changes exist only for the current launcher session and are discarded on close, restoring the currently installed state. Disabled plugin cards appear grayed out. Both sides show the packaged icon, title, author, category, and version, with a placeholder when no icon is available. The original `.fbmod` always stays in the plugin folder: “Uninstall” on the right removes only installed data, while “Delete” on the left removes the original file and also uninstalls it when installed. When an uninstall invalidates the current installation and enabled plugins remain, the page states that those plugins must be reinstalled and the single “Save Changes” button reinstalls them; opening “Browse MOD Catalog” does not trigger the leave prompt and keeps the current session draft and pending install queue; returning, switching to other pages, or closing with unsaved enable/order changes or enabled plugins that still lack an installation prompts “Save Changes and Go Back / Discard Changes and Go Back / Cancel”. Discarding restores the active installed configuration when one exists and clears the pending install queue; effective uninstalls or applied updates are not undone. Merely selecting pending plugins does not trigger that prompt. The installation status line appears only when action is needed, combines pending additions and enable/order changes into “N changes”, and tells you to click “Save Changes” after reviewing them, and adds the number of risks when confirmation is needed; it is hidden when the state matches the active installation. Selecting pending plugins, enabling/disabling, dragging, and reordering no longer write duplicate temporary messages to the header status area. Moving rows with the arrows or dragging updates only affected entries, keeps the status area at a stable height, and avoids whole-list flicker. Enabling, reordering, or the pending queue does not change the game's current loaded result until you click “Save Changes” (the pending count is shown when enabled-state or order changes exist; with no enabled or pending plugins, saving disables the currently installed MOD data). The installation dialog shows a large numeric percentage, an auto-scrolling step list with the current step highlighted, and a cancel action that removes incomplete data from that attempt. Only installed plugins participate in launch. Packages downloaded and verified from the catalog keep a versioned details snapshot matched to the file hash. Every row in both columns shows a current HUD-style Details button directly above the red action button (Delete / Uninstall / Remove). Only plugins with verified catalog provenance can click it; clicking opens a read-only HUD dialog with the summary, description, dependencies, source, and file information. The dialog now shows four metric tiles at the top (version, size, updated date, state), numbered sections, a dependency card with a count of items to review, and side-by-side technical and source cards, with the technical information expanded by default and still collapsible. For directly imported or dropped plugins the button stays visible but is disabled. The dialog does not change the two-column layout, scroll position, or unsaved state, and offers no install, enable, or uninstall actions.
- **MOD catalog and multi-select download**: Click “Browse MOD Catalog” in the MOD Management page header to browse the Tonga-Pilot-Mod catalog with dynamic categories, search, and details, then check several MODs and choose “Download Selected”. The left category list is shown immediately from a launcher-maintained local category field; after a catalog refresh only changed categories are added, removed, or updated. The rounded slot on each mod card shows the catalog’s 96×96 thumbnail, loaded on demand and cached by digest instead of downloading the original icon; the category glyph remains when it is missing or fails. The list shows 20 MODs per page, with First, Previous, Next, and Last controls at the bottom plus the current page and total count; changing filters or search returns to page 1. Refresh progress and status messages are shown at the bottom left of the list. Author tags on MOD cards show only the author names without the “Author” prefix, release-package badges show the release tag text without a prefix, and sizes below 1 MB are shown in KB. Downloads no longer open the centered queue popup automatically: the “Download Queue” button in the page header shows a numeric badge for unfinished items, and clicking that button opens the popup, where each item shows progress and can be canceled individually or all at once. More downloads can be added with “Download” or “Download Selected” while the queue is running; a successful enqueue shows a chip flying to the header button and updates the badge, and downloads and imports keep the interface responsive. Verified packages are added to the local plugin folder after their size and SHA-256 match; nothing is installed automatically and game files are not changed. Installation still happens on the MOD Management page. The right-hand MOD detail card includes a separate “Attachments / Documents” section for author-provided guides, source archives, or other reference files, showing each attachment’s title, role, file name, size, and description. Each attachment is saved to a user-selected location after size and SHA-256 verification; it never enters the package queue, local plugin folder, or game directory, is not opened or executed automatically, and is never shown as downloaded or installed. Settings & Diagnostics provides the MOD catalog GitHub repository, CNB mirror repository, and branch. The catalog is always read from `catalog/index.json` in the repository; branches are synced from the real remote branches and can be selected, the CNB mirror is tried only when GitHub is unreachable, and saving applies on the next catalog refresh. The MOD list groups and sorts by release package by default, with recently updated, name, and size still available in the sort selector. When the catalog provides release tags, cards and details show the `<tag>` text directly without a prefix; older catalogs without tags remain readable and fall back to publication or update time.
- **Read-only MOD lists**: The Main Menu’s “More tools” card places “MOD List” directly below “Bot Behavior”, and the host room control page’s Room Tools adds “Applied MODs”; both open the same read-only Current MODs page for the MODs actually loaded for this launch and their load order. Details can show descriptions, dependencies, source, technical facts, or only the basic information available in the list, with no install, enable, reorder, uninstall, or update actions. The MOD check strip in LAN room details keeps one “MOD List” button that opens a page comparing the host and local lists; each row can open read-only details, while Recheck, Copy Host List, and the confirmed Close Game and Open MOD Management recovery path remain available. Rows on both the Current MODs page and the LAN MOD List page prefer the catalog title in the current interface language when catalog metadata matches the current source and full file hash; otherwise they fall back to the launch or host/local manifest title, and Copy Host List uses the same display names. The Current MODs page keeps only Back in the top navigation, while the MOD List page keeps Back and Main Menu.
- **LAN MOD verification**: After a host creates a LAN room, the launcher automatically provides the MOD content list that was actually loaded for that launch. When a player opens the LAN room details, the launcher checks that list automatically; missing, extra, version-mismatched, content-mismatched, or order-mismatched MODs disable joining and can be reviewed in the read-only MOD List page with both manifests. The load order must also match the host. The host does not approve or view member results; the host control page only offers a read-only view of the locally applied MODs. Changing MODs requires closing the game, adjusting them on the MOD Management page, and launching the game again. Online rooms do not perform this check.
- **Online server browsing**: Supports the TONGA public server directory.
- **Room and server settings**: Supports online and LAN hosting with 49 Community Games settings, an editable primary map with a follow-up rotation queue, and room defaults.
- **LAN play**: Supports automatic discovery within the same private IPv4 or virtual LAN subnet, as well as targeted lookup and joining through a single host IP (which may be on another subnet) or a Share Code; point-to-point `/32` virtual adapters such as Tailscale support targeted lookup only.
- **Bot plugin adaptation**: Adapted from [MarneBF/Tonga-Bots](https://github.com/MarneBF/Tonga-Bots), supporting 20 in-match bot behavior controls, server equipment rule compliance, and [Pro plugin](https://space.bilibili.com/435139199) adaptation (flares, smoke, vehicle repairs, vehicle follow, Iwo Jima routes, and more). See [Bot Plugin Adaptation](docs/人机插件适配.md).
- **Bot plugin status and updates**: Supports one-click updates to the latest bot plugin, custom code repositories and a configurable CNB mirror; progress stays smooth and the interface remains responsive while downloading and installing.
- **Tonga launcher fixes**: Compared with the original launcher, adds LAN play, local persistent configuration storage, and other features; fixes broken room-setting changes, leftover Battlefield 1 settings, broken weapon list loading, broken team switching, and crashes when kicking bots.
- **Language support**: Supports Simplified Chinese and English.


## Screenshots

The screenshots below show the English interface; click an image to view it at full size.

<table>
  <tr>
    <td align="center" width="50%">
      <a href="docs/assets/screenshots/en/start-page.png"><img src="docs/assets/screenshots/en/start-page.png" alt="Start Page" width="100%"></a><br>
      <sub>Start Page</sub>
    </td>
    <td align="center" width="50%">
      <a href="docs/assets/screenshots/en/main-menu.png"><img src="docs/assets/screenshots/en/main-menu.png" alt="Main Menu" width="100%"></a><br>
      <sub>Main Menu</sub>
    </td>
  </tr>
  <tr>
    <td align="center" width="50%">
      <a href="docs/assets/screenshots/en/online-room-list.png"><img src="docs/assets/screenshots/en/online-room-list.png" alt="Online Room List" width="100%"></a><br>
      <sub>Online Room List</sub>
    </td>
    <td align="center" width="50%">
      <a href="docs/assets/screenshots/en/lan-room-setup.png"><img src="docs/assets/screenshots/en/lan-room-setup.png" alt="LAN Room Setup" width="100%"></a><br>
      <sub>LAN Room Setup</sub>
    </td>
  </tr>
  <tr>
    <td align="center" width="50%">
      <a href="docs/assets/screenshots/en/room-control.png"><img src="docs/assets/screenshots/en/room-control.png" alt="Room Control" width="100%"></a><br>
      <sub>Room Control</sub>
    </td>
    <td align="center" width="50%">
      <a href="docs/assets/screenshots/en/game-mode-and-maps.png"><img src="docs/assets/screenshots/en/game-mode-and-maps.png" alt="Game Mode and Maps" width="100%"></a><br>
      <sub>Game Mode and Maps</sub>
    </td>
  </tr>
  <tr>
    <td align="center" width="50%">
      <a href="docs/assets/screenshots/en/server-settings.png"><img src="docs/assets/screenshots/en/server-settings.png" alt="Server Settings" width="100%"></a><br>
      <sub>Server Settings</sub>
    </td>
    <td align="center" width="50%">
      <a href="docs/assets/screenshots/en/bot-behavior.png"><img src="docs/assets/screenshots/en/bot-behavior.png" alt="Bot Behavior" width="100%"></a><br>
      <sub>Bot Behavior</sub>
    </td>
  </tr>
</table>


## Quick Start

### Requirements

- **Operating system**: Windows 10 / 11 x64
- **Game**: *Battlefield V* installed (the launcher detects it automatically; you can also select `bfv.exe` manually in “Settings and Diagnostics”)
- **Runtime environment**: Both editions ship the managed and native components required by Windows App SDK 1.8 / WinUI 3, so Windows App Runtime does not need to be installed separately.
  - **lite** (Release ZIP file name ends in `-win-x64-lite.zip`): requires the x64 **.NET Runtime 8 or later** (the highest installed major version is used). The native launcher in the root starts the WinUI payload under `runtime\app\`; copying only the root exe is not sufficient. If .NET is missing at startup, a system dialog offers the official .NET download page and the full release page; after installing it, select Check again.
  - **full** (Release ZIP file name ends in `-win-x64-full.zip`): the single-file exe embeds .NET 8 and the WinUI 3 / Windows App SDK payload and works out of the box; keep `Tonga.dll`, `bots`, and `Frosty` beside it.
- **Permissions**: Before launch, the launcher temporarily renames `EAAntiCheat.GameServiceLauncher.exe` in the BFV folder; if the folder is not writable, run the launcher as administrator.

### Steps

1. **Fully exit the game processes**: Make sure no `bfv.exe` or EAAC process is running.
2. **Check paths (recommended for first use)**: Open `TongaPilotLauncher.exe`, click “Settings and Diagnostics” on the Start page, and confirm that the `bfv.exe` and `Tonga.dll` paths are correct. Language can be switched immediately from the drop-down at the right of the bottom status bar; the current value stays visible and you can select languages repeatedly. If you are unsure, click “Help” in the bottom status bar to see the buttons and functions of each module.
3. **Prepare and start the game**: To use MODs, open “MOD Management” from the Start page MOD card. You can click “Import” in the Local Plugin Catalog on the left to select `.fbmod` files (or drop files into the plugin folder and click “Refresh”), or click “Browse MOD Catalog” in the page header to download and verify packages from Tonga-Pilot-Mod; downloading never installs them automatically, so still select the plugins to install. Checking a plugin appends it to the end of the unified right-hand list with the status “Waiting to install”; drag it anywhere among installed plugins, use the arrows to reorder rows, or click “Remove”, then review the checks and click “Save Changes” on the MOD Management page and wait for the step progress dialog to finish. When Save Changes installs or repairs MODs, the launcher asks for administrator permission and deploys the bundled Frosty game-side loader (`CryptBase.dll`): a matching pre-existing loader is reused, a missing one is deployed, and an unrecognized one is never overwritten. If `bcrypt.dll` exists in the game folder, it is first backed up to the launcher data folder and verified before being moved away. Disabling all MODs or uninstalling so that no installation remains restores the original layout and never removes a pre-existing matching loader. Installed plugins remain in the same list, where you can continue to drag or use the arrows to order them and enable or disable them, then click “Save Changes” to apply. Unsaved right-side changes exist only for the current launcher session and are discarded on close, restoring the currently installed state; opening “Browse MOD Catalog” does not trigger the leave prompt and keeps the draft and pending install queue for the return trip; choosing “Discard Changes and Go Back” when leaving immediately restores the active installed configuration and clears the pending install queue; pending items are also kept only for the current launcher session. Save Changes first checks declared incompatibilities, required dependency versions, and load-order constraints; those issues appear as risks that require confirmation, and the dialog offers “Install with Risks” or “Cancel”. Duplicate file names and multiple versions of the same plugin still block saving. Dependency checks prefer the standardized catalog version and remain compatible with older package-version text. Manually imported plugins without catalog dependency metadata remain installable and only show a notice that those checks could not be completed. “Uninstall” on the right keeps the original file; “Delete” on the left removes it. When an uninstall leaves enabled plugins requiring reinstallation, they are regenerated and loaded only after you click “Save Changes”, and leaving the page prompts you to save or discard your changes. The installation status line combines pending additions and order changes into one count, hides itself when consistent, tells you to click “Save Changes”, and adds the number of risks when confirmation is needed. The dialog shows a numeric percentage for the current step and automatically scrolls to the highlighted row; you can cancel at any time, and canceling removes only the incomplete data from that attempt. Starting the game only validates and loads the installed result; it never installs automatically, and then continues through the same EAAC, Steam/EA launch, `Tonga.dll` injection, and connection flow. If plugins are enabled but nothing has been installed, launch first asks whether to start without MODs; if BFV game files change or the active installation data fails its integrity check, the launcher asks you to reinstall on the MOD Management page. A launcher installation-component or Frosty-component update alone does not block an already complete MOD data pack; the next explicit Save Changes rebuilds it with the current components. After a successful launch, room, console, settings, and administration features unlock; they lock again when the connection is lost. When the running game exits or the control connection is lost unexpectedly, the launcher shows a corresponding confirmation notice, updates its status, and returns to the Start page. If launch makes no progress for a long time or fails repeatedly, the status card can show “Clean Up Background Processes” as needed; confirm the cleanup and click “Start Game” again.
4. **Use the feature pages**: After connecting you enter the Main Menu; use the Online and LAN theaters on the left and the “More tools” card on the right to access each feature page:
   - The dual-theater deck groups actions by connection mode: the Online theater opens “Create Online Match” and “Join Online Match”, while the LAN theater opens “Create LAN Match” and “Browse LAN Matches”;
   - The server rules appear directly on the right side of the online and LAN room setup pages, so you can adjust them before creating a room. The map queue can be edited on the “Game Mode and Maps” page.
   - In the online room list, click a room to view its details and join or spectate.
   - In the LAN room list, select a room to open its details and confirm joining; with no room selected, View Details and Copy Share Code stay disabled and use the same muted gray.
   - The LAN room detail MOD check strip has a single “MOD List” button that opens a read-only comparison of the host and local lists. When the MODs differ from the host, joining is unavailable; follow the prompt to close the game, install matching content on the MOD Management page, launch the game again, and return to the room.
   - “MOD List” in the Main Menu’s “More tools” card and “Applied MODs” on the host control page open the read-only Current MODs page; it does not change installed content, enablement, ordering, or room settings. Online member room details do not show an unreliable host MOD entry.
   - When using a broadcast-capable virtual LAN such as Radmin VPN, finish joining that network first and select the matching adapter under “LAN Adapter”; automatic discovery is supported. Point-to-point `/32` virtual adapters such as Tailscale support targeted lookup only. On larger physical subnets (such as campus networks) or point-to-point virtual adapters, enter the host IP or a full Share Code for a targeted lookup, and the full Share Code is recommended first.
   - To adjust bots, open the shared “Bot behavior” page from the Main Menu or the online or LAN room control page.
5. **Update the launcher**: By default, the launcher automatically checks for the latest Release on startup; when a new version is available, click “Update now”. Fully exit Battlefield V before updating. The launcher downloads and verifies the update, then installs it and restarts automatically. Progress stays smooth and the interface remains responsive during download and verification. The “Launcher Update” section of the settings page lets you change the GitHub update repository and the CNB mirror repository; the mirror is tried only when GitHub is unreachable.
6. **Finishing and exiting**: Click “Launch Page” at the top of the Main Menu to open a confirmation. After you choose “Close Game and Return”, the launcher closes the Battlefield V instance launched by this launcher and returns to the launch page once it exits, without ending Steam or EAAC services. When closing the launcher while the Battlefield V process tracked by this launcher is still running, a confirmation offers “Close Game and Exit” and “Cancel”. Confirming closes the game (force-ending it if it does not respond), waits for it to exit, and then closes the launcher; Cancel keeps the launcher open. Games not tracked by this launcher are not closed.

> [!TIP]
> **LAN mode tip**: Tonga-Pilot 1.5.0 upgrades LAN LL1 to v3, which is incompatible with the old v2 used by 1.4.0. Hosts and players using the new version cannot discover or join older hosts or players, and older hosts or players cannot discover or join a room hosted by the new version. The host and all players need to use the same version of Tonga-Pilot. Physical adapters require an RFC1918 private address; virtual adapters reported by Windows may use their own address range without a fixed product-name list. `Radmin`, `Hamachi`, `ZeroTier`, `Tailscale`, `WireGuard`, `EasyTier`, `Astral Game`, and other current or future virtual adapters of the same kind are recognized automatically. Virtual adapters that carry subnet broadcasts can normally use automatic discovery; point-to-point virtual adapters that present a single `/32` address, such as Tailscale by default, are recognized and selectable but support targeted lookup only (host IP or Share Code), not automatic discovery. Before hosting a LAN room, ensure that the inbound UDP 25200 rule for `bfv.exe` is not blocked by the firewall. The game still requires EA/Steam sign-in.

## Feature Support and Roadmap

- [x] TONGA public server directory loading, search, and joining
- [x] LAN room creation and direct LAN play
- [x] Virtual LAN play support
- [x] Fixed room-setting changes not taking effect
- [x] Fixed weapon list loading
- [x] Fixed vehicle list loading
- [x] Fixed in-match team switching
- [x] Fixed crashes when kicking bots
- [x] Room settings synced with the official Battlefield V configuration; removed leftover Battlefield 1 settings
- [x] 20 bot behavior controls and per-team application
- [x] Launcher automatic updates
- [x] Virtual LAN play
- [x] Campus network LAN play
- [x] Bots obey weapon restrictions
- [x] Fixed disable-pre-round state synchronization
- [x] Anonymous online count
- [x] Added Weekly Experience maps
- [x] Fixed bots getting stuck in the Happy Hole on Iwo Jima
- [x] Fixed bots abandoning vehicles during the retreat phase
- [ ] Close room feature integration
- [ ] Map rotation integration with in-game rotation
- [ ] In-game room details page integration
- [ ] In-match state controls
- [ ] Assign vehicles to bots
- [ ] Restrict specific individual weapons/vehicles
- [ ] Weather control
- [ ] Bot vehicle yielding
- [x] MOD support
- [x] LAN MOD consistency check (content and load order must match)

## File Layout and Data Locations

### Release Package Structure and Data Directories

```text
lite (framework-dependent)/
├── TongaPilotLauncher.exe   # Native bootstrap (checks .NET, then starts the managed payload)
└── runtime\
    ├── Tonga.dll            # Bundled TONGA runtime (Tonga-Admin-V9 + LAN patch + specialization reset fix)
    └── app\                 # Managed WinUI 3 payload, Windows App SDK local files, XAML resources and Frosty components

full (self-contained)/
├── TongaPilotLauncher.exe   # Self-contained single-file launcher
├── Tonga.dll                # Bundled TONGA runtime
└── Frosty\                   # MOD installation component and Frosty runtime

```

- The bundled `Tonga.dll` saves soldier loadouts and vehicle appearance choices in separate files under `%LOCALAPPDATA%\TongaPilot`. Existing vehicle appearance selections in a room take priority.
- When the game first loads soldier gear, it automatically imports valid `LoadoutV6-A.bin` and `LoadoutV6-B.bin` files from `%APPDATA%\TONGA\Profiles` if neither local save exists. The originals stay in place. Future changes are saved only in the new directory. Older versions continue to use the original directory.
- On first launch, the launcher imports missing launcher data from the old program directory and the previous `%LOCALAPPDATA%\TongaLan`, keeping the originals. It migrates map, mode and proxy options to room defaults. Other TONGA runtime files are not copied automatically. Import `Tonga.cfg` host defaults and `ServerSettings.txt` explicitly in the UI. Join and RCON passwords are excluded.
- MOD files are stored flat in `%LOCALAPPDATA%\TongaPilot\mods` with their original `.fbmod` file names (drop files there, then click “Refresh”); the local plugins, plugin-management membership, and committed enabled state and order are stored in `%LOCALAPPDATA%\TongaPilot\profiles\mods.json` (the pending install queue and unsaved enable/order drafts stay only in the current launcher session memory), the active installed result in `%LOCALAPPDATA%\TongaPilot\profiles\active-mod-build.json`, the game-folder loader layout in `%LOCALAPPDATA%\TongaPilot\profiles\game-loader.json` (with quarantined original `bcrypt.dll` backups under `%LOCALAPPDATA%\TongaPilot\game-loader-backup`), icons extracted from MODs in `%LOCALAPPDATA%\TongaPilot\mod-icons`, installation task files and cache manifests in `%LOCALAPPDATA%\TongaPilot\mod-builds`, the persistent resource index cache in `%LOCALAPPDATA%\TongaPilot\cache\frosty`; catalog snapshots and the local category field are under `%LOCALAPPDATA%\TongaPilot\catalog`, and download staging is under `%LOCALAPPDATA%\TongaPilot\cache\catalog`; generated game data is in `<BFV>\ModData\TongaPilot-<installation-id>`. MOD installation runs only from an explicit action on the MOD Management page and never starts BFV. Launch only loads the installed result, and the final launch still goes through the launcher's existing EAAC, Steam/EA, runtime injection and connection flow.
- **`Tonga.dll` load priority**: `user-selected path` > the bundled `Tonga.dll` shipped with the launcher > `%APPDATA%\TONGA\Tonga.dll`. The lite copy lives at `runtime\Tonga.dll`; the full copy sits beside the main executable. The current bundled copy is based on Tonga-Admin-V9 with the [TongaLanPatch](tools/TongaLanPatch/README.md) LAN patch and specialization reset fix applied. See [runtime/README.md](runtime/README.md) for the source, size, and SHA-256 checksum. Normal startup does not modify runtime files; launcher automatic updates replace only the release payload in the installation directory after Battlefield V has exited and the complete package has been verified, never the user-selected copy, `%APPDATA%\TONGA`, or files in the game directory.
- **Automatic updates and file cleanup**: After fully verifying a new lite package, the updater prepares a candidate installation directory and switches the bootstrap and `runtime\` trees as a unit. Bot plugin sources are downloaded by the user into `%LOCALAPPDATA%\TongaPilot\bot-plugin` and are never included in launcher releases or overwritten by launcher updates. User settings, logs, update caches and Bot data remain outside the installation directory.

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
├── tools/TongaPilot.FrostyBuilder/ # MOD installation component and Frosty auto-launch/game-folder write guards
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

The scripts build as needed and echo the full `dotnet` arguments; any failing command exits with a non-zero code. Use `-Configuration Debug` or `-Configuration Release` to select a single configuration (`build.ps1`, `test.ps1`, `ui-smoke-test.ps1`), `-NoBuild` with `test.ps1`, and `-Mode FrameworkDependent` or `-Mode SelfContained` with `publish.ps1` to publish only one variant. `verify.ps1` also supports `-SkipTests`, `-SkipUiSmoke`, and `-SkipPublish`. `ui-smoke-test.ps1` runs only the lightweight `core` smoke by default; add `-Profile Full` for all detailed regressions, or `-Detail popup,styles,settings-layout,release-notes,main-menu,lan-mode` to select individual groups. `verify.ps1` automatically runs `full` on one selected build configuration and `core` on the other build outputs and both publish directories.

Both publish directories contain `TongaPilotLauncher.exe` (`dist\` is not tracked). The Release ZIP assets are named `Tonga-Pilot-x.y.z-win-x64-lite.zip` and `Tonga-Pilot-x.y.z-win-x64-full.zip`. The lite edition requires the .NET Runtime 8 or later installed on the PC. The full edition runs directly. See [CI and Merge Verification](docs/CI与合并验证.md) and [Build and Compilation](docs/编译与构建.md) for the complete verification scope.

## Documentation Index and References

The design and development documents below are written in Simplified Chinese.

- **Project design and development documents**:
  - [Overall Design and Implementation](docs/整体设计与实现.md) — project scope, layered architecture, launch and protocol flow
  - [UI Design and Implementation](docs/UI设计与实现.md) — HUD theme, window structure, interaction rules, and localization
  - [Architecture and Collaborative Development](docs/架构与协同开发.md) — page modules, online/LAN separation, and version coordination
  - [CI and Merge Verification](docs/CI与合并验证.md) — automated checks, branch protection, and release builds
  - [TONGA Runtime Interface and Behavior Constraints](docs/TONGA运行时接口与行为约束.md) — injection timing, control protocol, and directory API
  - [LAN Runtime Mode](docs/局域网运行时模式.md) — LAN patch, session file, and verification scope
  - [Bot Plugin Adaptation](docs/人机插件适配.md) — bot plugin management, behavior controls, server equipment rules, Pro gameplay, and staged Firestorm adaptation
  - [TongaLanPatch Build Notes](tools/TongaLanPatch/README.md) — V9 baseline, patch build, and hashes
  - [Release Notes](docs/releases/版本更新说明.md) — summary of released versions
  - [Documentation Overview](docs/README.md) · [Historical Development and Verification Records](docs/development/README.md) · [Contributor Guidelines (AGENTS.md)](AGENTS.md)

## Acknowledgements

- [MarneBF/Tonga-Bots](https://github.com/MarneBF/Tonga-Bots) — original bot plugin repository and source of the upstream behavior logic
- [mkswel/Tonga-Bots](https://github.com/mkswel/Tonga-Bots) — a version adapted for this launcher based on the original repository
- [MARNE / TONGA Launcher API Wiki](https://marne.io/wiki/launcher-api) — Tonga runtime and server API documentation
- [BFV-Tonga-Toolkit](https://github.com/mkswel/BFV-Tonga-Toolkit) — Tonga-Admin-V9 runtime baseline and Longa background reference
- [丶Open丶](https://space.bilibili.com/415556963) — Battlefield V multiplayer integration pack V4, virtual LAN play reference
- [坤儿是萌新](https://space.bilibili.com/435139199) — author of BFV 人机整合包 Pro 版; reference for bot behavior logic improvements and source of the Iwo Jima routes

## License

The launcher source in this repository is licensed under the **[GNU GPL v3.0](LICENSE)**.  
*Battlefield V*, `Tonga.dll`, the official TONGA service, and related third-party components remain the property of their respective owners and are subject to their own licenses; this project's source license does not automatically cover those third-party components.

The launcher is intended for non-commercial community use. *Battlefield V* and related rights belong to Electronic Arts Inc. / DICE.

## Star History

<a href="https://www.star-history.com/?type=date&repos=OldCat-CN%2FTonga-Pilot">
 <picture>
   <source media="(prefers-color-scheme: dark)" srcset="https://api.star-history.com/chart?repos=OldCat-CN/Tonga-Pilot&type=date&theme=dark&legend=top-left" />
   <source media="(prefers-color-scheme: light)" srcset="https://api.star-history.com/chart?repos=OldCat-CN/Tonga-Pilot&type=date&legend=top-left" />
   <img alt="Star History Chart" src="https://api.star-history.com/chart?repos=OldCat-CN/Tonga-Pilot&type=date&legend=top-left" />
 </picture>
</a>
