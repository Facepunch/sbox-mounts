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

The mount uses routes only for facing (`StageProps.SoldierYaw`): within 3 m of his route, a soldier at a waiting
point faces its stored facing, at a point he walks through faces the next point (points under 10 cm apart are
turns on the spot, and the last point leads to the first), and further out faces the route's nearest point.
Beyond 3 m, or with no route, he faces his widest clear view as before. Soldiers don't walk the routes.

## In the mount

A soldier whose route passes within 3 m of his start walks it ([Patrol](../../Code/Formats/Patrol.cs)):
- He walks to the nearest point, then from point to point, looping.
- At a point with a wait, he stands for that long, facing the point's direction.
- A wait of 65535 ends his patrol there.
- The point's action code is not used.

12 of the 31 placed soldiers patrol.
