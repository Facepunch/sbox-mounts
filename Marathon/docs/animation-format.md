# Skeletons, skins and animation clips

Array layout, hashes and package basics are in `packages-and-loading.md`. Units are metres, Z up.

## Skeletons

They live in gear parts (`8080BADB`), next to the meshes they drive. `Code/Formats/TigerSkeleton.cs` reads them.

- **Bones:** array of class `8080AF42`, 16 bytes each: `u32 name hash (FNV-1), i32 parent, i32 first child, i32 next sibling` (-1 = none). Many names are guessable: `b_handle`, `b_magazine`, `b_trigger`, `b_bolt`, `b_slide`.
- **Rest pose:** two arrays of class `8080BF47`, 32 bytes each: `quaternion xyzw, translation xyz, scale`. The first is in model space, the second is its inverse.
- **Sizes:** guns 4-21 bones; the runner 81 (shared part `80AA6FF0`); first-person rigs 82-91, which are the runner's 81 plus the weapon root (bone 81, under the hand, bone 25) and weapon bones; combatants 46-126.

## Skin weights

Position w (s16 at vb0 +6) says how a vertex is skinned:
- 0 to 2047: one bone, index = w.
- 2048 to 4095: two bones; skin entry `(w - 2048) * 8 + v % 8`.
- Negative: four bones; skin entries `(-w - 2048) * 8 + (v % 4) * 2` and the next one.

A skin entry is 4 bytes: bone 0, bone 1, weight 0, weight 1 (out of 255). The stream is the mesh's fifth buffer (+0x18). Bone numbers are the skeleton's own.

There is no separate first-person arms model. The hands are cut from a full runner body (`80AB7E8C`).

## Clips (class `8080AE01`)

About 3,400; 3,139 of them in `w64_sr_sandbox_anims`. `Code/Formats/TigerClip.cs` is the reference reader. Frames are 1/30 s.

| Offset | Holds |
|---|---|
| 0x10 | pointer to the constant block (class `8080B13B`, always at 0x198) |
| 0x18 | pointer to the animated block: `8080B13B` quantized, `8080B13E` raw or `8080B13F` spline |
| 0x20 | pointer to the named curves, `8080B14A` (below) |
| 0x28 | pointer to the first named curve's own block, `8080B146` (not read) |
| 0x90 | the curves' names, u32 hashes |
| 0x60 | sometimes a second `8080B13E`, probably root motion |
| 0xA8, 0xB8, 0xC8 | u16 lists: slots with a constant scale, rotation, translation |
| 0xD8, 0xE8, 0xF8 | u16 lists: slots with an animated scale, rotation, translation |
| 0x120 | name hash (FNV-1), for example `fp_rifle_jump`, `smg_light_01_reload_empty` |
| 0x140 | u16 frame count, u16 slot count |
| 0x170 | **the rigs the clip was made on:** array `8080AE7F` of `{u32 rig name hash, u16 slot count, u16 first slot}` |

Every block stores its scale tracks first, then rotations, then translations. Scales matter: a clip hides a part (a spent magazine) by scaling it to nothing.

Constant block (`B13B` at 0x198):
- `u16 ?, u16 nScale, u16 nConstRot, u16 nConstTrans`.
- Scale range at 0x1AC and minimum at 0x1B0. Translation `range xyz` at 0x1B4 and `min xyz` at 0x1C0.
- u16 data array at 0x1D0: scales, then quaternions xyzw (`u16 / 32767.5 - 1`), then translations (`min + u16 / 65535 × range`).

Animated block `b`: `u16 ?, u16 nScale, u16 nRot, u16 nTrans`, in three layouts. Data is track-major (all frames of one track, then the next).
- **`B13B`** (quantized): frames at +0x10, scale range/min at +0x14/+0x18, translation range/min at +0x1C/+0x28, u16 array at +0x38, mapped like the constant block.
- **`B13E`** (raw): frames at +0x10, u16 array at +0x18, float ranges at +0x28 and minimums at +0x38 (one per scale track, then three per translation track).
  Rotations are **smallest-three** quaternions in three u16: the top bits of the first two words name the dropped component (0 x, 1 y, 2 z, 3 w), which is the largest and positive; the low 15 bits of each word are the others in order, over ±1/√2.
- **`B13F`** (spline): arrays at +0x10 raw u16, +0x20 keys u16, +0x30 gap lengths u8, +0x40 tangents u8, +0x50 ranges f32, +0x60 minimums f32, +0x70 one u16 offset per track.
  - An offset points into the keys; with its top bit set it points into the raw array at `0xFFFF - offset` (one value per frame).
  - A key block is `{gap start (the word just before the offset), tangent start, gap count k, (k + 1) keys}`. Gaps are the frame counts between keys.
  - Rotation keys are signed w, x, y over 32767; z is what is left, negative when x's lowest bit is set. Other keys are `min + u16 / 32767 × range`.
  - Each segment is a cubic Hermite curve. Its end tangents are the straight line plus a correction from one byte per channel (high nibble start, low nibble end, 7 = none).

`Code/Formats/TigerClip.cs` is the reference implementation.

### Slots and bones

A clip drives numbered slots. What a slot means depends on the rig at 0x170:

- **Rig `60E17151`** (one slot) followed by a second rig: the slots are the gun skeleton's bones, in its order.
- **Any other rig:** the bones are in that rig's own order. The rig is a tag of its own, right after the gun's skeleton, with its name hash at 0x290. The table at 0x218 gives the slot of each bone; the table at 0x228 is its inverse. `Code/Formats/GunRigOrder.cs` lists those that guns use.
- **A clip on two rigs** (Misriah, Biotoxic): the first rig's slots hold changes, the second rig's a whole placement (`TigerClip.IsWhole`).

**Every gun has two sets of part clips.** One goes with the runner's body seen from outside, the other with the first-person arms. Use the second: with the first, magazines miss the hand and the timing is off. The first-person clips have the same number of frames as the arm clips. Rigs starting with `60E17151` are always the outside set; some other rigs hold both sets.

One gun can use both kinds: the CE's shot is in skeleton order and its reloads are not. Reading the second kind in skeleton order puts the magazine's movement on the trigger or safety, which is what made parts fly about during reloads.

To find a rig tag, search all tags for its hash and skip the clips.

### Whole poses and changes

Nothing found marks which kind a clip is.

- **Gun clips** hold either whole local transforms or changes from the rest pose (rotation = rest × clip; translation = rest + the clip's, turned by the rest rotation). `TigerClip.IsAbsolute` compares the first frame with the rest pose and with zero.
- **Arm clips** whose slot 5 (a shoulder) sits near zero are **changes**, meant to be laid over another pose: positions add along the camera's axes, rotations multiply on the right. Jump, soft landing, walk and crouch are like this. Played as whole poses they put the arms in the player's face.

### Named curves

Values other than bones, such as how hard a jet burns. The first name (`2930A79C`, in nearly every clip) has its own block; the rest are in the `8080B14A` block, in order: u16 count at +2, frames at +0x0C, then arrays at +0x10 (a u16 each: `0x4000 + n` = the nth moving curve, `0x8000 + n` = fixed), +0x20 (u16 per frame for each moving one), +0x40 (scales) and +0x50 (offsets). Value = offset + scale x u16 / 65535; a fixed one is its offset.

### Hands held to the gun

Class `8080AD61`, 64 bytes each: +2 the wrist's slot (9 left, 10 right), +18 the slot it is held to (3 = the gun), +20 the marker's name hash. A curve block `8080B14A` holds the weights. The block `8080B13E` after it holds each hand's animated offset (scale, rotation, position). The wrist is marker x offset.

Markers: `82E952D3` fp_support (left), `9697BFD2` fp_grip (right). Some guns have another for the left hand on the magazine.

### Cues

A clip marks the frames its sounds play on: class `8080AE32`, a u16 frame and a cue id at +0x0C. See `audio-format.md`.

## First-person clips

Clips are referenced by 64-bit hash. Player graphs (class `80803BE9`) name them `fp_{set}_{action}`:

- `80A6D5ED`, long guns: rifle, smg, battery_smg, battery_ar, dmr, dmr_heavy, battery_dmr, burst_heavy, sniper, sniper_bolt, battery_sniper, lmg, hmg, railgun, shotgun_pump, shotgun_break, shotgun_fusion, thrower_fusion_01
- `80AA6075`, pistols: pistol, pistol_light_02, battery_pistol, magnum, revolver, pistol_pea_shooter

The table is `Code/Resources/GunRecords.cs`; the shared movement clips are in `Code/Game/ViewModelAnimator.cs`.

Their slots belong to a first-person animation skeleton, not to the rig:

| Slot | Drives |
|---|---|
| 0, 1 | root; camera (rig bone 3) |
| 2, 5-8 | spine top; left clavicle and upper arm, right clavicle and upper arm |
| **3** | **the gun**, relative to the camera, barrel +X, up +Z, in the gun mesh's own axes |
| 4 | left hand, relative to the camera |
| 9, 10 | left and right wrists, relative to their hands; elbows are solved |
| 11-44 | fingers |
| 45 and up | the other rig bones in rig order (1, 2, 4-11, 14, 17, 19-21, 26-44, 46, 52, 81-90) |

- **Shared clips.** One aiming idle (`80A76A21`) serves every long gun. The hands are moved by how the gun's own hold differs from the shared one.
- **Sight height is per gun.** No offset for it was found, so the mount measures it on the real sight: the middle of the lens, or the lowest gap in iron sights (`Code/Game/GunSights.cs`).
- **Scopes of 2.5x and up** (Longshot, Outland, V99, Zeus, Ares) have a solid plate behind the lens. The gun is raised, then replaced by a zoomed view.
- **Zeus** has a single gun reload clip, so both of its reloads use the arm clip that matches it.
- **V85** plays no part clip when it fires. The likely one, `80A767F6`, has the cell 61 cm off the gun from its first frame.

Named clips not used yet: `fp_rifle_look` 80A76B76, `ads_sway` 80A76A8A, `idle_heavy_breathing` 80A76AB1, `sprint_loop_additive` 80A76A42 (pistols 80A768CF), `sprint_loop_airborne` 80A76B86 / 80A7681C, `sprint_crouch_slide` 80A76AEE / 80A7686D.

## Guns: mounting points and attachments

- **Mounting points:** array of class `80809F82`, 48 bytes each: quaternion, position, 1, 0, parent bone, name hash, id; relative to the parent bone (`Code/Formats/GunMarkers.cs`).
- **Attachments:** barrel, magazine, sight and so on are separate models on those points.
- **Gun meshes are in `b_handle` space,** so the mesh origin is the grip and needs no offset.
- **Machine-gun belts** are 11 bones of skeleton `80AA2048` (7, 10 and 12-20), moved by the guns' clips.

## For the combatants

- Their skeletons are in the `sr_combatants` and `sr_sandbox` packages. Two gun rigs (`677F9FCB`, `FE7C044E`) have copies in `w64_sr_combatants_014b`.
- `80A6D5F7` (class `808039DB`) lists 497 player clips in 80-byte entries, plus 30 named states whose names aren't known. A combatant's list should have the same class.
- Check the rig at 0x170 first: body clips may need the same reordering as the guns.
