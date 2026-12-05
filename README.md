# GTA V Story Mode Multiplayer — Milestone 6

A small, from-scratch multiplayer mod for **GTA V story mode** with a shared
protocol that works on both **Legacy** (`GTA5.exe`) and **Enhanced**
(`GTA5_Enhanced.exe`) from a single client DLL.

> **Story mode only.** This project does not touch GTA Online, Rockstar
> services, or `NETWORK_*` natives. Do not load it in GTA Online.

Milestone 1 was intentionally small: players saw each other as remote peds.
Milestone 2 added **remote vehicles**, Milestone 3 **real character models**,
Milestone 4 **damage**, Milestone 5 **guns** - the weapon a player is holding
appears in their hands and you hear them shoot - and Milestone 6 **walking
animations** plus a **shared clock and weather**.

## What works

- One UDP server, up to 32 players (configurable), no GTA install required.
- Handshake with protocol version, game version (Legacy/Enhanced) and display
  name. Protocol mismatches and empty names are rejected; the server logs the
  game version of every player.
- Unreliable-sequenced state at ~25 Hz, quantized to `short`/`byte`/24-bit
  values. Entity handles are never sent.
- Remote ped per player, spawned only after `Model.IsInCdImage` succeeds, with
  a fallback model list. Every spawn and risky native is guarded.
- **Remote vehicle per player (Milestone 2).** The state packet has carried
  vehicle model/seat/position/rotation/speed since Milestone 1, so no wire
  change was needed. The proxy car is spawned from the sender's model hash,
  seated in the right seat, and driven onto the interpolated snapshot every
  frame. No collision, locked doors and full proofs keep the proxy from being
  stolen or pushing local physics around. If the sender's model is not in the
  receiver's CD image a base-game car is substituted and logged once.
  `RemoteVehicles=false` in `GtaMpClient.ini` turns it off.
- **Real character models (Milestone 3).** Every state packet now carries the
  sender's own ped model hash, so a remote player looks like Franklin, Michael
  or Trevor instead of a stand-in NPC. Because story mode lets a player switch
  character at will, the receiver rebuilds its proxy whenever the hash changes -
  the swap shows up within one state update, and the remote ped is re-seated in
  its car automatically. `RemotePedModel` in `GtaMpClient.ini` is now only a
  fallback for a sender whose model cannot be streamed.
- **Damage (Milestone 4).** Shooting a remote player's proxy reports a hit to
  that player, who applies it to their own health. Damage flows
  shooter-to-victim over a reliable channel, and the victim's own state packet
  broadcasts the result, so health bars, death and respawn all follow from the
  victim's client. A hit is measured on a fixed health reservoir inside the
  proxy and clamped to `Protocol.MaxDamagePerHit`, so a hostile peer cannot
  one-shot anybody. Death needs no message of its own: the sender's health byte
  reaching zero makes every other client kill the proxy, and coming back
  resurrects it.
- **Weapons and gunfire (Milestone 5).** The weapon hash has ridden in the
  state packet since Milestone 1, so no wire change was needed: the proxy is
  given the sender's weapon and it appears in their hands, swapping when they
  swap. While the sender is firing, the proxy plays shots along the direction
  it is facing using `SHOOT_SINGLE_BULLET_BETWEEN_COORDS` with **zero damage** -
  which gives the weapon's real gunshot sound, muzzle flash and tracer without
  doubling up on the damage the shooter already reported. Shot cadence follows
  the weapon's group, so a pistol is not a machine gun. `RemoteGunfire=false`
  in `GtaMpClient.ini` silences it.
- **Walking animations (Milestone 6).** Movement state was in the packet since
  Milestone 1 but never used, which is why remote players used to glide around
  like they were on ice. A moving proxy is now given a real go-straight task
  toward where the sender is heading, so walk, run and sprint animate on their
  own; standing still, aiming and shooting take the position write back. The
  task is re-pointed every 250 ms and hard-snaps past 5 m of divergence, so lag
  spikes and teleports correct instead of walking across the map.
- **Shared clock and weather (Milestone 6).** Whoever joined first owns them
  and broadcasts every 5 seconds, so a session cannot end up with two clients
  arguing about whether it is raining. `RemoteWorld=false` in
  `GtaMpClient.ini` opts out.
- **Police response (Milestone 7).** A player's wanted level now rides in the
  state packet, and every other machine spawns its own officers and cruisers to
  chase that player's proxy with sirens on. They retarget every couple of
  seconds and reinforce from off-screen when the fight leaves them behind, and
  they stand down when the stars clear. `RemotePolice=false` in
  `GtaMpClient.ini` turns it off.
- Time-based interpolation ~100 ms behind real time, with bounded velocity
  extrapolation when packets are late.
- Debug overlay with ping, packet loss, connected player count and player list.
- Client config for server address, player name, game version, ped model,
  interpolation delay, send rate and reconnect behavior.
- Automatic reconnect after a disconnect.
- Server relay, timeouts, duplicate-handshake handling and clean disconnects.

## Repository layout

| Path | Purpose |
| --- | --- |
| `src/GtaMp.Shared` | Protocol, packet codec, quantization, interpolation, `ClientSession`, `ServerCore`, config parsing. Targets `netstandard2.0`. |
| `src/GtaMp.Server` | Standalone .NET 8 UDP server using LiteNetLib. |
| `src/GtaMp.Client` | ScriptHookVDotNet 3 script. Targets .NET Framework 4.8 and outputs one DLL. |
| `src/GtaMp.HeadlessClient` | Console client that speaks the real protocol for server/sync testing without GTA. |
| `tests/GtaMp.Tests` | 83 xUnit tests for the shared library. |
| `tools/GtaMp.TestRunner` | Reflection-based test runner for hosts where VSTest cannot start. |
| `refs/` | Vendored `ScriptHookVDotNet3.dll` used as a compile-time reference only. |
| `.github/workflows/build.yml` | CI: build, test, build client, publish server for three RIDs. |

The client embeds `GtaMp.Shared.dll` and `LiteNetLib.dll` with Costura.Fody, so
only `GtaMp.Client.dll` and `GtaMpClient.ini` need to be copied into `scripts/`.

## Requirements

### To play

- A legitimate GTA V **story mode** install (Legacy or Enhanced).
- [ScriptHookV](https://www.dev-c.com/gtav/scripthookv/) matching your game
  version.
- [ScriptHookVDotNet Enhanced](https://github.com/Chiheb-Bacha/ScriptHookVDotNetEnhanced)
  **1.1.0.6 or newer** (`ScriptHookVDotNet3.dll`). It supports both Legacy and
  Enhanced; the client is compiled against its API.
- The built `GtaMp.Client.dll` and `GtaMpClient.ini`.
- A reachable UDP server (see below).

### To build

- .NET 8 SDK.
- Windows, Linux or an Android/Termux-like environment. The client targets
  .NET Framework 4.8 but builds on Linux using
  `Microsoft.NETFramework.ReferenceAssemblies`; it is only *run* by GTA V.

## Quick start

### 1. Start a server

Download the matching server archive from the CI artifacts, or build it
yourself:

```bash
dotnet publish src/GtaMp.Server/GtaMp.Server.csproj -c Release \
  -r linux-x64 --self-contained true -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true -o dist/server-linux-x64

./dist/server-linux-x64/GtaMp.Server
```

On first run the server writes `server.ini` next to the executable (or uses the
path passed as the first argument) and listens on UDP **27015**:

```ini
Port=27015
MaxPlayers=32
StateTimeoutSeconds=10
HandshakeTimeoutSeconds=5
```

Forward/open UDP 27015 if players are not on the same LAN. The server prints
the detected game version for each connection, for example:

```text
Player 2 'Alpha' connected (Enhanced, protocol 1)
Player 3 'Beta' connected (Legacy, protocol 1)
```

### 2. Install the client

1. Install ScriptHookV and ScriptHookVDotNet Enhanced into the game root
   (where `GTA5.exe` / `GTA5_Enhanced.exe` lives), following their
   instructions.
2. Create a `scripts` folder in the game root if it does not exist.
3. Copy `GtaMp.Client.dll` and `GtaMpClient.ini` into `scripts/`.
4. Edit `scripts/GtaMpClient.ini` and set `ServerHost` (and `PlayerName`).
5. Launch **story mode** and load a save. A notification and the debug overlay
   should report the connection.

`GtaMp.Client.dll` is the only mod DLL required. Do **not** copy
`GtaMp.Shared.dll` or `LiteNetLib.dll`; they are embedded.

### Client configuration

`GtaMpClient.ini` (created automatically with defaults if missing):

```ini
ServerHost=127.0.0.1
ServerPort=27015
PlayerName=Player
; Auto, Legacy or Enhanced
GameVersion=Auto
RemotePedModel=a_m_y_skater_01
InterpolationDelayMs=100
MaxExtrapolationMs=500
StateSendHz=25
ShowDebugOverlay=true
AutoReconnect=true
ReconnectDelaySeconds=5
```

- `GameVersion=Auto` asks ScriptHookVDotNet whether the process is Enhanced and
  falls back to Legacy if detection fails. Force it if detection is ever wrong.
- `RemotePedModel` is checked with `Model.IsInCdImage`. If it is missing, the
  client logs it once and tries base-game fallbacks
  (`a_m_y_skater_01`, `a_m_y_business_01`, `a_m_y_hipster_01`,
  `mp_m_freemode_01`, `mp_f_freemode_01`).
- Logs are written to `scripts/GtaMpClient.log`; the file is recreated when it
  exceeds 1 MB.

## Building

### Windows

```powershell
dotnet build GtaVMultiplayer.sln -c Release
dotnet test tests/GtaMp.Tests/GtaMp.Tests.csproj -c Release
```

Client output:

```text
src/GtaMp.Client/bin/Release/net48/GtaMp.Client.dll
src/GtaMp.Client/bin/Release/net48/GtaMpClient.ini
```

Publish the server for Windows:

```powershell
dotnet publish src/GtaMp.Server/GtaMp.Server.csproj -c Release `
  -r win-x64 --self-contained true -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true -o dist/server-win-x64
```

### Linux / Android / Termux

Install the .NET 8 SDK, for example with the official script:

```bash
curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 8.0
export PATH="$HOME/.dotnet:$PATH"
export DOTNET_ROOT="$HOME/.dotnet"
```

Then:

```bash
dotnet build GtaVMultiplayer.sln -c Release
./tools/run-tests.sh
```

Some Android/proot environments need extra environment variables before the
SDK will start or before the server can run:

```bash
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
# Only if dotnet aborts with "GC heap initialization failed":
export DOTNET_GCHeapHardLimit=0x10000000
# Only if the host's OpenSSL 3 libraries are in a non-standard location:
export LD_LIBRARY_PATH="$HOME/.local/lib/ssl3:$LD_LIBRARY_PATH"
```

On this build host, `dotnet test` aborts because VSTest cannot locate the .NET
muxer under proot. Use the reflection runner instead; it runs the same xUnit
facts:

```bash
dotnet run --project tools/GtaMp.TestRunner/GtaMp.TestRunner.csproj -c Release
# or
./tools/run-tests.sh
```

GitHub Actions uses normal `dotnet test` on x64.

### Publishing all server targets

```bash
for rid in linux-arm64 linux-x64 win-x64; do
  dotnet publish src/GtaMp.Server/GtaMp.Server.csproj -c Release \
    -r "$rid" --self-contained true -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true -o "dist/server-$rid"
done
```

Each output folder contains one self-contained executable plus `server.ini`
(~65–75 MB because the .NET runtime is bundled).

## Running the headless client

The headless client uses the real protocol and is useful for verifying the
server, relay and quantization without GTA:

```bash
dotnet src/GtaMp.HeadlessClient/bin/Release/net8.0/GtaMp.HeadlessClient.dll \
  --host 127.0.0.1 --port 27015 --name Alpha --seconds 8 --expect-remote
```

Options:

```text
--host <address>          default 127.0.0.1
--port <udp-port>         default 27015
--name <display-name>     default Headless
--seconds <seconds>       default 8
--game legacy|enhanced    default enhanced
--protocol <version>      default 1
--expect-remote           fail unless a remote player is observed
--min-remote-states <n>   default 5
```

Run two instances to test relay. `./tools/run-local-smoke-test.sh` starts a
temporary server and two clients automatically (one Legacy, one Enhanced) and
fails if either does not see the other.

## Proton / Linux note

If you run GTA V through Proton, ScriptHookV's `dinput8.dll` must be loaded
natively. Add this to the game's Steam launch options:

```text
WINEDLLOVERRIDES="dinput8=n,b" %command%
```

Install ScriptHookV, ScriptHookVDotNet Enhanced, and the client DLL into the
same prefix/game directory you use for story mode. Do not join GTA Online while
the mod is installed.

## Manual test checklist

These must be performed on a machine with GTA V; they cannot run on the
headless build host.

- [ ] Server starts, prints `Listening on UDP port 27015`, and creates
      `server.ini` if missing.
- [ ] Game launches into **story mode** (never GTA Online) and the client logs
      `Handshake accepted`.
- [ ] Overlay shows `connected`, the correct server, game version and name.
- [ ] A second player connects; both see each other's display name and game
      version, and one remote ped appears per player.
- [ ] Walking, running and sprinting move the remote ped smoothly, about
      100 ms behind, without teleporting or jitter.
- [ ] Entering a vehicle spawns a remote vehicle proxy for the other player,
      with the ped seated in the matching seat, and the car moves smoothly.
- [ ] Leaving the vehicle removes the proxy car and drops the remote ped back
      onto the ground at the sender's position.
- [ ] A sender in a vehicle the receiver's install does not own still shows a
      car (base-game substitute) and logs the substitution once.
- [ ] When one player disconnects, the other player's remote ped is removed.
- [ ] Restarting the server causes clients to reconnect automatically and
      respawn remote peds after reconnecting.
- [ ] A client with `--protocol 99` is rejected with a protocol-mismatch reason.
- [ ] Setting `RemotePedModel=does_not_exist` logs a warning and falls back to
      a base-game ped instead of crashing.
- [ ] The overlay reports plausible ping and packet-loss values while playing.

## Verified in this repository

Verified on the headless build host (no GTA V available):

- All **92** xUnit tests pass.
- `GtaMp.Client.dll` builds for `net48` and contains embedded `GtaMp.Shared`
  and `LiteNetLib` resources (Costura).
- Server and headless client build for `net8.0`.
- End-to-end relay: one Legacy and one Enhanced headless client connected to
  the real server, each received 190 remote state packets in 8 seconds, both
  exited with code 0.
- End-to-end damage (Milestone 4): a Shooter headless client reported hits
  against a Victim on the same server over reliable delivery. The Victim
  received all 44 damage reports with 0% packet loss and the correct victim
  id, weapon hash and amount; a third client received none.
- Published `linux-arm64`, `linux-x64` and `win-x64` server binaries were
  produced; the `linux-arm64` single-file server starts and listens.

**Not verified here:** in-game SHVDN loading, remote ped rendering and
interpolation on screen, Legacy/Enhanced in-game behavior, and Proton. Those
require the manual checklist above.

## Milestone 7 non-goals

- No GTA Online, Rockstar services, or session/peer networking.
- **The world is still per-player, and police are theatre.** Remote officers
  chase the proxy in your world, but they are *your* world's officers: the
  wanted player takes the damage from their own vanilla cops, exactly once.
  Reporting remote officers' hits too would double-count. Cops, NPCs, traffic
  and explosions are streamed entities with ownership - not values to copy -
  so they are recreated per machine rather than synced.
- Locomotion is **task-driven, not mocap-synced**. The proxy plays the right
  walk/run/sprint clip from the movement state, but not the sender's exact
  stride, and there is no jump, fall, swim or climb animation. A remote player
  jumping looks like they are sprinting on the spot.
- Gunfire is **directional but not aimed**. The protocol carries a ped heading
  but no aim pitch, so a remote player's tracer is always level even when they
  are shooting up or down a hill. The sound and flash come from the right
  place; the tracer line is only approximate.
- There is no per-shot accuracy: the played shots are cosmetic, and hits are
  still decided by the shooter's own client reporting damage (Milestone 4).
  A remote tracer that visually passes through you does nothing on its own.
- No reload animations, no ammo tracking, no thrown weapons or explosions from
  remote players, and no drive-by shooting sounds (the sender reports Idle
  movement while in a vehicle).
- Damage is **reported, not simulated**. There is no server-side combat
  validation: a modified client can report bigger hits than it really landed.
  `Protocol.MaxDamagePerHit` caps the worst case, but this mod has no
  anti-cheat.
- Remote vehicles are **proxies only**: their transform is driven by the
  sender's snapshot, they have no physics ownership, and passengers other than
  the driver are not animated. A player standing on a remote car's roof is not
  carried by it.
- Only the sender's ped **model** is sent, not its customization. A story-mode
  protagonist is enough to identify a player; online-style custom freemode
  characters would still arrive as the base freemode model.
- No chat, server browser, accounts, authentication or persistence.
- **Death and respawn are entirely vanilla and per-player.** The mod never
  touches respawn logic: you get the normal WASTED screen, hospital or
  safehouse respawn, money penalty and mission checkpoint restart on your own
  machine. Everybody else simply sees your proxy die and then teleport to
  wherever you came back - there is no shared death cinematic, and a
  mission-checkpoint restart looks like a teleport too.

## Troubleshooting

- **No remote peds:** check `GtaMpClient.log` for
  `Remote ped model ... unavailable`. Set `RemotePedModel` to a base-game ped
  such as `a_m_y_skater_01`.
- **Stuck at `connecting...`:** confirm UDP `ServerPort` is reachable and that
  the server is listening. Check the server log for handshake rejection.
- **Rejected with a protocol reason:** client and server must be built from the
  same `Protocol.Version`.
- **Crash or missing overlay:** the mod guards every spawn/native call, but
  report the last lines of `GtaMpClient.log` if the game still misbehaves.
- **Linux/Proton:** apply the `WINEDLLOVERRIDES` launch option above and make
  sure ScriptHookV is installed in the same prefix.

## Third-party notices

`refs/ScriptHookVDotNet3.dll` is the ScriptHookVDotNet Enhanced build by
Chiheb-Bacha (based on ScriptHookVDotNet by crosire/kagikn), used only as a
compile-time reference. Its license is included in
`refs/ScriptHookVDotNet3.LICENSE.txt`. LiteNetLib is MIT-licensed. GTA V and
ScriptHookV are the property of their respective owners; this project is not
affiliated with Rockstar Games.
