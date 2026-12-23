# Reticles

## Sight reticles

Part of the sight's own model, in render stage 18: a flat shape in metres with zero on the line of sight. Red dots, the Stryder's chevron and the Ares cross are triangles coloured from a shared atlas. The scopes' is one quad whose pixel shader draws two rings. The vertex shader holds it at a fixed distance from the eye; that distance comes in at runtime and is **not in the files**, so the mount uses 0.1 m (`Code/Game/SightReticle.cs`).

## Hip-fire reticles

UI, in `w64_ui_pvp_014a`: texture, then image (`80805350`), widget (`80805115`), screen (`8080524F`). Sizes are fractions of screen height: 0.00185185 is 2/1080. `MarathonWeapon.DrawCrosshair` draws them.

**Weapon type to screen:** tag `80A94226` (class `808050AF`), array `80802BF7` at 0x5F18, entries `{FNV-1 name, screen tag}`:

| Weapon types | Screen |
|---|---|
| auto_rifle, pistol, submachinegun, light_machinegun, marksman_rifle, burst_rifle, and the `_battery` kinds | 80A9404B |
| shotgun / shotgun_battery | 80A9404D / 80A9407A |
| sniper_rifle | 80A9404F |
| battle_rifle | 80A940A3 |
| railgun / thrower | 80A940A7 / 80A940A9 |
| melee | 80A94051 |
| unknown A4ADE412 (144×144 arcs) / D6ED19B6 | 80A94078 / 80A940A1 |

**What they draw:**

- **Dot (builder `80A94045`, every reticle):** a 2/1080 white dot over a 3/1080 black one at 25% opacity.
- **Ticks (builder `80A94049`, shape `80A94046`):** four copies, 3 wide and 13 long, on the spread. Snipers don't have them.
- **Railgun (`80A940A6`):** 7×1.3 dashes in place of the ticks.
- **Hit marker (`80A94047`):** four copies turned 45°.
- **Colours (`808051CA`):** white; (0.753, 0.996, 0.016); (1, 0, 0.369); grey 0.255 when the weapon can't fire.

The other screens only rewire a few inputs, so their shapes are the same.

## Widget graphs

A widget is a node graph. Its header is a list of `{u64 count, u64 offset}` fields, with the data at `field + 8 + offset + 16`:

- **0x08** children, each `{tag, node start | count << 16}` or an inline range; node numbers count across all of them
- **0x18** node names, **0x38** node types (16 bytes, type hash first)
- **0x58** connections (`80804FA5`, 56 bytes): source node and port, target node and port
- **Inputs:** `80804FA1` lists `{node + 1, count}`; the inputs are the `8080538B` arrays that follow, 24 bytes each, pointing into typed pools

| Pool | Holds | | Pool | Holds |
|---|---|---|---|---|
| `80804F50` | floats | | `80804F4C` | tags |
| `80804F52` | ints | | `80804F4E` | name hashes |
| `80804F49` | bools | | `80804F4F` | colours |

| Node type | Inputs |
|---|---|
| `7D1BD221` image | 600 image, 208/209 size, 205 opacity, 20C colour, 200/201 anchor, 0-3 offsets |
| `87A7707B` box | 600/601 size, 0/1 offset, 205 opacity |
| `A2D041D1` vector shape | 400 shape, 208/209 size |
| `AE7E6D99` | 208/209 size, 205 opacity, 20C colour |

**Vector shapes (`8080506C`):** a single element (`8080507B`) or N copies around the centre (`8080507C`), then channels (`80805089`: offset, scale x, scale y, rotation). Each channel has bytecode (`80800009`; 0x42 pushes a constant, 0x4A a named input), constants (`80800090`) and input names (`80800070`).

**Not known:** what the logic nodes do. The mount places the ticks on its own projected spread instead.
