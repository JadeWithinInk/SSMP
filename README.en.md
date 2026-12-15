# Silksong Multiplayer · SSMP <img src="res/round_icon.svg" width="52" align="right" alt="">

[简体中文](README.md) · **English**

Play *Hollow Knight: Silksong* with friends in the host's world. Bosses, mechanisms and quest progress stay in sync. Each player keeps their own rosaries, consumables and loadout. This fork builds on [Extremelyd1's multiplayer mod](https://github.com/Extremelyd1/SSMP) and [Candy-649's shared-save version](https://github.com/Candy-649/SSMP).

[Installer releases](https://github.com/JadeWithinInk/SSMP/releases) · [Changelog in Chinese](CHANGELOG.md) · [Player guide in Chinese](installer/INSTALL.txt) · [Installer source](installer/install.ps1)

## Install on Windows

1. Close the game. Under **Assets** on this fork's Releases page, download `silksong-coop-mod-<version>.zip`. Everyone needs the same package. If no release is listed yet, use a complete offline package supplied by the maintainer. GitHub's **Source code** archives lack the compiled plugin and loader.
2. Extract the entire ZIP to a folder, keeping `SSMP`, `BepInEx_win_x64_*` and `PlayerColor` together. Double-click **`INSTALL.bat`** to install offline. If prompted for the game folder, right-click Silksong in your Steam library, choose **Manage → Browse local files**, and paste the folder path.
3. Once the installer prints **Done**, launch Silksong from Steam and select **Start Multiplayer**. The installed plugin lives at `BepInEx\plugins\SSMP\SSMP.dll` inside the game folder.

To select a particular Steam library, open PowerShell in the **extracted package folder** and run:

```powershell
.\INSTALL.bat -GameDir "D:\SteamLibrary\steamapps\common\Hollow Knight Silksong"
```

## Play together

1. The host selects **Start Multiplayer → Steam → Create Lobby**, then **Invite Friend** in the waiting room. Accept the Steam invitation and have everyone select **I'm Ready**.
2. The host chooses the save that the group will play. If you're joining for the first time, choose an **empty slot**. If you pick an existing save, the mod backs it up and aligns its bosses, quests and world mechanisms with the host. Use another slot to keep a separate solo run.
3. To continue later, have the host and guests select their original co-op slots. In chat (`Y` by default), `/coopsave` shows the current save and party. Use `/help` for available commands.

You can also join via a matchmaking room ID or connect directly to the host's IP and port on a LAN. For an internet game over direct IP, the host may need to forward the selected UDP port (default `26960`).

When a player picks up the Horn Fragment, Broodmother’s Eye, Groll Plume, Pickled Muckmaggot or Crown Fragment, teammates who still need it get a copy. When the party rejoins, missing copies are restored automatically if anyone still has the item.

During co-op, the host and any guest can press `F8` to pause or resume the room. The pause stops each player's save clock and speedrun timer. Opening menus or the backpack and resting at a bench leave the room's pause state as it is.

Everyone shares their location by default, even without a compass equipped. Existing hosts automatically start with location sharing enabled after upgrading. Any sharing preference the host chooses afterward carries over to future sessions.

Hosts can open **Pause → Options → Room settings** during a game or **Settings → Room (Host)** in the multiplayer lobby. The menu covers enemy health scaling, location sharing, overhead names, teammate skins, teams, player-versus-player combat (PvP) and damage per PvP attack. Changes are saved on the host's machine and sent to the players in the room. Guests can view the room rules.

While waiting in a rescue cocoon, press Jump to watch a surviving teammate in the same room. Use Left or Right to switch, then Jump to return. Only the camera moves. Rescuers see off-screen directions and the team's hit count above each cocoon.

In **Pause → Options → Personal settings**, choose when to see teammate health and silk. The default is in combat. You can also choose always, low health only, or off. Distant teammates are dimmed, stale readings are marked unknown and rescue progress replaces vitals while a teammate is in a cocoon. PvP shares vitals only within a team.

During a boss fight or arena, the top-right HUD shows each participant’s average damage per second. The filled diamond marks your row. Phases and waves share one clock, excluding room pauses and cinematics. A retry starts a fresh count. Exploration is never counted.

After victory or a wipe, the summary appears for eight seconds once you regain control. Tap your map button during the prompt to open the report once. Closing it returns you to play. Holds and double taps keep their normal map behavior. The shortcut expires when used, when time runs out or when another fight starts. Turning off **Boss & arena DPS** disables the summary and shortcut too.

**Pause → Last battle** still shows duration, damage, share, DPS, hits taken, downs, rescues, parries and the wave reached in an arena. Each contributor to a successful rescue gets one assist. A duo can see how often they helped each other. Incomplete results hide honours, team totals and shares. Select a teammate and choose **Cheer in chat** to thank them in room chat once per encounter.

Hosts and guests can open **Pause → Options → Personal settings** and choose **Mine only** to adjust their own name's weight and colour, their map icon and combat outlines, enemy health bars, the opacity of teammates' tool and Silk Skill effects, and whether to display ping and packet loss. These choices affect only their own screen.

Under **Skin**, players can change their character and slash appearance. When the room allows teammate skins, other players with the same skin assets can see the chosen look. Players using the game's original appearance can also recolour their cloak with Player Color. Teammates need Player Color to see the cloak colour.

Co-op actions are on by default. The host can disable all or individual actions in **Pause → Options → Room settings → Co-op actions**. Rebind the co-op key (default `G` or click the left stick) in **Pause → Co-op save → Co-op key**. Only duet effects remain available in PvP.

- On the ground, hold the co-op key and Down to brace. Keep holding as you jump, or hold just the co-op key for 0.14 seconds in midair. A tap still catches silk. Bracing does not suspend gravity. A teammate above you can downstrike to bounce, then downstrike again after 0.3 seconds without landing. Each strike gives at most one bounce, with no silk gain or teammate damage.
- After bouncing up, stand still near the ledge and hold the co-op key and Up to offer silk. The teammate below can tap and release the co-op key to cast a second thread. The strands meet and tighten before the upward dash. The landing leaves space beside the teammate when the ledge allows it. Release the offer or tap the key again as the receiver to cancel. Walls, closed gates and room exits block the pull. Damage, cutscenes and disconnects interrupt it. Tethers are unavailable during boss fights and locked encounters.
- Hold the co-op key and face an injured teammate nearby. Press Bind when the prompt appears over them to spend one bind and restore up to two masks, even at full health yourself. Getting hit interrupts the bind as usual. If the teammate moves out of range, goes down or reaches full health, the silk is refunded.
- **Grab and throw**. Tap the co-op key near a teammate in a safe area to pick them up without confirmation. They shrink into a short-horned child held at your side by silk while you run, jump or dash. Tap again to throw them in the direction you face. The rider can press Jump or the co-op key to break free and can steer immediately after a throw. Damage, room changes and disconnects release the rider without throwing. An offered tether takes priority.
- **Cocoon crawl**. Outside spectator view, move left or right up to five units along safe level ground. Tap Up to hop or Attack to wiggle. Jump still toggles spectating. Breaking progress is preserved. Unsafe revival locations fall back to normal rescue placement.
- **Crossed silk**. Face a teammate, hold the co-op key and tap Attack. Have them repeat within two seconds. Each player spends one silk up front and one per second. A golden knot flashes at the centre. Light travels back to both players as the thread turns silver. The link reaches 19.2 units in a straight line, about two thirds of a standard 16:9 screen width. Damage starts at one unit of separation. Crossing the thread deals 5 base damage once per contact. Tap co-op again to cut the thread. Damage, walls, excess distance or insufficient silk also break it.
- **Snare flying enemies**. Jump to sweep the thread through an ordinary flyer. If the target takes damage, survives and has safe ground below, the link wraps around it and pulls it down. You can attack it during the 1.2-second hold. It resists another snare for three seconds after escaping. Bosses, grounded enemies and targets without a safe landing take only the normal hit.
- **Needle clash**. Face one another and swing horizontally. Touching blades spark and ring, with stronger feedback for precise or repeated clashes. Neither player takes damage, recoils or earns silk.
- A successful parry can protect a teammate standing very close against the same confirmed hit. Only matching projectiles or synchronized melee strikes qualify. Other hits still land, and a late parry cannot undo damage.
- Play the needolin together nearby for a thread of silk and a short harmony. This adds no gameplay bonuses.

To borrow rosaries, open **Pause → Options → Rosary loans**, choose a teammate and an amount, and send the request. Your teammate sees your name and the amount while playing and can keep fighting. Opening the pause menu brings up the choice to lend or decline. If the pause menu is already open, the choice appears immediately. To repay some or all of a loan, choose the same teammate in **Rosary loans** and select **Repay**.

A red-threaded needle at the screen edge helps you regroup. A solid needle points to an off-screen teammate in your room or to a local exit leading directly to their room. A hollow needle shows their approximate map direction. With one teammate sharing their location, tracking starts automatically. To choose among several, select **Choose needle target** in **Rosary loans**.

When everyone is on the ground in the same room, the host can press `F5` to save the current co-op slot, including each player's position. For example, save outside a boss room and quit. The next time everyone selects their original slots, the team resumes outside that room. Saving at a bench or another checkpoint sets a new starting location. Background and quit saves update progress while keeping that location.

In supported boss rooms and boss arenas, the host automatically quick-saves once before the fight when the full team is together, synchronized and ready to save. When there is no safe time to quick-save, the fight uses its usual entrance checkpoint.

During play, the host can hold `F9` for 0.8 seconds to load the current co-op save for everyone, including during combat or while downed. Release early to cancel. **Pause → Co-op save** shows the save's location and time and lets you change keyboard and controller bindings. Guests can request a load for the host to confirm.

**Ask before permanent Steel Soul death** is on by default. The host can turn it off in **Pause → Options → Room settings**. The prompt shows the affected players and the location and time of the co-op save. The host can choose **Load co-op save**, retry a failed load, or confirm twice to allow permanent death.

A clash or a parry gives the striker half-length hitstop. The striker resumes control at normal speed, and teammates keep playing. The host can turn off **Clash hitstop only for the striker** in **Pause → Options → Room settings** to have the whole team pause together for the full length again.

## Updates and troubleshooting

Select the version in the multiplayer menu to read the five most recent releases. Notes are bundled in Chinese and work offline. Scroll with the mouse wheel, Page Up/Down or the on-screen arrows.

By default SSMP checks this fork’s GitHub Releases once at the title screen. Prompts appear on the idle multiplayer home screen. **Later** leaves the update indicator visible. **Skip this release** hides it too. Personal settings include **Check now** and separate switches for automatic checks, prompts and notes after an upgrade.

GitHub offers the full package. Nexus and Heybox require BepInEx 5 and may lag behind. Heybox copies the mod name for you to search. Check the version before downloading and exit the game before installing.

| Situation | What to do |
| --- | --- |
| Update to this fork's latest stable release | Close the game and run the fork package's `UPDATE.bat`. It checks GitHub Releases online. If your old package lacks this updater or you're adding Player Color for the first time, extract the new full ZIP and run its `INSTALL.bat`. |
| Version mismatch | Reinstall the same fork package on every player's machine, then host again. |
| Missing multiplayer menu | Look for `winhttp.dll` beside the game executable, then check `BepInEx\plugins\SSMP\SSMP.dll` and `BepInEx\LogOutput.log`. Logs of earlier game starts are kept for 10 days in `BepInEx\SSMP-logs\`. |
| Find a save backup | The installer attempts to back up existing saves to `save-backups\` beside the script and keeps the latest three archives. Copy any backups you need before deleting the extracted package. In-game backups made before joining are under `ssmp\coop-backups\` in the save profile. |

Send problems with this fork to its maintainer with steps to reproduce and the affected players' logs. The installer includes PDE26jjk's Player Color plugin and masks. See the [Player Color credits](installer/vendor/player-color/CREDITS.txt) and [build and packaging guide](installer/README.md).

For the original mod's Thunderstore setup, Discord and contribution process, see the [upstream README](https://github.com/Extremelyd1/SSMP#readme). The [local contributing guide](CONTRIBUTING.md) documents the inherited code style.

## Command and settings reference

### Commands
The mod features a chat window that allows users to enter commands.
The chat input can be opened with a key-bind (`Y` by default), which features the following commands:
- `/help`: Show the list of available commands.
- `/list`: List the names of the currently connected players.
- `/invite` or `/inv`: Open Steam's invite dialog to invite friends to your lobby.
- `/addon <enable|disable|list> [addon(s)]`: Enable, disable, or list client addons.
- `/set <setting name> [value]`: Read or change a room setting (authorized players only).
- `/team <None|Moss|Hive|Grimm|Lifeblood>`: Change the team that the player is on.
- `/announce <message>`: Broadcast a chat message to all connected players (Admin only).
- `/kick <auth key|username|ip address>`: Kick a player (Admin only).
- `/ban <auth key|username>`: Ban a player (Admin only).
- `/unban <auth key>`: Unban a player (Admin only).
- `/banip <auth key|username|ip address>`: Ban an IP address (Admin only).
- `/unbanip <ip address>`: Unban an IP address (Admin only).
- `/copysave <from> <to>`: Copy save data from one player to another (Currently disabled).
- `/debug`: Output various debug information to the log.

### Authentication/authorization
Each user will locally generate an auth key for authentication and authorization.
This key can be used to whitelist and authorize specific users to allow them to join
the server or execute commands that require higher permission.

- `/whitelist [args]`: Manage the whitelist with following options:
    - `on|off`: Enable/disable the whitelist.
    - `add|remove [name|auth key]`: Add/remove a user.
    - `clear [prelist]`: Clear the whitelist.
- `/auth <name|auth key>`: Authorize a player.
- `/deauth <name|auth key>`: De-authorize a player.

### Settings
There are a lot of configurable settings that can change how the mod functions.

Hosts can change these settings in the room menu. Authorized players can also use `/set`.
All names for the settings are case-insensitive, but are written in case for clarity.
- `EnemyHealthMode` (`enemyhp`, `enemyhpmode`): `0` uses the default, adding 50% of solo health per additional connected player. `1` multiplies health per extra player, `2` adds a fraction of solo health per extra player, and `3` applies one fixed multiplier.
- `EnemyHealthExponentialFactor` (`enemyhppower`, `enemyhpexp`), `EnemyHealthLinearFactor` (`enemyhplinear`) and `EnemyHealthFixedFactor` (`enemyhpfixed`) set the factors for modes 1, 2 and 3 respectively. The menu shows multipliers. The command uses tenths, with defaults of `15`, `5` and `15` and effective ranges of `10–30`, `0–30` and `5–50`.
- `IsPvpEnabled` (default `false`): allows players to damage one another. The attack and damage settings below apply to PvP.
    - Aliases: `pvp`
- `LocalClashHitstop` (default `true`): a clash or a parry gives the striker half-length hitstop, followed by normal play speed.
    - Aliases: `localclash`, `clashhitstop`
- `AlwaysShowMapIcons` (default `true`): shares all players' locations regardless of their equipped tools.
    - Aliases: `globalmapicons`
- `OnlyBroadcastMapIconWithCompass` (default `true`): shares a player's location when they have the compass equipped.
  Note that if map locations are always shared, this setting has no effect.
    - Aliases: `compassicon`, `compassicons`
- `DisplayNames` (default `true`): displays overhead player names.
    - Aliases: `names`
- `TeamsEnabled` (default `false`): allows players to join teams with `/team`.
  Players on the same team cannot damage each other.
    - Aliases: `teams`
- `AllowSkins` (default `true`): shows teammates in their chosen skins when the matching assets are installed locally. Turning it off displays teammates in the game's original appearance.
    - Aliases: `skins`
- `NeedleDamage`: The number of masks of damage that a player's needle swing deals.
    - Aliases: `needledmg`
    - Default: 1
- `NeedleStrikeDamage`: The number of masks of damage that Needle Strikes deal.
    - Aliases: `needlestrikedmg`, `strikedmg`, `artdmg`
    - Default: 2
- `VoltFilamentDamage`: The number of extra half-masks of damage that silk skills with volt filament should deal.
  Damage is rounded down after modifiers.
    - Aliases: `voltfilamentdmg`, `voltdmg`, `filamentdmg`, `voltmodifier`, `voltmod`
    - Default: 1
- `ShamanDamage`: The number of extra half-masks of damage that silk skills on shaman crest should deal.
  Damage is rounded down after modifiers.
    - Aliases: `shamandmg`, `shamanmodifier`, `shamanmod`
    - Default: 1
- `CrossStitchDamage`: The number of masks of damage that Cross Stitch deals.
    - Aliases: `crossstitchdmg`, `stitchdmg`, `parrydmg`
    - Default: 1
- `PaleNailsDamage`: The number of masks of damage that Pale Nails deals.
    - Aliases: `palenailsdmg`, `palenaildmg`, `paledmg`
    - Default: 1
- `RuneRageDamage`: The number of masks of damage that Rune Rage deals.
    - Aliases: `runeragedmg`
    - Default: 1
- `SharpDartDamage`: The number of masks of damage that Sharpdart deals.
    - Aliases: `sharpdartdmg`, `dartdmg`
    - Default: 1
- `SilkSpearDamage`: The number of masks of damage that Silk Spear deals.
    - Aliases: `silkspeardmg`, `speardmg`
    - Default: 1
- `ThreadStormDamage`: The number of masks of damage that Thread Storm deals.
    - Aliases: `threadstormdmg`, `stormdmg`
    - Default: 1
- `WardingBellDamage`: The number of masks of damage that the Warding Bell deals.
    - Aliases: `wardingbelldmg`, `bindbelldmg`, `belldmg`
    - Default: 1
- `ClawMirrorDamage`: The number of masks of damage that the base Claw Mirror deals.
    - Aliases: `clawmirrordmg`, `mirrordmg`, `mirror1dmg`
    - Default: 1
- `ClawMirrorUpgradedDamage`: The number of masks of damage that the upgraded Claw Mirrors deal.
    - Aliases: `clawmirrorupgradeddmg`, `mirror2dmg`
    - Default: 1
- `SawtoothCircletDamage`: The number of masks of damage that Sawtooth Circlet deals.
    - Aliases: `sawtoothcircletdmg`, `circletdmg`, `umbrelladmg`
    - Default: 1
- `PoisonBrewDamage`: The number of masks of damage that a cloud from the poisoned Flea Brew deals.
    - Aliases: `poisonbrewdmg`, `brewdmg`, `fleabrewdmg`
    - Default: 1
- `StraightPinDamage`: The number of masks of damage that a Straight Pin deals.
    - Aliases: `straightpindmg`, `pindmg`, `pindamage`
    - Default: 1
- `ThreefoldPinDamage`: The number of masks of damage that a Threefold Pin deals.
    - Aliases: `threefoldpindmg`, `threepindmg`, `threepindamage`
    - Default: 1
- `LongpinDamage`: The number of masks of damage that a Longpin deals.
    - Aliases: `longpindmg`
    - Default: 1
- `TacksDamage`: The number of masks of damage that Tacks deal.
    - Aliases: `tackdmg`, `tacksdmg`, `tackdamage`
    - Default: 1

### Skins
Choose your own appearance under **Settings → Skin** in the multiplayer lobby. Each player needs the matching skin assets to see that appearance on a teammate.

## Copyright and license
HKMP is a game modification for Hollow Knight that adds multiplayer.
Copyright (C) 2026  Extremelyd1

    This library is free software; you can redistribute it and/or
    modify it under the terms of the GNU Lesser General Public
    License as published by the Free Software Foundation; either
    version 2.1 of the License, or (at your option) any later version.

    This library is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the GNU
    Lesser General Public License for more details.

    You should have received a copy of the GNU Lesser General Public
    License along with this library; if not, write to the Free Software
    Foundation, Inc., 51 Franklin Street, Fifth Floor, Boston, MA  02110-1301
    USA
