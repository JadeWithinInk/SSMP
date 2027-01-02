# Silksong Multiplayer · SSMP <img src="res/round_icon.svg" width="52" align="right" alt="">

[简体中文](README.md) · **English**

Play *Hollow Knight: Silksong* with friends in the host's world. Bosses, mechanisms and quest progress stay in sync. Each player keeps their own rosaries, consumables and loadout. This fork builds on [Extremelyd1's multiplayer mod](https://github.com/Extremelyd1/SSMP) and [Candy-649's shared-save version](https://github.com/Candy-649/SSMP).

[Installer releases](https://github.com/JadeWithinInk/Silksong-Multiplayer/releases) · [Changelog in Chinese](CHANGELOG.md) · [Player guide in Chinese](installer/INSTALL.txt) · [Installer source](installer/install.ps1)

**Upgrading from 0.7.15 or earlier**

The old updater still checks the previous repository. Once a newer version is available, close the game, download the new full ZIP from Installer releases above, extract it and run `INSTALL.bat`. Use the new package’s `UPDATE.bat` for future updates.

## Install on Windows

1. Close the game. Under **Assets** on this fork's Releases page, download `silksong-coop-mod-<version>.zip`. Everyone needs the same package. If no release is listed yet, use a complete offline package supplied by the maintainer. GitHub's **Source code** archives lack the compiled plugin and loader.
2. Extract the entire ZIP to a folder, keeping `SSMP` and `BepInEx_win_x64_*` together. Double-click **`INSTALL.bat`** to install offline. If prompted for the game folder, right-click Silksong in your Steam library, choose **Manage → Browse local files**, and paste the folder path.
3. Once the installer prints **Done**, launch Silksong from Steam and select **Start Multiplayer**. The installed plugin lives at `BepInEx\plugins\SSMP\SSMP.dll` inside the game folder.

To select a particular Steam library, open PowerShell in the **extracted package folder** and run:

```powershell
.\INSTALL.bat -GameDir "D:\SteamLibrary\steamapps\common\Hollow Knight Silksong"
```

## Play together

1. The host selects **Start Multiplayer → Steam → Create Lobby**, then **Invite Friend** in the waiting room. Accept the Steam invitation and have everyone select **I'm Ready**.
2. The host chooses the save that the group will play. If you're joining for the first time, choose an **empty slot**. If you pick an existing save, the mod backs it up and aligns its bosses, quests and world mechanisms with the host. Use another slot to keep a separate solo run.
3. To continue later, have the host and guests select their original co-op slots. Press `/`, type `coopsave` and press Enter to check the current save and party.

If the team is loading a save or fighting a boss that requires the whole party to start, you'll see a waiting message. You can wait in the lobby or select **Leave room**. Players waiting in the lobby don't take part in the fight or receive its rewards.

You can also join via a matchmaking room ID or connect directly to the host's IP and port on a LAN. For an internet game over direct IP, the host may need to forward the selected UDP port (default `26960`).

When a player picks up the Horn Fragment, Broodmother’s Eye, Groll Plume, Pickled Muckmaggot or Crown Fragment, teammates who still need it get a copy. When the party rejoins, missing copies are restored automatically if anyone still has the item.

During co-op, the host and any guest can press `F8` to pause or resume the room. The pause stops each player's save clock. Opening menus or the backpack and resting at a bench leave the room's pause state as it is.

Everyone shares their location by default, even without a compass equipped. Existing hosts automatically start with location sharing enabled after upgrading. Any sharing preference the host chooses afterward carries over to future sessions.

Hosts can open **Pause → Options → Room settings** during a game or **Settings → Room rules** in the multiplayer lobby. The menu covers enemy health scaling, location sharing, overhead names, teammates' cloaks and hats, and co-op actions. Changes are saved on the host's machine and sent to the players in the room. Guests can view the room rules.

**Room rules → Increase hits after each rescue** is on by default. Your teammates need 5 hits in total to break you out of your first rescue cocoon. Each successful rescue adds 2 hits to your next cocoon, up to 13. Extra hits grant silk as usual. Each player’s count carries over between rooms and resets to 5 when they rest at a bench or the whole party wipes.

If the host turns the rule off, every new cocoon takes 5 hits. Turning it back on restarts the count at 5. Changing the rule leaves existing cocoons unchanged. During sparring, stand beside a downed teammate and press Up to help them up as usual.

While waiting in a rescue cocoon, press Jump to watch a surviving teammate in the same room. Use Left or Right to switch, then Jump to return. Only the camera moves. Teammates can track rescue progress in the teammate HUD.

In **Pause → Options → Personal settings**, choose when to see teammate health and silk. The default is in combat. You can also choose always, low health only, or off. Distant teammates are dimmed, stale readings are marked unknown and rescue progress replaces vitals while a teammate is in a cocoon.

During a boss fight or arena, the top-right HUD shows each participant’s average damage per second. The filled diamond marks your row. Phases and waves share one clock, excluding room pauses and cinematics. A retry starts a fresh count. Exploration is never counted.

After victory or a wipe, the summary appears for eight seconds once you regain control. Turning off **Boss & arena DPS** hides the summary too. You can still review the last battle from the pause menu.

For a **Boss rematch**, gather in the same room outside the arenas on a normal co-op save. The host opens **Pause → Boss rematch**, picks a defeated boss, sets enemy health and damage, and invites everyone to confirm. Choose a single fight, a custom series of 2 to 12 fights, or Boss Rush for every unlocked fight. Each fight restores your starting supplies and rosaries. Rematches give no rewards. After a win or a wipe, retry, change the lineup or return to your adventure. Steel Soul saves are excluded.

**Pause → Last battle** shows duration, damage, share, DPS, hits taken, downs, rescues, parries, guards and the wave reached in an arena. Parries count melee clashes with enemies. Guards count attacks you actually blocked for a teammate. Each contributor to a successful rescue gets one assist. A duo can see how often they helped each other. Incomplete results hide team totals and shares.

Hosts and guests can open **Pause → Options → Personal settings** to adjust their map icon outline, enemy health bars, the opacity of teammates' tool and Silk Skill effects, and whether to display ping and packet loss. These choices affect only their own screen.

Open **Settings → Outfit** in the multiplayer lobby or **Pause → Options → Personal settings → Outfit** in a game. Each courier hat (Meituan, Ele.me, JD or SF Express) comes with a matching cloak colour and trim. You can then pick a preset or a custom colour. Taking off the hat keeps your current colour. When the host enables **Cloaks and hats**, teammates can see your outfit without installing another mod.

The menu flags a colour already in use by a teammate. Map icons use each player's cloak colour for the outline. Names automatically follow cloak colours. Dark shades appear lighter for readability.

Open **Start Multiplayer → Co-op guide** or, while connected, **Pause → Co-op guide**. In the chapter list, move up or down to change chapters and left or right to turn pages. Switch between keyboard and gamepad in the top right to see your bindings.

Co-op actions are on by default. The host can disable all or individual actions in **Pause → Options → Room settings → Co-op actions**. Rebind the co-op key (default `G` or click the left stick) in **Pause → Co-op save → Co-op key**.

- On the ground, hold the co-op key and Down to brace. Keep holding as you jump, or hold just the co-op key for 0.14 seconds in midair. Bracing does not suspend gravity. A teammate above you can downstrike for a higher bounce and hold Left or Right to travel farther. They can downstrike again after 0.3 seconds without landing. Each strike gives at most one bounce, with no silk gain or teammate damage.
- **Silk tether**. Stand still and press the co-op key and Up to throw a threaded needle at a teammate anywhere in the same room, even through platforms. The needle favors the nearest teammate in front of you. Release the keys and stay in place. The thread pulls your teammate straight toward you automatically, with no time limit on the pull. Spikes still hurt, and the thread releases if a solid wall stops them. With Grab and throw enabled, you catch them on arrival if it is safe to do so. Tap the co-op key again to throw them. Either player can press Jump or the co-op key to cancel. Damage, cutscenes, room changes and disconnects interrupt the pull. Tethers are unavailable during boss fights and locked encounters.
- Face an injured teammate nearby, hold the co-op key and press Bind. This costs one bind and restores up to two masks, even at full health yourself. Getting hit interrupts the bind as usual. If the teammate moves out of range, goes down or reaches full health, the silk is refunded.
- **Grab and throw**. Tap the co-op key near a teammate in a safe area to pick them up without confirmation. They shrink into a short-horned child held at your side by silk while you run, jump or dash. Tap again to throw them in the direction you face. If you have enough silk, your teammate casts Sharpdart in that direction at your usual Silk Skill cost. They need no silk and can keep their own skill equipped. If you lack silk or they cannot cast, you throw them normally. The rider can press Jump or the co-op key to break free. Damage, room changes and disconnects release the rider without throwing.
- **Cocoon crawl**. Outside spectator view, move left or right up to five units along safe level ground. Tap Up to hop or Attack to wiggle. Jump still toggles spectating. Breaking progress is preserved. Unsafe revival locations fall back to normal rescue placement.
- **Crossed silk**. Hold the co-op key and tap Attack to link to the nearest free teammate in the same room. Your teammate joins automatically. The thread costs no silk, works in any direction and passes through walls. It has no range or time limit. Taking damage or snaring a flyer keeps the link intact. Crossing the thread deals 5 base damage once per contact. Either player can tap the co-op key to cut it. The link ends if either player changes rooms, goes down or disconnects, or if the host disables the action.
- **Snare flying enemies**. Jump to sweep the thread through up to three ordinary flyers. You have 0.2 seconds after the first catch to snag the others. You can sweep again with the same thread. Each flyer must survive the hit and have safe ground below. After each sweep, the flyers hang for 0.4 seconds, then drop automatically. They take an extra 5, 10 or 20 base damage on landing and stay bound for 1.2 seconds. Drops of at least 3 or 6 units send a shockwave 2 or 3 units to each side, respectively. Nearby ordinary enemies take half the impact damage.
- **Downstrike follow-up**. While the silk knot glows gold, any player can strike down on a snared flyer to bounce high and slam it into the ground. This doubles its impact damage, sends a shockwave 4 units to either side and extends the hold to 2 seconds. The other flyers still drop on their own. After escaping, each flyer resists snares for 3 seconds. Bosses are immune to snares and shockwaves.
- **Needle clash**. Face one another and swing horizontally. Touching blades spark and ring, with stronger feedback for precise or repeated clashes. Neither player takes damage, recoils or earns silk.
- **Shared parry**. Clashing blades with an enemy in melee shields the nearest ally within 6 units for 0.8 seconds. Basic shields have no cooldown and end if you move out of range or a wall separates you. With crossed silk, the shield lasts 1 second and goes to whichever of you has less health, including blue masks. Ties favor your partner. Linked shields have a 2-second cooldown per recipient and end if you cut the thread. A linked block takes 1 silk from each player who has any. The thread stays intact even when you run out. Each shield blocks one clashable melee hit and shields cannot stack. Projectiles, body contact, hazards and unblockable attacks still hurt. A late shield cannot undo damage.
- **Perfect parry**. With Shared parry enabled, two players in the same room with a clear line between them can clash blades with the same enemy within 0.3 seconds of each other. A golden silk knot flashes with a double chime. Both players gain 1 silk and the second player lands one extra needle strike, subject to normal defenses and stagger rules. No silk link is required. The linked shield cooldown has no effect. Projectile deflections, skill parries, automatic blocks and friendly needle clashes do not count. Each parry can form only one pair.
- **Silk combos**. Stay in the same room with a clear line between you. Twin Storm, Stormpiercer, Spiral Lance, Storm Guard, Rune Vortex and Double Stitch can join an active Thread Storm. For Twin Cocoon, bind while your partner is binding or within 1.5 seconds after they heal. While linked, either player can trigger Golden Web alone. Other combos require both players to act within 0.5 seconds of each other. Linked partners take priority. Among equally eligible partners, a dedicated combo takes precedence over Golden Web, then the closest pair wins. No extra input or silk is required. The host can turn off **Room settings → Co-op actions → Silk combos**.
  - **Twin Storm**. Cast Thread Storm while your teammate’s storm is still active for an immediate strike. Within 6 units, three blades circle both players. Farther apart, two strands weave back and forth between you. Extend within 0.5 seconds of each other to widen the attack. At close range, three such extensions increase the damage radius from 6 to 8.25 units. Both casts keep their original timing. When one player stops, the other can keep casting. If both storms end naturally within 0.3 seconds of each other, the final wave reaches up to 9.4 units at close range.
  - **Lingering silk**. If Thread Storm ends naturally without a combo, the silk lingers for 0.8 seconds. You can still trigger Twin Storm, Stormpiercer or Spiral Lance. A late Twin Storm lasts only briefly, with no expansion or final wave.
  - **Stormpiercer**. Use Sharpdart to enter a teammate’s Thread Storm or its lingering silk. Grazing the rim does not count. You gain speed if the path ahead is clear. Silk sweeps the dash path three times at 0.1-second intervals, dealing 8, 3 and 3 base damage. A silver strand circles you twice over 0.54 seconds, dealing 2, 2 and 3 damage on successive contacts. Together they deal up to 21 combo damage per enemy. Enemies that move away avoid the remaining hits.
  - **Spiral Lance**. Throw Silkspear into a teammate’s Thread Storm or its lingering silk from outside the ring. The lance aims up to 25° above or below horizontal, then flies straight. It drills into a boss or, if none is in its path, the farthest enemy. That target takes up to four hits over 0.15 seconds. Other enemies along the way take one hit each. If the target dies or moves clear of the tip, the lance continues immediately.
  - **Storm Guard**. Use Cross Stitch within 6 units of a teammate casting Thread Storm. Crossed silk lets you stand farther apart, but you still need a clear line between you. You counter the first parryable melee hit aimed at either of you within 0.8 seconds. Two storm afterimages converge on the attacker. You dash behind them if there’s a safe landing. About 0.15 seconds after you catch your needle, three extra cuts land 0.05 seconds apart for 4, 4 and 10 base damage. If no attack comes, you still spend the usual silk. Body contact, hazards and projectiles cannot trigger the shared counter. Cross Stitch keeps its normal parry.
  - **Rune Vortex**. Cast Rune Rage within 6 units of a teammate while their Thread Storm is active. Crossed silk lets you stand farther apart, but you still need a clear line between you. Once you start casting, your teammate can let the storm end naturally. Its eye stays in place and draws in up to 6 marks from Rune Rage blasts within 17 units. Enemies feel no pull. The marks orbit once, then converge to release a shockwave. Walls block the wave. Each enemy can take one extra hit for 12 base damage plus 2 per mark, up to 24. Without marks, there’s no shockwave.
  - **Double Stitch**. When your teammate casts Thread Storm next to an enemy, fire Pale Nails from the other side. You can also summon the nails first and move into position while they hover. Each nail that wounds an enemy inside the storm draws a needle of silk from the opposite side. It strikes the same spot about 0.05 seconds later. The three needles deal 4, 4 and 6 extra base damage respectively. If the enemy moves clear or the storm ends, the follow-up misses.
  - **Crosscut is temporarily disabled.** Crossing or overlapping Sharpdart paths no longer trigger an extra slash. The same casts can still trigger Golden Web if they meet its requirements.
  - **Golden Web**. While linked, either player can cast a Silk Skill to strengthen the thread for 3 seconds. Without a link, cast Silk Skills within 0.5 seconds of each other to weave a web if no dedicated combo triggers. A white slash marks each hit along the dark strand. The web deals 10 base damage to each enemy at most once every 0.4 seconds and can snare up to 5 ordinary flyers per sweep. Your original link returns when the effect ends.
  - **Snap Slash**. Dash away from each other while linked to launch ordinary ground enemies and snare flyers. Each pair has a 4-second cooldown. Both Snap Slash and Golden Web require Crossed silk to be enabled.
  - **Twin Cocoon**. White threads drift toward you as your teammate binds. If no cocoon has formed, the threads linger for 1.5 seconds after they heal. Bind while your teammate is still binding or before the threads fade. Stay within 6 units with a clear line between you when your bind spends silk. Each bind keeps its original timing and silk cost. Once the cocoon forms, a shared shield blocks the first enemy hit against either player. If both binds succeed, the cocoon bursts, pushes back nearby ordinary enemies and restores an extra mask to each player. If your bind already filled your masks, your partner gets your bonus as a blue mask. An interrupted bind leaves no threads. Starting another bind replaces your lingering threads. Healing a teammate does not count.
- Play the needolin together nearby for a thread of silk and a short harmony. This adds no gameplay bonuses.

Open **Pause → Options → Gift rosaries**, select an online teammate and choose how many loose rosaries to give. Review the amount and confirm. Your teammate receives the gift automatically once they have enough room in their purse. If disconnected, rejoin using the same saves to finish the transfer.

A red-threaded needle at the screen edge helps you regroup. A solid needle points to an off-screen teammate in your room or to a local exit leading directly to their room. A hollow needle shows their approximate map direction. With one teammate sharing their location, tracking starts automatically. To choose among several, select **Choose needle target** in **Gift rosaries**.

When everyone is on the ground in the same room, the host can press `F5` to save the current co-op slot, including each player's position. For example, save outside a boss room and quit. The next time everyone selects their original slots, the team resumes outside that room. Saving at a bench or another checkpoint sets a new starting location. Background and quit saves update progress while keeping that location.

In supported boss rooms and boss arenas, the host automatically quick-saves once before the fight when the full team is together, synchronized and ready to save. When there is no safe time to quick-save, the fight uses its usual entrance checkpoint.

During play, the host can hold `F9` for 0.8 seconds to load the current co-op save for everyone, including during combat or while downed. Release early to cancel. **Pause → Co-op save** shows the save's location and time and lets you change keyboard and controller bindings. Guests can request a load for the host to confirm.

**Ask before permanent Steel Soul death** is on by default. The host can turn it off in **Pause → Options → Room settings**. The prompt shows the affected players and the location and time of the co-op save. The host can choose **Load co-op save**, retry a failed load, or confirm twice to allow permanent death.

A clash or a parry gives the striker half-length hitstop. The striker resumes control at normal speed, and teammates keep playing. The host can turn off **Clash hitstop only for the striker** in **Pause → Options → Room settings** to have the whole team pause together for the full length again.

## Updates and troubleshooting

Select the version in the multiplayer menu to read the five most recent releases. Notes are bundled in Chinese and work offline. Scroll with the mouse wheel, Page Up/Down or the on-screen arrows.

By default, SSMP checks this fork’s GitHub Releases for a new stable version once per launch. If an update is available, choose **View details** or **Download** from the title screen prompt. If you’ve already opened the multiplayer home screen, the prompt may appear there instead. It appears at most once per launch.

**Later** keeps the multiplayer update indicator visible and lets SSMP remind you next time you start the game. **Skip this release** hides both the prompt and the indicator until a newer release is available. Personal settings include **Check now** and separate switches for automatic checks, prompts and notes after an upgrade.

GitHub offers the full package. Nexus and Heybox require BepInEx 5 and may lag behind. Heybox copies the mod name for you to search. Check the version before downloading and exit the game before installing.

| Situation | What to do |
| --- | --- |
| Update to this fork's latest stable release | Close the game and run the fork package's `UPDATE.bat`. It checks GitHub Releases online. For versions up to 0.7.15 and packages without an updater, extract the new full ZIP and run its `INSTALL.bat`. |
| Version mismatch | Reinstall the same fork package on every player's machine, then host again. |
| Missing multiplayer menu | Look for `winhttp.dll` beside the game executable, then check `BepInEx\plugins\SSMP\SSMP.dll` and `BepInEx\LogOutput.log`. Logs of earlier game starts are kept for 10 days in `BepInEx\SSMP-logs\`. |
| Find a save backup | The installer attempts to back up existing saves to `save-backups\` beside the script and keeps the latest three archives. Copy any backups you need before deleting the extracted package. In-game backups made before joining are under `ssmp\coop-backups\` in the save profile. |

### Reporting a bug

Open **Report a bug** from the multiplayer home screen or pause settings. Include the time and steps to reproduce. **Your description and any diagnostics you include will appear in a public GitHub issue.** Leave out private details. You can turn diagnostics and log uploads off separately, copy diagnostics or export a local file. After a restart, the preview labels recent scenes and key events from earlier sessions.

**Log uploads are off by default for both methods.** Once you confirm, the Tokyo service forwards up to three recent SSMP session logs, including the current one, to a single secret gist. Raw logs are unredacted and may contain player IDs, chat, network addresses and local paths. **Anyone with the link can read the logs. Posting the issue makes the link public.**

The upload may succeed even if the issue fails or you abandon the draft. The service schedules deletion 30 days after upload. Copies saved by others may remain. Requests over 8 MiB are rejected without truncating logs. If uploading fails, retry or turn logs off to continue. ZIP files are for local export only.

#### Quick report

SSMP creates the issue for you. No GitHub sign-in is required. For multiplayer problems, the host and affected teammates should each submit a report while still in the same room. When you attach logs, a random room ID helps maintainers match reports. The issue omits this ID.

To receive updates, fill in **Contact email** and confirm your subscription within 48 hours of receiving the email. For 30 days after submission, you’ll get an email when a maintainer replies or the issue is closed or reopened. Your address stays private. You can unsubscribe from any notification.

#### Report with your GitHub account

Sign in to GitHub in your browser, review the draft and submit it. You don't need to grant SSMP access to your account. For long reports, paste the copied text into the issue when prompted. This option skips the contact email and the separate room ID.

#### My reports

SSMP remembers your last reporting method. **My reports** lets you view and refresh the last 50 records on this device. Reports awaiting a matching issue show as pending. Clearing the list only removes local records. Published issues and gists are unaffected.

See the [build and packaging guide](installer/README.md).

For the original mod's Thunderstore setup, Discord and contribution process, see the [upstream README](https://github.com/Extremelyd1/SSMP#readme). The [local contributing guide](CONTRIBUTING.md) documents the inherited code style.

## Command and settings reference

### Room chat

While connected, press Enter to type, Enter again to send to everyone in the room, or Esc to cancel. You can chat in the waiting room, during play and in cutscenes. Gamepad controls stay active while you type. Messages fade from the lower left. Open chat and scroll to review the last 100 messages. History survives scene changes and quick loads and clears on disconnect. SSMP does not log message text. Lines starting with `/` stay local.

### Local commands

Press `/` on the title screen or during play. Type the command name and any arguments, then press Enter to run it or Esc to cancel. Input stays on your device. Connection, rescue, quest and gift notifications appear briefly in the lower left.

- `/help` lists the available commands. `/list` shows the players in your room.
- `/invite` or `/inv` opens the Steam invitation dialog.
- `/coopsave` shows the current co-op save and party. `/coopsave off` switches the save back to solo play.
- `/copy [slot]` copies a save into an empty slot. `/delete <slot>` requires confirmation and makes a backup before deleting a save.
- `/memory` replays a defeated boss's memory in its room. `/giveup` abandons a locked encounter.

### Settings

Hosts edit room rules in **Pause → Options → Room settings** or from the multiplayer lobby. Guests can view the rules. For a restricted group, create a friends-only or private Steam lobby.

- Enemy health can scale by a fixed amount per extra player (50% of solo health by default), multiply per additional player or use a fixed multiplier.
- **Clash hitstop only for the striker** gives the striker half-length hitstop and lets teammates keep playing.
- **Share all map locations** shows everyone by default. If disabled, the host can still allow players with a compass to share their location.
- **Player names** controls overhead names. **Cloaks and hats** lets teammates see custom cloak colours and hats.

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
