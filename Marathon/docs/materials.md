# Materials

The game compiles each material's colours into its pixel shader, so the texture list alone doesn't say what a surface looks like. The mount runs the game's own shader over a square of texture and stores the result ("baking"). The code is `MaterialBake.cs`, with the shader reader and runner in `Code/Formats/Dxil*.cs`.

## The material tag

| Offset | Holds |
|---|---|
| `0x30` | blend state, one byte (below) |
| `0x278` | pixel shader (DXIL) |
| `0x298` | a small stack program that fills in constants while the game runs |
| `0x2A8` | that program's own constants |
| `0x2B8` | the pixel stage's textures and samplers |
| `0x340`, `0x98` | the same for the compute stage, and for the vertex stage (about 1.7 % have one) |
| `0x2C8` | the shader's constant buffer 0 |
| `0x2E4` | a tag holding constant buffer 0 instead, when nothing in it ever changes (9 of 6,001 materials) |

The shader writes three targets: colour; normal, whose length is the smoothness; and metalness (red) with light or occlusion (green, split at a half).

## What baking makes

- Most materials turn out to be one of the game's textures with a tint, or a plain colour. Only the rest get pictures of their own.
- Results are cached on disk. A new material costs 0.3 to 1 s, once.
- **Raise `Version` in `MaterialBake.cs` whenever the result changes**, or old results stay in use.
- Three materials (`80ADE9FA`, `80AD2EF4`, `80B28729`) have loops in their shaders, which the runner can't do. `MaterialBuilder.cs` builds those from their textures.

- Guns and people keep the game's full-size surface texture: metalness from its red, smoothness from its alpha, each with the scale and offset that match the baked result (`FitSurface`). The colour texture's alpha is their baked shadow.

## Guns that look plain

- 32 gun models are untextured stand-ins, meant to be dyed while the game runs. They are `null` in `WeaponCatalog.cs`.
- Material `80AB6A6F` is the plain white square where a sticker would go. It isn't drawn.
- The vertex stage has a texture table of its own. Taking it for the pixel stage's turns parts black, such as the Disinjector's tank.

## Blend states

| Byte at `0x30` | Used by | Meaning |
|---|---|---|
| `9A`, `9B` | about 300 of 690 markings, on guns, props and robots | the values are already multiplied by the opacity, and alpha is how much of the **background stays**, for each target on its own |
| `88` | glass and light | already multiplied by the opacity; alpha is the opacity |
| `CC` | 9 markings | not understood, left as it is |

Taking `9A`'s alpha for opacity turns a layer of scratches into a solid black panel.

## Paints and looks

- **Paints:** one material can hold 16, in two rows of 8. The whole part of texture coordinate U picks the column, and V above 1 the second row; the palette starts at register 16.
- **Looks:** a model part with material `FFFFFFFF` takes it from its owner. Array `80808681` = `{u32 count, u32 start, u32}` per look, array `80800014` = the material tags.

## Values from the running game

The stack program's operation `0x63` + u32 reads a named value. The mount sets these; all others are 0.

| Name | Means | Set to |
|---|---|---|
| `B72D3B7A` | power: lamps and faces | 1 |
| `6EE59C31` | a robot's mood, see `enemies.md` | by mood |
| `AB1B151B` | how far something made of light has formed | 1 |

Glass and light also need the frame's buffers: buffer 13 register 1 is the exposure (1), buffer 3 register 15 fades things near the camera (0, 1).

## Traps

- **Materials made in code get emptied** (black and red squares) when nothing managed refers to them, even while a model is drawn with them. `MarathonMount.Holding` makes each model hold on to its own.
- **Render stages:** 0 solid, 2 markings, 8 glass, 10 distortion (skipped). Markings are lifted 0.04 units so they don't flicker.
- **Format 29** isn't supported by s&box's DDS loader; the header says 28 instead.
