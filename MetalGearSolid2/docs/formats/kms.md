# KMS (texture binding only)

Source: inspection of the user's install. Each `assets/kms/us/_win/<name>.cmdl` has `assets/kms/us/<name>.kms` (original model data). Only the texture hashes are read. Little-endian.

| Offset | Type | Meaning |
|---|---|---|
| 0x00 | u32 | magic `0x00C81371`, or `0x00B253A3` in 245 files (many named `_mt`); the tables below are laid out the same |
| 0x04 | u32 | primary object count |
| 0x08 | u32 | total object count including attachments |
| 0x1C | 6×f32 | bounds, relative to the origin below |
| 0x34 | 3×f32 | origin: where the model's stored (0,0,0) sits in its stage. Non-zero for re-centred models: every level piece, plus wide props such as `w00b_floor` |
| 0x40 | 0x50 × objects | object records |

Object record: `+0x04 u32 meshCount`, `+0x08 6×f32 bbox`, `+0x20 3×f32 offset from the parent`, `+0x2C u32 parent (0xFFFFFFFF = none)`, `+0x30 u32 absolute offset of its mesh table`.

Objects are bones. A mesh's vertices (and its .cmdl group's) are stored relative to its object; the rest pose puts
each at the sum of the offsets up its parent chain. There are no rotations. The soldier `gbs_def` has 21 bones (hips
at the root, 1125 mm above the soles, head bone 12 on neck 11) and stands 1.84 m. 527 models have non-zero offsets,
24 of them Tanker props (chains, railings, the searchlight `w00b_slt0`, the galley door).
Mesh record (0x60 each): `+0x08 u32 texture hash` (0 = untextured).

Mesh record `+0x04 u32` is the mesh's vertex count: always at least the distinct vertices its CMDL group's triangles use, sometimes more (`w04c1_brk_lit`: 48 for 36).

Meshes in object order, then mesh order, match the CMDL groups 1:1. Mesh-less objects usually have no group. Across every .cmdl/.kms pair (3,914):
- 3,591 have no mesh-less objects and match exactly.
- 151 match once mesh-less objects are skipped, and every mesh's vertex count covers its group's (e.g. `w04c1_moni_off`, `w02a_chain_stage_d12t`, `w04b_demo_screen`).
- 13 match only if each mesh-less object takes one group, a 4-vertex quad that is not drawn. That fits the vertex counts in 5 (e.g. `w00b_slt0`, whose quads come last). The other 8, all from other chapters (`vr2_tgt_*`, `car_*`), fit neither reading.
- 159 fit neither (mostly characters).

The loader tries direct links and vertex counts against the primary objects first. If any links remain unresolved, it checks the complete table. Of 3,914 KMS files inspected, 172 have extra objects. In `org_def_sh_mt_stage_w00b`, the two extra objects supply 6 and 15 meshes, bringing the count from 179 to 200. Both the texture and rest pose use the extended table when all links resolve.

## Hash → file
Every `<locale>/stage/<id>/bp_assets.txt` line is `textures/flatlist/<name>.ctxr,<stage cache path>,<locale>/stage/<id>/cache/<dir>/<hash8>.ctxr`. `<hash8>` (hex) maps to `<name>`, which exists in `textures/flatlist/{ovr_stm/_win,_win}/`.
