# .hzx navigation files: patrol routes

`assets/hzx/<locale>/<stage>.hzx`, one per stage (the stage manifest lists it). Little-endian. Only the patrol
routes are decoded; the rest (navigation areas and zones) is not. Reader: `Code/Formats/HzxReader.cs`.

## Header

| Offset | Type | Meaning |
|---|---|---|
| 0x00 | u16 | 5 (version) |
| 0x02 | u16 | unknown count (1 on w00a, 6 on w01d, 13 on w02a) |
| 0x04 | u16 | number of routes (15 on w00a, 29 on w01d, 51 on w02a) |
| 0x06 | u16 | number of 64-byte zone records (bounding boxes) |
| 0x30 | u64 | 0x60: offset of the route table |
| 0x40 | u64 × 4 | offsets of further sections (zones and others, undecoded) |

## Routes

The route table at 0x60 holds one 16-byte entry per route: u64 point count, u64 offset of its first point. Points
are 48 bytes:

| Offset | Type | Meaning |
|---|---|---|
| 0 | f32 × 3 | position, stored **x, z, y** (mm, MGS2 space) |
| 12 | f32 × 3 | a point to look at, also x, z, y; all zero when none |
| 24 | u16 | action (0, 4, 8, 10 seen; not decoded) |
| 26 | u16 | wait, frames at 60 Hz (60, 120, 180, 300, 420); 65535 = stays until something happens; 0 = walks on |
| 28 | u16 | facing while waiting, 4096 = one turn: 0 = +z, 1024 = +x, 2048 = -z, 3072 = -x |
| 30 | ... | zeros, except a u32 at 32 on some points |

A guard turning on the spot is written as consecutive points 1 mm apart, each with its own facing and wait. The
facing convention was checked against the look-at points: on the 80 points with one, the stored facing points at it
(e.g. facing 1024, look-at due +x; facing 3500, look-at at -50 degrees).

## Soldiers and routes

A soldier's `-r` is an index into this table. 8 of the 31 placed soldiers start on, or within 0.8 m of, a point of
their route (w00a route 1 starts exactly at its soldier's `-d`), and over all soldiers their own route ranks well
above chance among the stage's routes by distance (mean rank fraction 0.18 against 0.5). Others start 2 to 15 m
away; in the game they walk to their route first. Two soldiers on w02a start far from their numbered route
but within 25 cm of another one, so for some stages the index may be relative to something not yet decoded (perhaps
the navigation area the `-d` hash names).

## In game

The mount places 31 guards on supported floors. Twelve use the assigned route within three metres of the start. The others stand watch. Each can spot a player, hear fast movement within the script's hearing radius, respond to nearby calls, fire in bursts, flinch, search, and return to duty. A lethal hit drops the guard and removes his standing collider.

[Patrol](../../Code/Formats/Patrol.cs) moves to the closest point, walks the legs in order and loops. At a stop the guard looks toward the authored target, falling back to the stored facing. A wait of 65535 holds the guard at that point. Encounters pause route time.

The exact meanings of the nonzero actions are unresolved. As a visual approximation the guard scans at 4 and 15, and raises his rifle at 2 and 8. Awareness, response times, and combat are mount behavior. The original difficulty selection and squad event interpreter remain incomplete.
