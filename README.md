# IW Engine mounts for s&box
Play Call of Duty Zombies and the multiplayer of the first Call of Duty games in [s&box](https://sbox.game/)'s Sandbox mode, straight from the copies of the games you own on Steam. This is a fork of [Facepunch/sbox-mounts](https://github.com/Facepunch/sbox-mounts) that adds mounts for games made with Infinity Ward's IW engine and its variants, such as the versions that Treyarch and other studios modified for their own games.

| Game | Project | Maps |
| --- | --- | --- |
| [Call of Duty (2003)](https://store.steampowered.com/app/2620) | [`IWEngine/CallOfDuty`](IWEngine/CallOfDuty) | All 16 multiplayer maps: Bocage, Brecourt, Carentan, Chateau, Dawnville, Depot, Harbor, Hürtgen, Neuville, Pavlov, POW Camp, Railyard, Rocket, Ship, Stalingrad, Tigertown. With [United Offensive](https://store.steampowered.com/app/2640) installed also its 11: Arnhem, Berlin, Cassino, Foy, Italy, Kharkov, Kursk, Ponyri, Rhine Valley, Sicily, Stanjel |
| [Call of Duty 2](https://store.steampowered.com/app/2630) | [`IWEngine/CallOfDuty2`](IWEngine/CallOfDuty2) | All 15 multiplayer maps: Beltot, Brecourt, Burgundy, Caen, Carentan, El Alamein, Leningrad, Matmata, Moscow, Rostov, St. Mere Eglise, Stalingrad, Toujane, Villers-Bocage, Wallendar |
| [Call of Duty 4: Modern Warfare](https://store.steampowered.com/app/7940) | [`IWEngine/CallOfDuty4`](IWEngine/CallOfDuty4) | All 21 multiplayer maps: Ambush, Backlot, Bloc, Bog, Broadcast, Chinatown, Countdown, Crash, Creek, Crossfire, District, Downpour, Killhouse, Overgrown, Pipeline, Shipment, Showdown, Strike, Vacant, Wet Work, Winter Crash |
| [Call of Duty: Modern Warfare 2 (2009)](https://store.steampowered.com/app/10180) | [`IWEngine/ModernWarfare2`](IWEngine/ModernWarfare2) | The 16 multiplayer maps without the map packs: Afghan, Derail, Estate, Favela, Highrise, Invasion, Karachi, Quarry, Rundown, Rust, Scrapyard, Skidrow, Sub Base, Terminal, Underpass, Wasteland |
| [Call of Duty: World at War](https://store.steampowered.com/app/10090) | [`IWEngine/WorldAtWar`](IWEngine/WorldAtWar) | Nacht der Untoten, Verrückt, Shi No Numa, Der Riese |
| [Call of Duty: Black Ops II](https://store.steampowered.com/app/212910) | [`IWEngine/BlackOps2`](IWEngine/BlackOps2) | Nuketown, TranZit, Town, Farm, Bus Depot, Die Rise, Mob of the Dead, Buried, Origins |

All of them are works in progress; the [IW engine section](#iw-engine) says what works and what doesn't yet. This is an unofficial fan project, not affiliated with or endorsed by Activision, Treyarch or Infinity Ward. No game files are included: everything is read from your own installation.

To try one, open its `.sbproj` in the s&box editor and press play. Call of Duty (2003) opens its lobby with F7, Call of Duty 2 with F8, Call of Duty 4 with F9, Modern Warfare 2 with F10, World at War with F6, Black Ops II with F4. Every mount that is loaded also has a lobby button in the pause menu (Esc, or Shift+Esc in the editor). It turns the mount on by itself, which can take some seconds the first time. The editor keeps some of the function keys to itself, so F10 opens the lobby there as well, except for Black Ops II.

The rest of this page comes from the original repository.

---

# sbox-mounts
This is the home of the game mounts included with [s&box](https://sbox.game/).

Mounts let s&box load content from Steam games you own and have installed, converting their models, maps, materials, sounds, and more into s&box resources at runtime.
Players can then use that content in the Sandbox mode and other workshop games.

See the full [Mount API docs](https://sbox.game/dev/doc/game-mounts/) to learn more.

## Supported games

**We support 59 of the 152,290 games released on Steam. Only 152,231 to go.** ([SteamDB, 4 December 2026](https://steamdb.info/stats/releases/))

✅ supported · ⚠️ partial · ❌ not supported · ➖ not applicable · ❔ unverified

Games are ordered within each engine by the share of applicable features supported, with partial support breaking ties.

### Source 2

| Game | Ident | Maps | NPCs | Weapons | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [Aperture Desk Job](https://store.steampowered.com/app/1902490) | `deskjob` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Artifact Classic](https://store.steampowered.com/app/583950) | `artifact` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Artifact Foundry](https://store.steampowered.com/app/1269260) | `artifactfoundry` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [CATLINES](https://store.steampowered.com/app/5300870) | `catlines` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Counter-Strike 2](https://store.steampowered.com/app/730) | `cs2` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Deadlock](https://store.steampowered.com/app/1422450) | `deadlock` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Dota 2](https://store.steampowered.com/app/570) | `dota2` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Dota Underlords](https://store.steampowered.com/app/1046930) | `underlords` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Half-Life: Alyx](https://store.steampowered.com/app/546560) | `hlalyx` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [SteamVR Home](https://store.steampowered.com/app/250820) | `steamvrhome` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [The Lab - Robot Repair](https://store.steampowered.com/app/450390) | `robotrepair` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |

### Source 1

| Game | Ident | Maps | NPCs | Weapons | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [Counter-Strike: Source](https://store.steampowered.com/app/240) | `css` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Garry's Mod](https://store.steampowered.com/app/4000) | `gmod` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Half-Life&nbsp;2 (+&nbsp;Episodes)](https://store.steampowered.com/app/220) | `hl2` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Team Fortress 2](https://store.steampowered.com/app/440) | `tf2` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Day of Defeat: Source](https://store.steampowered.com/app/300) | `dods` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Titanfall 2](https://store.steampowered.com/app/1237970) | `r2` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Bloody Good Time](https://store.steampowered.com/app/2450) | `bgt` | ❔ | ✅ | ⚠️ | ✅ | ✅ | ✅ | ✅ |
| [Left 4 Dead](https://store.steampowered.com/app/500) | `l4d` | ⚠️ | ❌ | ✅ | ⚠️ | ⚠️ | ⚠️ | ⚠️ |
| [Counter-Strike: Global Offensive](https://store.steampowered.com/app/4465480) | `csgo` | ⚠️ | ⚠️ | ⚠️ | ⚠️ | ❔ | ❔ | ❔ |
| [Left 4 Dead 2](https://store.steampowered.com/app/550) | `l4d2` | ⚠️ | ❌ | ⚠️ | ⚠️ | ❔ | ❔ | ❔ |
| [Jabroni Brawl: Episode 3](https://store.steampowered.com/app/869480) | `jbep3` | ⚠️ | ❔ | ⚠️ | ⚠️ | ❔ | ❔ | ❔ |
| [Portal](https://store.steampowered.com/app/400) | `portal` | ⚠️ | ⚠️ | ⚠️ | ⚠️ | ⚠️ | ⚠️ | ⚠️ |
| [Alien Swarm](https://store.steampowered.com/app/630) | `alienswarm` | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Black Mesa](https://store.steampowered.com/app/362890) | `bms` | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Half-Life 2: Deathmatch](https://store.steampowered.com/app/320) | `hl2dm` | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Half-Life 2: Episode One](https://store.steampowered.com/app/380) | `ep1` | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Half-Life 2: Episode Two](https://store.steampowered.com/app/420) | `ep2` | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Half-Life 2: Lost Coast](https://store.steampowered.com/app/340) | `lostcoast` | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Half-Life Deathmatch: Source](https://store.steampowered.com/app/360) | `hldms` | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Portal 2](https://store.steampowered.com/app/620) | `portal2` | ⚠️ | ⚠️ | ❔ | ⚠️ | ⚠️ | ⚠️ | ⚠️ |
| [Dota 2 (Source 1)](https://store.steampowered.com/app/570) | `dota` | ⚠️ | ❌ | ❔ | ❔ | ❔ | ❔ | ❔ |
| [Half-Life: Source](https://store.steampowered.com/app/280) | `hls` | ❔ | ❌ | ❔ | ❔ | ❔ | ❔ | ❔ |

### GoldSrc

| Game | Ident | Maps | NPCs | Weapons | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [Half-Life](https://store.steampowered.com/app/70) | `hl1` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Counter-Strike: Condition&nbsp;Zero](https://store.steampowered.com/app/80) | `czero` | ✅ | ❌ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Counter-Strike](https://store.steampowered.com/app/10) | `cstrike` | ✅ | ❌ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Day of Defeat](https://store.steampowered.com/app/30) | `dod` | ✅ | ❌ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Deathmatch Classic](https://store.steampowered.com/app/40) | `dmc` | ✅ | ❌ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Cry of Fear](https://store.steampowered.com/app/223710) | `cof` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Half-Life: Blue&nbsp;Shift](https://store.steampowered.com/app/130) | `bshift` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Half-Life: Opposing&nbsp;Force](https://store.steampowered.com/app/50) | `opfor` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Ricochet](https://store.steampowered.com/app/60) | `ricochet` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Sven Co-op](https://store.steampowered.com/app/225840) | `svencoop` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Team Fortress Classic](https://store.steampowered.com/app/20) | `tfc` | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Counter-Strike Nexon](https://store.steampowered.com/app/273110) | `csnz` | ❌ | ⚠️ | ❌ | ⚠️ | ⚠️ | ⚠️ | ⚠️ |

### Phoenix

| Game | Ident | Maps | NPCs | Weapons | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [Overgrowth](https://store.steampowered.com/app/25000) | `overgrowth` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |

### Spark

| Game | Ident | Maps | NPCs | Weapons | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [Natural Selection 2](https://store.steampowered.com/app/4920) | `ns2` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |

### Unity

| Game | Ident | Maps | NPCs | Weapons | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [Little Kitty, Big City](https://store.steampowered.com/app/1177980) | `littlekitty` | ✅ | ✅ | ➖ | ✅ | ✅ | ⚠️ | ✅ |
| [Rust](https://store.steampowered.com/app/252490) | `rust` | ❌ | ❌ | ❌ | ⚠️ | ❔ | ❌ | ⚠️ |

### id Tech 1 (Doom engine)

| Game | Ident | Maps | NPCs | Weapons | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [DOOM + DOOM II](https://store.steampowered.com/app/2280) | `doom` | ✅ | ✅ | ✅ | ➖ | ✅ | ✅ | ✅ |

### Serious Engine 3

| Game | Ident | Maps | NPCs | Weapons | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [Serious Sam HD: The First Encounter](https://store.steampowered.com/app/41000) | `ss_hd_tfe` | ✅ | ❌ | ❌ | ✅ | ❌ | ✅ | ✅ |
| [Serious Sam HD: The Second Encounter](https://store.steampowered.com/app/41010) | `ss_hd_tse` | ✅ | ❌ | ❌ | ✅ | ❌ | ✅ | ✅ |

### id Tech 2 (Quake engine)

| Game | Ident | Maps | NPCs | Weapons | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [Quake](https://store.steampowered.com/app/2310) | `quake` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |

### id Tech 3

| Game | Ident | Maps | NPCs | Weapons | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [Quake III Arena](https://store.steampowered.com/app/2200) | `quake3` | ✅ | ❌ | ❌ | ⚠️ | ❌ | ✅ | ✅ |
| [Return to Castle Wolfenstein](https://store.steampowered.com/app/9010) | `rtcw` | ✅ | ❌ | ❌ | ⚠️ | ❌ | ✅ | ✅ |
| [Wolfenstein: Enemy&nbsp;Territory](https://store.steampowered.com/app/1873030) | `wolfet` | ✅ | ⚠️ | ❌ | ✅ | ⚠️ | ✅ | ✅ |

### IW engine

| Game | Ident | Maps | NPCs | Weapons | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [Call of Duty (2003)](https://store.steampowered.com/app/2620) | `cod1` | ⚠️ | ⚠️ | ⚠️ | ✅ | ⚠️ | ⚠️ | ✅ |
| [Call of Duty 2](https://store.steampowered.com/app/2630) | `cod2` | ⚠️ | ⚠️ | ⚠️ | ✅ | ⚠️ | ⚠️ | ⚠️ |
| [Call of Duty 4: Modern Warfare](https://store.steampowered.com/app/7940) | `cod4` | ⚠️ | ⚠️ | ⚠️ | ✅ | ⚠️ | ⚠️ | ⚠️ |
| [Call of Duty: Modern Warfare 2 (2009)](https://store.steampowered.com/app/10180) | `mw2` | ⚠️ | ⚠️ | ⚠️ | ✅ | ⚠️ | ⚠️ | ⚠️ |
| [Call of Duty: World at War - Zombies](https://store.steampowered.com/app/10090) | `wawzm` | ⚠️ | ⚠️ | ⚠️ | ✅ | ⚠️ | ⚠️ | ✅ |
| [Call of Duty: Black Ops II - Zombies](https://store.steampowered.com/app/212910) | `bo2zm` | ⚠️ | ⚠️ | ⚠️ | ✅ | ⚠️ | ⚠️ | ✅ |

> 🚧 **Call of Duty (2003) is a work in progress.** All 16 multiplayer maps are playable against bots in Team Deathmatch, Deathmatch, Search and Destroy, Retrieval, Headquarters and Behind Enemy Lines, on the maps that were made for them, with the original rules, spawn points, light, fog, sky, ambience, placed effects and minefields. The multiplayer guns, grenades, scopes and the Panzerfaust have their original numbers, animations and sounds, along with the game's own movement (crouch and prone), player models, voices, announcer, compass, scoreboard, kill feed, death animations and killcam. Soldiers can also be spawned as NPCs. F7 opens a lobby to pick the map, game type, options, team, player model and weapon. Hit markers with a hit and a headshot sound are an extra that the original did not have (`cod.hitmarkers 0` turns them off). With the expansion United Offensive installed, its 11 maps, guns, soldiers, sprinting and the game types Capture the Flag, Domination and Base Assault are there too, along with its tanks, jeeps and flak guns. They can be driven and fired by players and bots, run people over, and are in the spawn menu for Sandbox as well. Guns are put away in a vehicle, and whoever mans the gun on top can be shot. Mounted MG42s, leaning, quick chat and the single player campaigns are not in yet. Co-op has been tested with two players on one PC, but not between two PCs.

> 🚧 **Call of Duty 2 is a work in progress.** All 15 multiplayer maps are playable in Team Deathmatch and Deathmatch against bots, with the original spawn points, light, fog, sky, ambience, placed effects and minefields. The multiplayer guns, scopes, frag and smoke grenades and binoculars have their original numbers, animations and sounds, along with crouch and prone, player models, battle chatter, announcer, healing over time, compass, grenade warnings, scoreboard, kill feed, death animations and killcam. Soldiers can also be spawned as NPCs. F8 opens a lobby to pick the map, game type, options, team, player model and weapon. A headshot sound is an extra that the original did not have (`cod2.hitmarkers 0` turns hit markers off). Mounted machine guns, leaning, climbing over walls, quick chat, the other game types and the single player campaign are not in yet, and a few props have no texture because their picture format can't be read. Co-op and the lobby have not been tested between two PCs.

> 🚧 **Call of Duty 4 is a work in progress.** All 21 multiplayer maps are playable in Team Deathmatch and Free-for-all against bots, with the original scoring, spawn points, light, fog, sky, ambience, placed effects, invisible walls and deadly areas. 91 guns and launchers, with their silencers, sights, grips and grenade launchers, the knife, and frag, flash, stun and smoke grenades have their original numbers, animations and sounds, and are on their own spawn menu pages. Sprinting, crouch and prone, the soldiers of all four sides, battle chatter, announcer, music, healing over time, minimap, scoreboard, kill feed, death animations and killcam work too. Soldiers can also be spawned as NPCs. F9 opens a lobby to pick the map, game type, options, team, player model and class. In matches V or H strikes with the knife, G and T throw grenades straight away (hold to cook, switch guns to cancel; the lobby can put them back in the hand), B switches to the grenade launcher under the barrel and 6 calls in a killstreak. Perks, the UAV, airstrike and helicopter, C4 and claymores, 55 ranks with their unlocks, challenges, gun camos and Create a Class work, and the HUD, scoreboard and menus are laid out like the original. Unlike in the original, classes can also be edited during a match; the change counts from the next spawn. Smoke and dust are at half strength by default, which the lobby can change. `cod4.unlock_everything 1` opens everything without ranking up. `cod4.brightness` in the console (0.5 to 2) makes the maps brighter. The Javelin has a simple viewfinder instead of its own. Domination, Search and Destroy, Sabotage and Headquarters are new and have only been tried on Crash so far. The single player campaign and visible light beams are not in yet, golden guns shine less than they should, and two textures can't be read. Matches have been tried on nine of the maps so far. Co-op and the lobby have been tested with two players on one PC, but not between two PCs. Outside of matches, K opens a menu with attachments and camouflage for the gun in your hands. The mount has room for one extra game type: code put into `Code/Extras` can add its own through the hooks in `Match/Match.Extra.cs`. None is included.

> 🚧 **Modern Warfare 2 is a work in progress.** The 16 multiplayer maps are playable against bots in Team Deathmatch, Free-for-all, Domination, Search and Destroy, Demolition, Capture the Flag, Sabotage and Headquarters. The guns with akimbo and launchers, killstreaks, perks, Create a Class, challenges, titles and emblems, killcam and scoreboard are in, and soldiers can also be spawned as NPCs. F10 opens a lobby. It has only been tried alone in the editor: not yet in the released game or with two players. The Stealth Bomber, Pave Low, Emergency Airdrop, picking up care packages, each perk by itself, lock-on, mantling and how some game types end are untested. 26 pictures are in a format that can't be read yet, some of which get a stand-in. The campaign, Special Ops and the map packs are not in.

> 🚧 **World at War is a work in progress.** All four Zombies maps are playable in rounds: Nacht der Untoten, Verrückt, Shi No Numa and Der Riese, with their doors, window boards, wall guns, mystery box, perk machines, power, traps, Der Riese's teleporters and Pack-a-Punch, and Shi No Numa's zip line. Zombies, crawlers and hellhound rounds, guns, grenades, Monkey Bombs and Bouncing Betties, the original player characters and their voice lines, fog, placed effects, map sounds, the original skies, drinking and Pack-a-Punch animations, red barrels, radios and the hidden secrets work, and F6 opens a lobby menu. The lobby also has two extras that the original did not have: perk machines in Nacht der Untoten (off by default) and a solo self-revive with Quick Revive (on by default). The maps have the original's colours, lamps and moving clouds; `waw.brightness` in the console (0.5 to 2) makes them brighter. Background music is not in yet. Co-op has not been tested between two PCs.

> 🚧 **Black Ops II is a work in progress.** Zombies, guns, special weapons, grenades, Claymores, knives, perks and a wave-based Zombies Mode are playable. All nine original maps load: Nuketown, TranZit, Town, Farm, Bus Depot, Die Rise, Mob of the Dead, Buried and Origins, each with its own lighting, doors, wall guns, mystery boxes and perk machines. Zombies follow the game's own paths and spawn points, tear boards off windows and climb in, players rebuild them, and perk machines need the power switch or Origins' generators. Fog, map sounds, moving lifts, the bus, tank, gondola and plane, buildables, Afterlife and the smaller Easter eggs work, and F4 opens a lobby menu to pick the map, options and characters. The main Easter egg quests, bosses, giant robots, staff building, TranZit's bus parts, Mob of the Dead's traps, Grief and Turned are not in yet. Co-op, including the lobby, has not been tested between two PCs.

### Unreal Engine 2

| Game | Ident | Maps | NPCs | Weapons | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [POSTAL 2 (+ Paradise Lost and Share the Pain)](https://store.steampowered.com/app/223470) | `postal2` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |

## Development
You will need a copy of s&box to develop mounts. You can get it on [Steam](https://store.steampowered.com/app/590830/sbox/) and switch to the [staging branch](https://sbox.game/dev/doc/getting-started/staging-branch), or  [build it from source](https://github.com/Facepunch/sbox-public).

The mounts in this repo are grouped by engine into projects. Open an `.sbproj` in the s&box editor to start working.

#### Testing in the client
To test changes in the game client, run `BuildMounts.bat` to build and package the contents of this repo.

The output will be copied to `game/mounts/` in your s&box installation directory, and the mounts will be available in your client. This is useful for testing the real user experience, like the mounting flow, or map selection.

## Contributing
Anyone can contribute. Pull requests adding support for new engines and games, improving import accuracy, or fixing bugs are welcome!

Please follow the s&box contribution and style [guidelines](https://github.com/Facepunch/sbox-public/blob/master/CONTRIBUTING.md), and review your own changes before opening a PR.

For help or to show off what you're working on, join the discussion on the s&box [discord](https://discord.gg/sbox) or on the [forums](https://sbox.game/f).
