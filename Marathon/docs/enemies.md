# Enemies

21 enemies are listed in `Code/Resources/EnemyCatalog.cs`, and 162 runners (the player characters) in `RunnerCatalog.cs`. `MarathonEnemy.cs` decides what they do, `EnemyAnimator.cs` moves them, `EnemyPrefabLoader.cs` builds them.

## What is the game's and what is the mount's

| Thing | Source |
|---|---|
| Bodies, looks, faces, clips, turning speeds | game files |
| Health of UESC robots in all three ranks | game table, class `808054C7` (below) |
| Recruit health (90); turret health (180, no shield); all UESC shields | marathonmeta.gg, which credits Xenonymity and Wheatly; it agrees with the game's table where both have a number |
| Health of tick 30, husk 200, praetorian 2000/400, queen 6000, compiler 5000/500 | the mount's estimates |
| How each kind fights | game codex, wikis and players' guides |
| What the trooper's sheet takes (300, commander 500), three times the damage on its weak point, that it stays broken | the mount's |
| Timings, distances, melee damage, the share of gun damage they do | the mount's |
| Which gun each robot carries | the mount's; not in the files |
| Tick speed (walk 50, run 260 units/s) | the mount's; its steps are too small to measure |
| UESC and anomalies fighting each other | the mount's |

The game's AI logic itself has not been read.

## How they fight

| Enemy | Does |
|---|---|
| Recruit | patrols, warns its patrol, shoots from cover |
| Assault Trooper | presses in behind a flat sheet of hard light, which can be shot away (below) |
| Ghost | cloaks, comes round behind, shows itself to shoot |
| Scout | stays far off; a laser settles on you before the shot |
| Grenadier | lobs grenades at your last known place |
| Commanders | tougher and quicker; the scout's blasts anyone who gets close |
| Warden | boss: gold shield, slam, heavy gun |
| Surveillance Drone | unarmed; follows you and calls patrols |
| Turret | sees all round; stands on what it is put on, or hangs from the ceiling it is put on |
| Tick | runs at you and explodes |
| Tick Queen | bites; burrows and comes up beside you |
| Husk | shambles, then charges |
| Praetorian | the same, bigger |
| Compiler | hovers, teleports, sends orbs that follow you |

Blasts aren't marked as explosions: the sandbox mode would throw players across the map. They carry the tag `marathon_blast` instead.

## Runners

Nine shells with their skins, 162 in all: Assassin 24, Bishop 10, Destroyer 22, Recon 18, Rook 11, Sentinel 14, Thief 22, Triage 20, Vandal 21. They shoot, dodge and die with the game's own third-person clips.

**As player models:** every runner is also a model, `characters/runners/{shell}_{skin}`. The Workshop add-on "Modular Player Model Changer" lists a mounted model only if its path contains a word like "character", and accepts it only if the bones have names it knows. The game stores only hashes of its bone names, so `HumanBones.cs` gives the shared ones Source's names. The add-on remembers what it turned down by path in `player_model_changer_previews_v1.txt`, so a model that starts to fit needs a new path. The runners work in it. It also lists the 737 `characters/{hash}` models.

- **Body:** class `8080BAAD` lists components (`8080BADB`): body, then head and hair (`8080A322`). `BodyModelLoader` joins them (`Pieces`).
- **Skeletons:** `11F9` Thief, `12FF` Triage, `1353` Recon, `1278` Destroyer, `154A` Vandal, `1425` Bishop, `1C35` one Triage body, `0D7A` shared by Assassin, Sentinel and Rook.
- **Clips:** made for rig piece `C2D413D4` with 60 slots.
- **Names of skins** follow marathondb.gg. Those not listed there are called "Unlisted NN". The name Bishop for the newest shell follows senseos.gg.
- **Left out:** `80ABBFB7` (grey, no textures) and `80ABCE1D` (a second copy of a Destroyer).
- **The mount's own:** their health, guns, how they fight, and which clips serve as flinches. Their abilities are not built.

## Rigs (tag class `8080BADB`)

Find `8080AE7F` at offset `i` (from 0x288 on); `shift = i - 0x288`.

| At | Holds |
|---|---|
| `i - 8`, `i + 8` | number of rig pieces, then `{u32 hash, u16 slots, u16 kind}` each |
| `0x218 + shift` | bone to slot table |
| `0x1E0 + shift` | per slot, 0x48 bytes: u16[4] rotation kind, [14] position kind, [15] reference bone, [22] own bone, [23] limb end |
| `0x1F0 + shift` | local rest poses, 32 bytes each |

- **Rotation kinds:** 2 and 6 absolute in body space; 1 a change from rest (its offset is turned by the rest rotation); 0, 3, 4 absolute in the parent.
- **Position kinds** of body-space bones: 4 rest plus offset; 1 follows the parent; 0 and 3 offset from the reference bone along the body's axes.

## Clips

- A clip lists the rig pieces it was made for at `0x170`. **Matching these tells whose clip it is.** All robots share piece `522AAFD7` with 62 slots.
- Clips run on the spot. Ground speed is measured from the planted foot.
- **Bodies fall** (`EnemyFall.cs`). The game's death clips end in poses with the limbs still in the air, because its physics finishes them; frozen there, bodies would float. `EnemyAnimator.Die` plays the clip while the body still stands, and as the hips sink below about two thirds of their height fifteen linked bodies take over (nothing in the clips marks the moment). Not later: a clip lands on a flat floor at the enemy's feet with the hips still well up, which on real ground looks like hitting an invisible floor. The Compiler follows its clip to its lowest point. Off the ground, or without a clip, that happens at once. The drone, the Compiler and the queen fall as one piece, turrets stay up, guns drop by themselves. Weights, thickness and joint limits are the mount's.
- A joint's limits are widened to the pose it starts from, and speeds are capped: without that some bodies are flung away.
- **Feet on the ground:** the path mesh lies up to a foot over or under uneven ground, so `EnemyAnimator.Stand` moves the body to what is really there.
- Each machine lets its own copy fall, so bodies can lie differently for each player.
- A death is reported at once (`MarathonEnemy.Leave`) and the body removed 12 s after its clip. The engine's `FinishDeath` does both together, so it isn't used: delaying it delays the kill feed.
- Names were recovered from name hashes. Those of deaths, flinches, staggers, and of the tick, drone and turret are unknown; they were chosen by what they show.
- **Aim grids** are additive: 8 rows of 45° (row 3 is ahead) by 5 pitches (-50, -20, 0, 20, 50). Shorter ones have 5 or 7 rows, centred.

- The tick's walk is `80A97303`. Others that look alike are changes to a pose, not poses, and lay it on its side.

## Parts that belong together

A robot's model holds its pieces several times: whole, damaged, torn off, and for each rank, all in the same place, which flickers if all are drawn.
Each part has a group (u16 at `+0x14`), and the gear part that owns the model lists the states of every group (class `8080BACC`, pairs `8080BAD0`).
`PartGroups.cs` keeps those of an unhurt robot. The anomalies have no such list and are drawn whole.

## Ranks

The game names a body's versions `uesc_{rank}_{kind}` (FNV-1 hashes, value of `4C58EF8F`, "permutation"); the scout is its `sniper`.
Each rank has its own helmet, armour and pack. `EnemyKind.Rank` says which one an enemy shows. Its health table goes by `type` and `unit_type`:

| | ghost | sniper | grenadier | assault | Here |
|---|---|---|---|---|---|
| elite | 105 | 140 | 320 | 360 | the regular robot |
| miniboss | 600 | 680 | 780 | 900 | "Commander" |
| boss | 4000 | 4400 | 4800 | 5200 | "Boss" |

The recruit only has `base`. The warden is a ghost boss with paints of its own. Bosses wear look 10. Nothing
found ties a look to a rank, so the looks are the mount's choice, as are bosses fighting like commanders and having the warden's shield (320).

## Being hit

Sparks for the robots and blood for the rest are s&box's own impact effects (`metal` and `flesh`): what the game shows runs on the
graphics card and can't be read. Flinches and staggers are the game's clips. At most four impacts are shown for one shotgun blast.

## Jets

The UESC robots have jets on the back, and all but the recruit and scout have them in the feet too. They burn when the game's clips say so: in dodges, shield bashes and some staggers, and in the air. `effects.md` says how they are drawn and what is the mount's own.

A robot left in mid-air would hang there for good (its mover holds it), so `MarathonEnemy.LetFall` hands it to physics.

## Looks and faces

- `Look` in the catalogue picks a livery (see `materials.md`). 0 is usually standard and 5 a commander's; the ghost uses 3 and 1, the warden 10 of `80A9657D`.
- **Mood** (value `6EE59C31`, in steps of 0.25): 0 calm, 1 suspicious, 2 and 3 fighting.

## The assault trooper's shield

Drawn by `Code/Game/EnemyShield.cs` and `Assets/shaders/marathon_shield.shader`; hits are handled in `MarathonEnemy.OnDamaging`.

From the game (model `80A96637`):

- The sheet is material `80A96625`, a slab 4 x 42 x 76 inches held by bone 3. Its shader blurs what is behind it and lights its edges and wherever it cuts into something.
- The weak point is drawn by the same shader: a glowing frame round a square of 20 cm, to the trooper's right of the middle (x 0.88, y -0.16, z 1.15 m in the rest pose).
- Value `EB766AE0` turns the sheet red with stripes running over it. `AB1B151B` (Formed) dissolves it.
- The cubes that project it are four on bone 3 and four on the hand (bones 38 to 41). The clips fold the hand's back in when the trooper staggers.

The mount's own:

- It stops bullets and blasts from the front and nothing else. It flashes red when the weak point is hit (what sets the red off in the game isn't known), dissolves over a third of a second when it breaks, and the trooper staggers.
- The trooper's ordinary shield (60 or 80) is separate and is used up after the sheet, or by hits that get past it.

Not drawn: `80A96616`, a faint flare round the front of the trooper. Material copies `80A9661A` and `80A96629` only bend the picture behind.
