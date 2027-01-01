<div align="center">
  <img src="https://pan.samyyc.dev/s/VYmMXE" />
  <h2><strong>Fixes</strong></h2>
  <h3>Some game fixes.</h3>
</div>

<p align="center">
  <img src="https://img.shields.io/badge/build-passing-brightgreen" alt="Build Status">
  <img src="https://img.shields.io/github/downloads/SwiftlyS2-Plugins/Fixes/total" alt="Downloads">
  <img src="https://img.shields.io/github/stars/SwiftlyS2-Plugins/Fixes?style=flat&logo=github" alt="Stars">
  <img src="https://img.shields.io/github/license/SwiftlyS2-Plugins/Fixes" alt="License">
</p>

## What this plugin does

CS2 carries a number of long-standing bugs, leftover restrictions and exploits
that mostly hurt community servers. This plugin collects the common workarounds
into one place, each one individually switchable.

## Features

| Fix | Setting | Default |
|---|---|---|
| Game bans spreading to others | `EnableSteamBanFix` | On |
| Accounts allowed in despite a game ban | `SteamBanWhitelist` | Empty |
| Competitive cooldown kicks | `EnableCompetitiveCooldownFix` | Off |
| Map entity crash | `EnableInputActivatorCrashFix` | On |
| Team size limit | `EnableTeamLimitFix` | On |
| Blank map | `EnableBlankMapFix` | On |
| Noclip after cheats are disabled | `EnableSvCheatsFix` | On |
| Voice chat | `EnableVoiceFix` | On |
| Fake player chat spam | `EnableFakeMessagesFix` | On |
| Jump macro abuse | `EnableJumpSpamFix` | On |
| Ramp bug | `EnableRampFix` | Off |
| Ghost players | `EnablePlayerGhostFix` | On |
| CSTV removed by bot quota | `EnableCstvBotQuotaFix` | Off |
| CSTV kicked while recording | `EnableDemoRecordFix` | Off |
| Crash exploits | `EnableCrasherFixes` | On |
| MOTD URL not loaded (`motdfile`) | `EnableLoadMotdFix` | On |
| Abstract entity crash | `EnableAbstractEntityFix` | On |
| Beam crash | `EnableBeamCrashFix` | On |
| Jumping out of water | `EnableWaterJumpFix` | Off |
| Slow animations | `EnableSlowAnimationFix` | Off |
| Lag with many players on moving platforms | `EnablePusherSolidToggleFix` | Off |
| Voice message flooding | `EnableVoiceFloodFix` | Off |

## What each fix does

### Game bans spreading to others

When a banned player connects, CS2 can leak their record onto everybody else —
innocent players then get kicked as they join, for a ban that was never theirs.
This fix clears the leftover record so the ban stops with the account it
belongs to. The banned player is still kicked as normal.

To let specific banned accounts play, add their SteamID64s to
`SteamBanWhitelist`. The list only works while `EnableSteamBanFix` is on.

### Competitive cooldown kicks

Players serving a temporary competitive cooldown get kicked on connect, even
though a community server has no reason to care about a matchmaking timeout.
This fix lets them play. Game bans and untrusted accounts are untouched and
still get kicked.

Off by default — turn it on if you are happy to host someone who picked up a
cooldown in official matchmaking.

### Map entity crash

Some maps contain a broken trigger that can take the whole server down
mid-round. This fix catches it and keeps the server running. Linux only.

### Team size limit

CS2 caps how many players fit on each team based on the spawn points the map
author placed. On a busy server that shows up as players being refused a team
or moved to the side they did not pick. This fix removes the cap, also on maps
that switch spawn points on and off during the round.

Turn it off if your game mode relies on the map's own team sizes.

### Blank map

If a match ends with no next map set, the server can drop into an empty,
unplayable state that needs a manual restart. This fix restarts the current map
instead.

### Noclip after cheats are disabled

Anyone who switched into noclip while cheats were on keeps flying through walls
after cheats are turned back off. This fix puts them back on their feet. Noclip
given by a plugin is left alone.

### Voice chat

Some players cannot be heard at all, usually those with a Steam communication
restriction or anyone the listener once blocked on Steam. The game filters them
out before the server gets a say. This fix makes voice work the same for
everyone connected. In-game mutes still work as normal.

### Fake player chat spam

Advertising bots connect just long enough to post a message, without ever
joining the game or showing on the scoreboard. This fix only lets chat through
from players who actually joined.

### Jump macro abuse

A keybind trick lets some players register several jumps in a single instant,
giving them speed nobody playing normally can match. This fix limits everyone to
one jump at a time.

Turn it off on servers where that movement is the point, such as bhop servers.

### Ramp bug

The classic Source movement bug: running onto or landing on a slope stops you
dead or throws you sideways instead of letting you slide. Most noticeable on
surf, bhop and KZ maps. This fix makes ramps behave predictably.

Off by default because it changes how movement feels for everyone.

### Ghost players

A player can end up listed as a spectator while their body stays alive on the
map, letting them walk around and kill people who have no way to fight back.
This fix clears the leftover body at the start of each round, putting the
player properly into spectate.

### CSTV removed by bot quota

Automatic bot quota management (`bot_quota_mode = fill`) can select the in-game SourceTV client for
removal, interrupting demo recording and preventing later recordings from
starting normally. This fix excludes HLTV controllers only while the engine
selects a bot to remove, allowing it to continue to an ordinary bot.

Bot settings, explicit kicks and normal map/server shutdown remain unchanged.

### CSTV kicked while recording

A match restart can kick the CSTV client, which cuts the demo off in the middle
of the map. With `tv_enable 1`, this fix ignores kicks of that client while at
least one real player is connected. Other disconnects, such as a server shutdown
or `tv_stop`, still go through, and so does the kick the engine uses to free the
slot for another client.

This also covers admins kicking CSTV by hand. If you use bot quota, turn on
`EnableCstvBotQuotaFix` as well, so that the quota removes a bot instead of
trying CSTV again.

### Crash exploits

Blocks the server's outgoing peer list message, which a malicious client can
abuse to crash other players.

### MOTD URL not loaded

Engine doesn't read `motd.txt` file by default. The fix makes the engine read it on map load.

### Abstract entity crash

Some maps, mostly old ports, place entities the game knows by name but cannot
actually create, such as `weapon_cs_base`. The game tries anyway and the server
crashes. This fix skips those entities, the same way the game skips an unknown
one, and logs each skipped name once.

### Beam crash

When a map positions a beam or laser that isn't attached to another entity, the
engine gets stuck in an endless loop and the server freezes or crashes. This fix
positions those beams itself. Attached beams still use the game's own code.

### Jumping out of water

A player whose feet touch the bottom of a pool counts as standing on it, and
jumping out of the water no longer works. This fix keeps them swimming, so the
jump goes through.

Off by default because it changes how movement in water feels for everyone.

### Slow animations

Players' animations can play in slow motion because their time scale or
animation speed was changed and never restored. This fix puts both back to
normal once a second for every living player.

The other cause is a server that cannot keep up with its tick rate, which slows
the whole game down. The fix cannot speed the server up, but it logs a warning,
at most once a minute, when the tick rate falls below
`SlowAnimationMinTickRatio` (0.95 is 95%). Set it to 0 to turn the warning off.

Off by default. Leave it off if your game mode slows players down on purpose.

### Lag with many players on moving platforms

When a door, elevator, train or platform moves, the game turns its collision
off and on again for every player it pushes. With many players on board this
costs a lot of server time. This fix keeps the mover solid and leaves it out of
the push checks instead, which has the same result for much less work.

Off by default, the same as in CS2Fixes.

### Voice message flooding

A modified client can send broken or oversized voice messages, or far more of
them than a microphone ever produces, and the server does the work of handling
every one. This fix drops those messages and limits how much voice each player
can send per second. Nobody gets kicked.

Off by default: Valve has already patched the voice exploit that crashed other
players' games, so this is only an extra limit.

## Configuration

Settings live in the plugin's `config.jsonc`:

```jsonc
{
  "Main": {
    "EnableSteamBanFix": true,
    "SteamBanWhitelist": [],
    "EnableCompetitiveCooldownFix": false,
    "EnableInputActivatorCrashFix": true,
    "EnableTeamLimitFix": true,
    "EnableBlankMapFix": true,
    "EnableSvCheatsFix": true,
    "EnableVoiceFix": true,
    "EnableFakeMessagesFix": true,
    "EnableJumpSpamFix": true,
    "EnableRampFix": false,
    "EnablePlayerGhostFix": true,
    "EnableCstvBotQuotaFix": false,
    "EnableDemoRecordFix": false,
    "EnableCrasherFixes": true,
    "EnableLoadMotdFix": true,
    "EnableAbstractEntityFix": true,
    "EnableBeamCrashFix": true,
    "EnableWaterJumpFix": false,
    "EnableSlowAnimationFix": false,
    "SlowAnimationMinTickRatio": 0.95,
    "EnablePusherSolidToggleFix": false,
    "EnableVoiceFloodFix": false
  }
}
```

Changes apply as soon as you save the file — no map change or restart needed.

## Building

- Open the project in your preferred .NET IDE (e.g., Visual Studio, Rider, VS Code).
- Build the project. The output DLL and resources will be placed in the `build/` directory.
- The publish process will also create a zip file for easy distribution.

## Publishing

- Use the `dotnet publish -c Release` command to build and package your plugin.
- Distribute the generated zip file or the contents of the `build/publish` directory.

## Acknowledgements

Thanks to CS2Fixes for providing the fixes for Game Bans, Competitive Cooldowns,
Input Activator Crash, Beam Crash and the moving platform lag
(`cs2f_fix_pusher_solid_toggle`).

Thanks to Slynx for [GameFixes_s2m](https://github.com/SlynxCZ/GameFixes_s2m), which the
abstract entity, CSTV recording, water jump, slow animation and voice flooding fixes are
based on, along with the game ban whitelist.

Thanks to [CS2VoiceFix](https://github.com/Source2ZE/CS2VoiceFix) for the voice chat fix.

Thanks to zer0.k for the original ramp-bug fix logic, and to Nukoooo for the ModSharp
port it was ported to SwiftlyS2 from ( https://github.com/Nukoooo/RampFix ).

Thanks to Shmitzas for AntiPlayerGhost, which the ghost player fix is based on.
