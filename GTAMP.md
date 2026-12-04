# `gtamp` — one-command setup for GTA V Story Mode Multiplayer

`./gtamp` installs and wires up the whole Milestone 1 stack on Linux/Proton:

- ScriptHookV (from dev-c.com, version-checked)
- ScriptHookVDotNet Enhanced (latest GitHub release)
- `GtaMp.Client.dll` + `GtaMpClient.ini` into `scripts/`
- `GtaMp.Shared.dll`, `LiteNetLib.dll` and
  `System.Diagnostics.DiagnosticSource.dll` into `scripts/` too. The packaged
  client embeds those with Costura.Fody, but SHVDN reflects over the assembly
  before any of its code runs, so the embedder's resolver never kicks in and
  the client fails to load with `Could not load file or assembly
  'GtaMp.Shared'`. `gtamp` unpacks them out of the client DLL automatically.
- Steam/Proton launch options (`WINEDLLOVERRIDES=...`)
- Real .NET Framework 4.8 + VC++ in the Proton prefix (via a private
  protontricks/winetricks setup, no root needed)
- Tailscale (install, login, IP/MagicDNS)
- Firewall opening for UDP 27015
- Start/stop the bundled UDP server

It is safe to re-run. Files it replaces are backed up under
`~/.local/share/gtamp/backups/`.

> **Story mode only.** Never launch GTA Online with the mod installed.

## Quick start

### On the machine that will host

```bash
cd "/home/chromium/Documents/GTA 5 Multiplayer"
./gtamp setup --name YourName     # first time: installs everything
./gtamp host                      # starts server + Tailscale, prints address
```

`host` prints something like:

```
Share:      100.101.102.103  (UDP 27015)
MagicDNS:   your-pc.tailnet-name.ts.net
```

Give that address to your friends.

### On each friend's machine

```bash
./gtamp setup --name TheirName
./gtamp join 100.101.102.103
```

Then launch GTA V in **Story Mode** and load a save. Both players need
Tailscale signed into the same tailnet. Invite them from the Tailscale admin
console (Machines → Invite).

If you are on the same LAN and do not want Tailscale, skip it:

```bash
./gtamp host --no-tailscale --no-firewall
./gtamp join 192.168.1.50 --no-tailscale
```

## Current build warning

ScriptHookV is version-locked. The latest release advertises GTA V Enhanced
`1.0.1158.13`, while this PC's exe reports `1.0.1158.16`. In practice
ScriptHookV detects `VER_EN_1_0_1158_13` and loads successfully, so `gtamp`
trusts `ScriptHookV.log` (`INIT: Success`) instead of only the exe version
string.

If ScriptHookV stops loading after a game update:

```bash
./gtamp check      # see what is supported now
./gtamp update     # install it
```

To ignore the version check and install the newest ScriptHookV anyway:

```bash
./gtamp update --i-know-what-im-doing
```

That installs it regardless of the game build. It may work, or it may stop
GTA V from launching until the files are removed; `gtamp` backs up whatever
it replaces.

## Proton / .NET requirement

ScriptHookVDotNet needs the **real** .NET Framework 4.8. Proton ships Wine
Mono, which pretends to be .NET 4.8 in the registry but makes SHVDN crash
with `ObjectDisposedException` in `InitTlsStuffForTlsContextSwitch`.

`gtamp status` inspects the prefix's `mscorlib.dll` and reports either
`Wine Mono (not real .NET 4.8)` or `.NET Framework 4.8+ (real)`. If it says
Wine Mono:

```bash
./gtamp proton
```

That creates a private protontricks environment under
`~/.local/share/gtamp/tools/` (no root required), downloads winetricks, and
runs `dotnet48 vcrun2019` against appid `3240220`. Close GTA V first; Steam
can stay open. Then launch story mode again.

Proton 11 / Wine 11 has a bug that makes the .NET 4.x installer fail with
`err:msi:extract_cabinet FDICopy failed`. If `gtamp` sees Wine 11, it
downloads **GE-Proton10-34** (~500 MB) into
`~/.local/share/Steam/compatibilitytools.d/` and uses it only for the
installer. The game itself can keep using Proton Experimental; the .NET
files live in the shared prefix.

Two more things that trip up manual `.NET` installs:

* **Windows version.** Wine prefixes start at Windows 2003. The .NET 4.8
  installer refuses to run there and exits with code `236`
  (`0x13EC`, "a stop block was hit or a system requirement was not met").
  `gtamp` sets the prefix to Windows 7 for the install and back to
  Windows 10 afterwards.
* **A damaged prefix never recovers.** If a `.NET` install was interrupted,
  later attempts keep failing with `FDICopy failed` even with a good Wine,
  because the MSI state inside the prefix is half-written. Rebuild it:

  ```bash
  ./gtamp proton --rebuild-prefix
  ```

  That recreates the prefix from scratch with GE-Proton10-34, installs
  .NET 4.8 + VC++ 2019, then copies your Rockstar saves, settings and login
  back in. The old prefix is kept at `compatdata/3240220/pfx.gtam-old` if
  anything goes wrong.

`./gtamp setup` also checks the prefix and offers to run this automatically.

## Commands

| Command | What it does |
| --- | --- |
| `./gtamp` | interactive menu |
| `./gtamp setup` | install/update everything |
| `./gtamp host` | Tailscale + firewall + start server, print share address |
| `./gtamp join <addr>` | set `ServerHost` in the client config |
| `./gtamp status` | game build, installed files, Tailscale, server state |
| `./gtamp check` | check dev-c.com/GitHub for compatible versions |
| `./gtamp update` | re-install ScriptHookV/SHVDN/client |
| `./gtamp proton` | install real .NET 4.8 + VC++ into the Proton prefix |
| `./gtamp proton --rebuild-prefix` | rebuild a broken prefix from scratch (keeps saves/login) |

The mod ships with remote peds, remote vehicles and real character models:
other players appear as the protagonist they are playing, and switch with them.
`RemoteVehicles=false` in the client INI turns vehicle proxies off.
| `./gtamp remove-shv` | remove ScriptHookV/SHVDN (backup first) |
| `./gtamp steam` | rewrite Steam launch options (Steam must be closed) |
| `./gtamp stop` | stop the local server |

Useful options: `--name NAME`, `--game enhanced|legacy`, `--game-dir DIR`,
`--no-tailscale`, `--no-firewall`, `--no-steam`, `--no-proton`, `--force`,
`--rebuild-prefix`, `--i-know-what-im-doing`, `--yes`.

## What goes where

| Item | Location |
| --- | --- |
| ScriptHookV / SHVDN | GTA V game root (`GTA5_Enhanced.exe` or `GTA5.exe`) |
| This mod | `<game>/scripts/GtaMp.Client.dll` + `GtaMpClient.ini` |
| Server | `server-linux-x64/` or `server-linux-arm64/` |
| Server log/PID | `server-linux-*/server.log`, `server.pid` |
| Downloads | `~/.local/share/gtamp/cache/` |
| Backups | `~/.local/share/gtamp/backups/` |
| Install marker | `<game>/.gtamp-installed` |

## Steam launch options

`gtamp steam` sets:

```text
WINEDLLOVERRIDES=dinput8,xinput1_4=n,b <your existing options> %command%
```

`dinput8` is the Legacy ASI loader, `xinput1_4` is the Enhanced one. The
`n,b` order means "prefer the native loader, fall back to Wine's built-in".

## Troubleshooting

- **Steam was open** → close it and run `./gtamp steam`.
- **Tailscale not connecting** → `sudo tailscale up`, then `./gtamp host`.
- **Game closes when story mode loads / `ObjectDisposedException`** → the
  prefix has Wine Mono. Run `./gtamp proton`, then launch again.
- **No remote peds** → check `<game>/scripts/GtaMpClient.log`; make sure both
  players use the same `gtamp`/package version.
- **Server not reachable** → `./gtamp status`; make sure UDP 27015 is allowed
  and both machines are on the same tailnet.
- **Game no longer launches after a GTA update** → run `./gtamp update`; it
  moves incompatible ScriptHookV files out of the game folder.
