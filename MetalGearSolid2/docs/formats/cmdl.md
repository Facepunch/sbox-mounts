# CMDL (MGS2 Master Collection, `assets/kms/us/_win`)

Source: inspection of the user's install; layout validated by script over all 375 Tanker-tagged models (0 mismatches).

## Header
| Offset | Type | Meaning |
|---|---|---|
| 0x00 | char[4] | `MODL` |
| 0x04 | u32 BE | 1 (version) |
| 0x08 | u32 BE | end of last vertex chunk, relative to 0x0C |
| 0x0C | u32 LE | chunk count N (3 or 4; TEX1 seen in 3 files) |
| 0x10 | 0x20 × N | chunk records |

**All chunk offsets are relative to 0x0C.**

## Chunk record (0x20 bytes, little-endian)
`char[4] fourcc (stored reversed: "0SOP" = POS0)`, `u16 type`, `u16 2`, `u32 offset`, `u32 0`, `u32 size`, 12 bytes zero.

| FourCC | type | Per-vertex element |
|---|---|---|
| POS0 | 2 | 4 × f32 LE (x, y, z, 1.0) — 16 bytes |
| NRM0 | 9 | (0x00000000 = no normal; 32 such vertices across `w01d0`, `w01d0_kit`, `w02a1`) |
| NRM0 | 9 | u32 LE packed: x = signed 11 bits [0..10], y = signed 11 bits [11..21], z = signed 10 bits [22..31]; divide by 1023/1023/511 |
| TEX0/TEX1 | 5 | 2 × f16 LE (u, v) |
| OIDX | 10 | u32 LE original vertex index (not needed for drawing) |

Vertex count = POS0.size / 16; all other chunks have size = count × 4. TEX0 is missing on some (untextured/shadow) models.

## After the last chunk (big-endian)
- `u32 indexCount`, then `indexCount × u32` triangle-list indices.
- `u32 0`, `u32 groupCount`, then `groupCount` × **67-byte** group records (unaligned):

| +Offset | Type | Meaning |
|---|---|---|
| 0 | 6 × f32 BE | group bbox min xyz, max xyz |
| 24 | u16 BE | 0xFFFF in every Tanker model (not the texture link) |
| 26 | u8 | 0 |
| 27 | u32 BE | first vertex |
| 31 | u32 BE | vertex count |
| 35 | u32 BE | first index |
| 39 | u32 BE | index count |
| 43 | 4 bytes | 0 |
| 47 | 8 × u8 | 0x80 in every Tanker group (17,510 groups in 233 models): two RGBA colours at full strength, so no tint to apply |
| 55 | 4 bytes | 0 |
| 59 | u32 BE | the .kms object (bone) the group belongs to |
| 63 | u32 BE | which of that object's meshes it is (its texture slot) |

The mount links each group to its .kms mesh through the last two fields (`ModelLoader.AlignEntries`). On the 232
Tanker models whose groups also line up with the .kms by vertex count, the links give the same textures. Some links point beyond the primary count. The loader retains the matched hidden quads for `w00b_slt0`. For `org_sgl`, objects 21 and 22 in the full KMS table supply the remaining 11 groups.

Indices are relative to the whole vertex buffer (group 1 indices ≥ group 0's vertex count).

## Units, axes and winding
- Millimetres, **Y up**. Mapping to s&box: `(x, −z, y) / 25.4`, a pure rotation (a quarter turn about X).
- Y up is settled by the stage scripts (see gcx.md), with every placed prop sitting on a level surface:
  - The w04a hold floors are at y = −17000, where the crates, doors and pillar-shadow overlays sit. The overlays are
    6–10 mm on the +y side. The catwalk and its doors are at −9000 and the ceiling at 0.
  - Prop models rise from y = 0 to +height. Doors fill their 2500 mm frames from the floor up.
  - The searchlight heads (`w00_sl3x`) sit at the top of their poles, 18.8 m up, above a deck at 12 m.
- Stored faces are turned away from the visible side. The hold floor's normals and `cross(b−a, c−a)` both point
  −y, out of the room. So the mount reverses each triangle and negates the normals (`MeshFixups.RenderIndices`,
  `Units.NormalToSbox`). Checked in the editor: `w04_box` comes out as a closed, lit crate on the hold floor, and
  rooms render from inside.
- Superseded: until 2026-12-19 the mapping was `(x, z, −y)`, read as Y down. That put the levels upside down with
  outward faces, which looked self-consistent. A player test stood on a surface 12 m below the real deck, and
  `w04_box` looked like an open bin. The face-direction statistics (floors face up about 5:1) come out the same under
  both readings, so they could not tell the two apart.
- Big models (level pieces, long rails) are stored re-centred on a point kept in their .kms (see kms.md).
- Textures are dark by authoring (mean RGB about 64/255 across Tanker textures), so models look dim under the
  default scene's black ambient. Alpha uses the PS2 range: 277 of 300 sampled textures top out at 128, so 128 means
  opaque. `BgraToRgba` doubles it. Textures with any pixel under half alpha are cut out, unless over 10% of pixels are in-between (17-239), then alpha-blended: of the 154 see-through Tanker textures, the `_msk` ones are 0-5% in-between and the `_alp` overlays 11-100%. Both checked in the editor: `w04c1_wall_brk1` shows a jagged cut-out edge, `w00_fog` a smooth fade.

## Rendering stage materials

The combined Tanker stages have 457 to 1,594 groups before adding back faces. A single s&box mesh with a submesh per group produced incorrect surfaces in the editor. In w01e the same green panels appeared across the control room walls, windows and floor. Each material now has its own mesh and a compact local vertex index. The collision mesh still uses the original shared indices. On w01e the 457 source groups use 119 distinct material keys.
