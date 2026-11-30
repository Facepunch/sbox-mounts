# sbox-mounts
This is the home of the game mounts included with [s&box](https://sbox.game/).

Mounts let s&box load content from Steam games you own and have installed, converting their models, maps, materials, sounds, and more into s&box resources at runtime.
Players can then use that content in the Sandbox mode and other workshop games.

See the full [Mount API docs](https://sbox.game/dev/doc/game-mounts/) to learn more.

## Supported games

✅ supported · ⚠️ partial · ❌ not supported · ➖ not applicable · ❔ unverified

Games are ordered within each engine by the share of applicable features supported, with partial support breaking ties.

| Game | Ident | Engine | Maps | NPCs | Weapons | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [Alien Swarm](https://store.steampowered.com/app/630) | `alienswarm` | Source | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Black Mesa](https://store.steampowered.com/app/362890) | `bms` | Source | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Counter-Strike](https://store.steampowered.com/app/10) | `cstrike` | GoldSrc | ✅ | ❌ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Counter-Strike: Condition&nbsp;Zero](https://store.steampowered.com/app/80) | `czero` | GoldSrc | ✅ | ❌ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Counter-Strike: Global Offensive](https://store.steampowered.com/app/4465480) | `csgo` | Source | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Counter-Strike: Source](https://store.steampowered.com/app/240) | `css` | Source | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Cry of Fear](https://store.steampowered.com/app/223710) | `cof` | GoldSrc | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Day of Defeat](https://store.steampowered.com/app/30) | `dod` | GoldSrc | ✅ | ❌ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Day of Defeat: Source](https://store.steampowered.com/app/300) | `dods` | Source | ✅ | ❌ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Deathmatch Classic](https://store.steampowered.com/app/40) | `dmc` | GoldSrc | ✅ | ❌ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [DOOM + DOOM II](https://store.steampowered.com/app/2280) | `doom` | Doom | ✅ | ❌ | ❌ | ➖ | ✅ | ✅ | ✅ |
| [Dota 2 (Source 1)](https://store.steampowered.com/app/570) | `dota` | Source | ⚠️ | ❌ | ❔ | ❔ | ❔ | ❔ | ❔ |
| [Dungeon Keeper&nbsp;2](https://store.steampowered.com/app/2616460) | `dk2` | Bullfrog | ✅ | ❌ | ➖ | ✅ | ✅ | ✅ | ✅ |
| [Garry's Mod](https://store.steampowered.com/app/4000) | `gmod` | Source | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Half-Life](https://store.steampowered.com/app/70) | `hl1` | GoldSrc | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Half-Life&nbsp;2 (+&nbsp;Episodes)](https://store.steampowered.com/app/220) | `hl2` | Source | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Half-Life 2: Deathmatch](https://store.steampowered.com/app/320) | `hl2dm` | Source | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Half-Life 2: Episode One](https://store.steampowered.com/app/380) | `ep1` | Source | ⚠️ | ❌ | ❔ | ❔ | ❔ | ❔ | ❔ |
| [Half-Life 2: Episode Two](https://store.steampowered.com/app/420) | `ep2` | Source | ⚠️ | ❌ | ❔ | ❔ | ❔ | ❔ | ❔ |
| [Half-Life 2: Lost Coast](https://store.steampowered.com/app/340) | `lostcoast` | Source | ⚠️ | ❌ | ❔ | ❔ | ❔ | ❔ | ❔ |
| [Half-Life Deathmatch: Source](https://store.steampowered.com/app/360) | `hldms` | Source | ⚠️ | ❌ | ❔ | ❔ | ❔ | ❔ | ❔ |
| [Half-Life: Blue&nbsp;Shift](https://store.steampowered.com/app/130) | `bshift` | GoldSrc | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Half-Life: Opposing&nbsp;Force](https://store.steampowered.com/app/50) | `opfor` | GoldSrc | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Half-Life: Source](https://store.steampowered.com/app/280) | `hls` | Source | ❔ | ❌ | ❔ | ❔ | ❔ | ❔ | ❔ |
| [Left 4 Dead](https://store.steampowered.com/app/500) | `l4d` | Source | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Left 4 Dead 2](https://store.steampowered.com/app/550) | `l4d2` | Source | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Natural Selection 2](https://store.steampowered.com/app/4920) | `ns2` | Spark | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Overgrowth](https://store.steampowered.com/app/25000) | `overgrowth` | Phoenix | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Portal](https://store.steampowered.com/app/400) | `portal` | Source | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Portal 2](https://store.steampowered.com/app/620) | `portal2` | Source | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Quake](https://store.steampowered.com/app/2310) | `quake` | Quake | ⚠️ | ❌ | ❌ | ✅ | ⚠️ | ✅ | ✅ |
| [Quake III Arena](https://store.steampowered.com/app/2200) | `quake3` | idTech 3 | ✅ | ❌ | ❌ | ⚠️ | ❌ | ✅ | ✅ |
| [Return to Castle Wolfenstein](https://store.steampowered.com/app/9010) | `rtcw` | idTech 3 | ✅ | ❌ | ❌ | ⚠️ | ❌ | ✅ | ✅ |
| [Ricochet](https://store.steampowered.com/app/60) | `ricochet` | GoldSrc | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Serious Sam HD: The First Encounter](https://store.steampowered.com/app/41000) | `ss_hd_tfe` | Serious Engine 3 | ✅ | ❌ | ❌ | ✅ | ❌ | ✅ | ✅ |
| [Serious Sam HD: The Second Encounter](https://store.steampowered.com/app/41010) | `ss_hd_tse` | Serious Engine 3 | ✅ | ❌ | ❌ | ✅ | ❌ | ✅ | ✅ |
| [Sven Co-op](https://store.steampowered.com/app/225840) | `svencoop` | GoldSrc | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Team Fortress 2](https://store.steampowered.com/app/440) | `tf2` | Source | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Team Fortress Classic](https://store.steampowered.com/app/20) | `tfc` | GoldSrc | ✅ | ❌ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Wolfenstein: Enemy&nbsp;Territory](https://store.steampowered.com/app/1873030) | `wolfet` | idTech 3 | ✅ | ❌ | ❌ | ⚠️ | ❌ | ✅ | ✅ |

### Source 1

| Game | Ident | Maps | NPCs | Weapons | Models | Anims | Sounds | Materials |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| [Counter-Strike: Source](https://store.steampowered.com/app/240) | `css` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Garry's Mod](https://store.steampowered.com/app/4000) | `gmod` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Half-Life&nbsp;2 (+&nbsp;Episodes)](https://store.steampowered.com/app/220) | `hl2` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Team Fortress 2](https://store.steampowered.com/app/440) | `tf2` | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Day of Defeat: Source](https://store.steampowered.com/app/300) | `dods` | ✅ | ❌ | ✅ | ✅ | ✅ | ✅ | ✅ |
| [Bloody Good Time](https://store.steampowered.com/app/2450) | `bgt` | ❔ | ✅ | ❌ | ✅ | ✅ | ✅ | ✅ |
| [Portal](https://store.steampowered.com/app/400) | `portal` | ⚠️ | ❌ | ⚠️ | ⚠️ | ❔ | ❔ | ❔ |
| [Alien Swarm](https://store.steampowered.com/app/630) | `alienswarm` | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Black Mesa](https://store.steampowered.com/app/362890) | `bms` | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Counter-Strike: Global Offensive](https://store.steampowered.com/app/4465480) | `csgo` | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Half-Life 2: Deathmatch](https://store.steampowered.com/app/320) | `hl2dm` | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Half-Life 2: Episode One](https://store.steampowered.com/app/380) | `ep1` | ⚠️ | ❌ | ❔ | ❔ | ❔ | ❔ | ❔ |
| [Half-Life 2: Episode Two](https://store.steampowered.com/app/420) | `ep2` | ⚠️ | ❌ | ❔ | ❔ | ❔ | ❔ | ❔ |
| [Half-Life 2: Lost Coast](https://store.steampowered.com/app/340) | `lostcoast` | ⚠️ | ❌ | ❔ | ❔ | ❔ | ❔ | ❔ |
| [Half-Life Deathmatch: Source](https://store.steampowered.com/app/360) | `hldms` | ⚠️ | ❌ | ❔ | ❔ | ❔ | ❔ | ❔ |
| [Left 4 Dead 2](https://store.steampowered.com/app/550) | `l4d2` | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
| [Left 4 Dead](https://store.steampowered.com/app/500) | `l4d` | ⚠️ | ❌ | ❔ | ⚠️ | ❔ | ❔ | ❔ |
