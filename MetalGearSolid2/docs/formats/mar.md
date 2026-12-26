# .mar — motion archives

`assets/mar/<locale>/<name>.mar`: a character's motions. The Tanker soldier's are in `gbs.mar` (380 motions, 21 joints, matching `gbs_def`'s skeleton). Little-endian.

The layout below was confirmed against the install. Jayveer's MGS Master Collection Noesis plugin (https://github.com/Jayveer/MGS-Master-Collection-Noesis) independently describes the same layout. That repository has no license; no code from it is used here.

## Archive header

| Offset | Type | Meaning |
|---|---|---|
| 0x00 | char[4] | `MARa` |
| 0x04 | u32 | joint count (21 for `gbs`) |
| 0x08 | u32 | motion count |
| 0x0C | u32 | where the motion data starts |
| 0x10 | 16 bytes × count | per motion: u32 offset (from the data start), u32 0, u32 size, u32 0 |

## Motion header

| Offset | Type | Meaning |
|---|---|---|
| 0x00 | u32 | name: a 16-bit hash (not found for common words; see below) |
| 0x04 | u32 | flags (unknown) |
| 0x08 | u32 | unknown |
| 0x0C | u32 | length in frames (30 a second) |
| 0x10 | u32 | offset of the track data, from the motion's start |
| 0x18 | u32 | size of the track data |
| 0x1C | u32 | joint count |
| 0x20 | u32 | end of the last joint's track (16-bit words) |
| 0x24–0x2C | u32 × 3 | other track offsets (unused here) |
| 0x30 | u32 × joints | where each joint's rotation track starts (16-bit words into the track data) |

## Tracks

Tracks are bit streams read least-significant bit first. Each key is 104 bits, and a track runs until its key frame reaches the motion's length.

- **Root position** (track data words 0 up to joint 0's start):
  - A first key at frame 0: x, y, z as half floats, each × 128 to give mm.
  - Then repeated: an 8-bit frame step, x, y, z as above, and 48 bits not used here.
  - The stand holds the hips at 1035 mm.
- **Joint rotation** (one track per joint), repeated:
  - an 8-bit frame step;
  - x, y, z, w, each a signed 12-bit value / 2047, which gives a unit quaternion relative to the parent joint;
  - 48 bits not used here.
- A joint's world rotation is its parent's × its own; its position is the parent's position plus the rest offset (from the `.kms`), turned by the parent's rotation.

## Motions the mount uses

The names are hashes that no common word matches, so these were identified by watching them:

| Hash | Frames | What it is |
|---|---|---|
| `d66b` | 70 | standing at the ready, rifle forward (motion 0) |
| `f041` | 95 | walking: 2.7 m per cycle, about 0.85 m/s |
| `a600` | 32 | running: 2.8 m per cycle |

The mount plays them in place: the root's steady forward travel is removed, and the patrol moves the soldier instead.

## Gear

The rifle (`aks`), backpack (`gbs_bp`), sling (`gbs_sling`) and holster (`gbs_hlst`) have no skeleton of their own, and no file says which bone carries them. The game's code does that.

[SoldierRig](../../Code/Formats/SoldierRig.cs) binds each to one bone, chosen by eye in the stand and the walk:

| Part | Bone |
|---|---|
| rifle | right hand (6) |
| backpack, sling | chest (2) |
| holster | right thigh (13) |
| eyes | head (12) |

With these bones, the rifle lies in both hands, pointing forward.
