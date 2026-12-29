# RbxManager

**Manage all your Roblox accounts in one window.**
Launch several accounts at once, see who is in which game, jump into a friend's server, and keep your clients under control.

Windows · single `.exe` · no installer · dark theme

> Not affiliated with Roblox Corporation. Use it only with accounts you own, and follow the Roblox Terms of Use.

---

## Quick start

1. Download `RbxManager.exe` from the [Releases](../../releases) page.
2. **Close Roblox**, then start RbxManager. (Windows SmartScreen may warn about an unsigned app: click **More info → Run anyway**.)
3. Click **Add Account** and paste the `.ROBLOSECURITY` cookie of an account you own. It is checked before it is saved.
4. Select one or more accounts, enter a **Game ID** and press **Launch Game**.

Keep RbxManager open while you play. See [Running several clients](#running-several-clients).

---

## Features

### Accounts
- Avatar, Robux, tags, description, search, pinning (★) and drag-and-drop ordering
- **Live status** that refreshes by itself every 15 seconds: Online, In Game, Offline
- **Current game**: the name of the game each account is playing right now
- Last-launch indicator, and accounts with an expired cookie turn red
- Import and export of cookies, plus a password-protected encrypted backup you can move to another PC

### Launching
- **Launch Game**: by Game ID, optionally on a specific server (Server ID)
- **Same Server** and **Random Servers**: switches that choose how *Launch Game* picks the server (one shared server, or a random server for each account). They never launch anything themselves
- **Join Small Server**: the smallest non-empty public server
- **Join Private**: private server links, including `roblox.com/share` invite links
- **Friends window**: friends of an account with their status and game, and a *Join Friend* button
- **Join User**: join a friend by username
- Favorite games, recent games, game search by name and an adjustable delay between launches
- **Server Browser**: public servers with players, ping, FPS and region. *Detect Region* checks every server in the list and can be stopped at any time

### Controlling clients
- **Close Selected** and **Close All Clients**, with a clear message when nothing is open
- Close frozen clients
- Close a client when its account has not been in a game for about 3 minutes (newly launched clients get time to load first)
- Close the old client when the same account is launched again
- Nothing ever starts automatically: clients launch only when you click a launch button

### Performance
- Low priority for launched clients (pinned accounts are skipped)
- CPU core limit per client
- FPS unlocker
- Tile all Roblox windows in a grid

### Interface
- Resizable dark window: drag any edge or corner
- Full color customization with presets (Tools → Appearance)
- **Compact mode** (Ctrl+M): hides the side panel and keeps only the account list
- Activity log, optional Discord alerts and tooltips on every control

---

## Running several clients

Roblox normally allows only one client at a time: when a new client starts and finds Roblox's single-client lock taken, it tells the older client to close. RbxManager takes that lock first (the `ROBLOX_singletonMutex` mutex and the `ROBLOX_singletonEvent` event) and holds it while it is open, so every client runs side by side.

For this to work:
- Start RbxManager **before** any Roblox client, and keep it open.
- If Roblox (or another copy of the app) already holds the lock, RbxManager warns you at startup. Close all Roblox windows, check Task Manager for a leftover `RobloxPlayerBeta.exe`, and start the app again.

---

## Your data and security

Everything is stored in `%APPDATA%\RbxManager`:

| File | Contents |
|---|---|
| `accounts.dat` | Accounts and cookies, encrypted |
| `settings.json` | Window, options, favorites and theme |
| `launch.log` | Activity log |

- The account list and the Discord webhook are encrypted with Windows DPAPI: they can only be read by your Windows user on your PC.
- Backups (`.amb`) use AES-GCM with a key derived from your password. **A lost backup password cannot be recovered.**
- Cookies are sent only to Roblox. Discord alerts contain only the username and the event, never a cookie.
- *Detect Region* sends only the game server's IP address to the third-party service `ip-api.com`.
- **Exported cookies are saved as plain text.** Anyone who gets that file can log in to those accounts. Prefer the encrypted backup, and never share your cookie with anyone.

---

## Requirements

- Windows 10 or 11, 64-bit
- The official Roblox client installed

## Good to know

- The app relies on Roblox web endpoints and the `roblox-player:` launch protocol. They are not officially documented and may change, which can temporarily break some features.
- Joining a friend works only while they are in a game and their status allows joining.
- Several clients at once need a capable PC: lower the graphics quality in Roblox if they run slowly.
