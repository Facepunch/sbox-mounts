# Particle effects

Drawn so far: the robots' jets, and guns' rounds in flight with the Disinjector's gel (last section). Code for the jets: `Code/Formats/TigerEmitter.cs` (reader), `Code/Resources/JetCatalog.cs` (which robot has what), `Code/Game/EnemyJets.cs` (drawing), `Assets/shaders/marathon_jet.shader`.

## From body to particle

1. A part of the body (class `8080BADB`) names mounting points (array of `8080A87C`, name hashes) and effects. Each effect tag has the number of its point 32 bytes after it.
2. The effect is a **system** (`808081E8`): an emitter at +0x00 and a material at +0x14.
3. The **emitter** (`808081EF`) is a program. The material's vertex shader makes a quad from the numbers it writes.

## Emitters

- The second array of `80800009` is the program, the second of `80800090` its constants. The first `80800090` holds the emission settings (not decoded; not needed for the jets).
- +0x130 is the longest a particle lives, in seconds.
- The program's parts are given by length: u16 at +0x78 (start), +0x7A (the emitter, once a frame), +0x7C (birth), +0x7E (place and direction), u32 at +0x80 (each frame of a particle's life). A short tail that clears registers follows.
- An emitter with no birth part keeps one particle going. Otherwise the emitter part writes particles per second to the `.w` of a scratch register.
- Particles start at the mounting point, along its **X**.

Instructions are those of materials (`Code/Formats/DxilMaterial.cs`), plus:

| Code | Does |
|---|---|
| `33` | turns a vector about an axis (xyz) by w turns |
| `4C`/`4D` kind, number, part | reads / writes a register. Kinds: 0 life (z = lifetime), **1 vertex shader input of that number**, 2 scratch, 5 emitter. Parts: 0 all, 1 xyz, 2 xy, 3 zw, 4-7 x y z w |
| `4B` | 0 |
| `51` n | time |
| `56` hash (4 bytes, high first) | a named value of the body, such as `jet_thrust_center` |
| `4E`, `59`, `5F` | the volume to be born in (ignored) |

`2E` triangle, `2F` jitter and `30` wander are noises made of sines; the formulas are from Destiny's effects and weren't found in Marathon's files.

## The jets

Each nozzle has a **ring** (one particle, `80A62D34` and its like) and a **flame** (20 a second, each 0.08 to 0.13 s long).

| Robot | Nozzles |
|---|---|
| Grenadier, assault trooper | back centre, back left, back right, both feet |
| Ghost, warden | back centre, both feet |
| Scout | back centre, left, right |
| Recruit | back centre |

Mounting points: `vfx_jetpack_center` `1C336A14`, `_l` `455894C1`, `_r` `455894DF`, `vfx_l_foot` `10C45F89`, `vfx_r_foot` `841E0D3F`.

**When they burn.** The robots' clips carry the thrust as named curves (see `animation-format.md`): `anim_jet_thrust` (back centre), `anim_jet_thrust_boost` (all on the back), `anim_jet_boot_thrust` (feet). Behaviour `80A96349` turns them into `jet_thrust_center`, `_left`, `_right`, `_boot_left` and `_boot_right`, 0 to 2, and favours the side it moves away from.

- Dodges, the trooper's shield bash and some staggers burn them.
- The plain falling clip holds them at 0. `80A62F54` (in the air) holds body and feet at 0.5 and `80A62ED3` (landing) fades them out.

**Choices of the mount, not found in the game:**
- Robots with jets use those two clips whenever they are off the ground.
- `velocity_jet_thrust_active` makes all jets burn by speed (full at 3 m/s). What sets it isn't known, so it is off.
- The side value (`C157A8B9`) is taken to be sideways movement.
- Brightness is the game's number, unscaled; the two engines' exposure may differ.

**Not drawn:** the light each jet throws (`80A9632E`, `80A62D55`, class `80808557`).

## Rounds and gel

Code: `Code/Game/GlowDrawing.cs`, `Code/Game/GunRound.cs`, `Assets/shaders/marathon_gel.shader`.

Colours are constants in the game's pixel shaders:

| What | Material | Colour |
|---|---|---|
| grenade, its trail | `80AA7242` | 0.328, 1, 0.076 |
| burst's flash (0.15 s) | `80AB44F4` | the same |
| burst's gel (0.8 s) | `80AB44FD` | the same |
| beam | `80AA6AF2`, `80AA6B04` | 1.913, 6, 0.605 |
| volt bolts (V11, V22, V75) | `80AA30EE` | 0, 0.351, 1 |
| V66 bolt | `80AA3014` | 0, 1, 0.556 |
| bullets | `80AA26A0` | 0.905, 0.130, 0.001 |

Textures: trail `80AAF23F`, beam `80AAEADA`, strands `80A5D0A0`, what bends them `80AAF269` and `80A69A28`, gel cells `80A5CE9C`.

**The mount's own:** the shapes are put together from those textures, not run from the game's emitters, many of which are drawn by compute shaders the mount can't run. How fast the beam's strands run, how many blobs a burst has, and sizes the emitters don't give are chosen too. Muzzle flashes are s&box's.

Sounds: beam start `80A6B8E5`, loop `80A6B8D5`, end `80A6B937`; grenade `80A6B881`, bounce `80A6BA0E`, burst `80A6BCDC`. Which is which was read from the objects they hang on.

## Hits and deaths

Code: `Code/Game/HitBurst.cs`, drawn by `GlowDrawing` with kinds 4 (light) and 5 (wet) of `marathon_gel.shader`.

| Who | Hit | Death |
|---|---|---|
| UESC robots | star flash, sparks | flash, sparks, squares and the letters UESC |
| any shield | grid of dots, squares; larger when it breaks | |
| runners | blue splashes | more of them |
| ticks, husks and other anomalies | orange gel | more of it |

- **From the game:** the pictures. Star `80AAF239`, rays `80AAF22F`, bloom `80A5DD9A`, ring `80AAF231`, square `80A5CF64`, dots `80A5CF62`, letters `80A5CFE4`, splashes `80A5CEDB`, `80A5C209`, `80A5CE86`, heat colours `80AAF268`. The pale blue comes from the robots' emitters (`80A63599`, `80A635A2`), the orange from the tick's material `80AB0CAE`.
- **The mount's own:** how it all moves, how many there are, and the blue of the runners' blood. The game moves its particles on the graphics card, in shaders the mount can't run, and no colour for runners was found.
- **Where the game keeps its own:** impact table `8080AF59` per enemy (`80A62C96` recruit, `80A96F53` tick, `80AB106D` husk); recruit's death `80A63517` and `80A63AC7`; tick's burst `80A96F47`.
- Nothing is drawn beyond 120 m, and at most 24 bursts at once.

## Depth in a pass shader

For fading where light meets something solid, `DepthChainDownsample` holds the scene's depth: reversed (distance is one over it), in the viewport's own range (subtract `g_flViewportMinZ`), 0 for open sky. In these shaders `SV_Position.w` is **one over** the distance. Treating it as the distance makes light vanish in front of anything solid.
