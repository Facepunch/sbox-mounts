# .lt2 — stage lights

`assets/lt2/<locale>/<stage>.lt2`, named in the stage's `manifest.txt`. Little-endian. MGS2 space (mm, Y-up), world coordinates like props.

## Header (0x20 bytes)

| Offset | Type | Meaning |
|---|---|---|
| 0x00 | f32 × 3 | directional light: the way it travels (unit vector; Y is negative on every Tanker stage) |
| 0x0C | f32 | luminance of the colour at 0x10: (0.30 R + 0.59 G + 0.11 B) / 255 |
| 0x10 | u8 × 4 | directional light colour (RGB, 0) |
| 0x14 | u8 × 4 | ambient colour (RGB, 0) |
| 0x18 | u32 | zone count |
| 0x1C | u32 | unknown |

## Zones (0x30 bytes each, from 0x20)

| Offset | Type | Meaning |
|---|---|---|
| 0 | f32 × 4 | box max (x, y, z, 0) |
| 16 | f32 × 4 | box min |
| 32 | u32 | entry count |
| 36 | u32 | entry type: 1 point lights, 2 spot lights, 16 colourless boxes (64 bytes each; unknown), 4 rare, unknown |
| 40 | u32 | offset of the entries |
| 44 | i32 | 0, or −1 on a few zones (unknown) |

Each zone lists the lights that reach its box, so most lights appear in several zones. The reader keeps one of each.

## Point light (32 bytes)

| Offset | Type | Meaning |
|---|---|---|
| 0 | f32 × 3 | position |
| 12 | f32 | luminance of the colour, as in the header |
| 16 | u8 × 4 | colour (RGB, 0) |
| 20 | f32 | inner radius: full strength inside it |
| 24 | f32 | outer radius: no light beyond it |
| 28 | u32 | flags: 0x100, 0x200, 0x300, 0x400, 0x600, 0x700 seen (unknown) |

## Spot light (80 bytes)

| Offset | Type | Meaning |
|---|---|---|
| 0 | f32 × 4 | box max |
| 16 | f32 × 4 | box min |
| 32 | f32 × 3 | position |
| 44 | f32 | luminance of the colour |
| 48 | f32 × 3 | direction (unit vector) |
| 60 | f32 | range |
| 64 | u8 × 4 | colour |
| 68 | f32 | cosine of the inner half-angle |
| 72 | f32 | cosine of the outer half-angle |
| 76 | u32 | flags |

## In the mount

[LightPlan](../../Code/Formats/LightPlan.cs) turns these into s&box lights. Maps get only the point and spot lights, without the 0x100 ones (`LevelLights`), over a white fill; the ambient and sun are read but not used (see install.md).
- 128 in a colour channel is full strength, as on the PS2.
- Radii are converted to inches.
- No light casts shadows.

Tests check that 95% or more of each stage's lights reach its level geometry. Of about 1,500 lights, 7 sit a few metres beyond it, probably lighting the next room.
