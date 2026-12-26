# CTXR (MGS2 Master Collection, `_win`)

Source: inspection of the user's install (`textures/flatlist/_win`, sample of ~15 files across sizes). Big-endian.

| Offset | Type | Meaning |
|---|---|---|
| 0x00 | char[4] | `TXTR` |
| 0x04 | u32 BE | version, always 7 |
| 0x08 | u16 BE | width (not always pow2: 600×340 seen) |
| 0x0A | u16 BE | height |
| 0x0C | u16 BE | 1 (depth/faces?) — unverified |
| 0x26 | u8 | mip count (10 for 512², 1 for non-pow2) |
| 0x80 | — | mip chain: per level, at a **32-byte-aligned** offset, `u32 BE byteSize` then `byteSize` bytes (zero padding between levels) |

- Every level seen is 4 bytes/pixel, `byteSize == w*h*4`, halving each level (min 1).
- Pixel order assumed **B,G,R,A**; alpha looks PS2-scaled (0x80 ≈ opaque, values slightly above 0x80 occur). Both need a visual check in s&box.
- Files have trailing padding after the last mip; don't require an exact length.

## Blending, by name

Texture names mark how a texture combines with the scene. A whole `add` part (`w00a_wdf3_add`,
`w00ak_windowfog_add_alp`) adds its colour, scaled by alpha: these are mostly black (nothing added) with bright
light shapes, and several are fully opaque. A whole `sub` part (`w00ak_flrshad1_sub_alp_ovl`) subtracts: light grey
at low alpha, darkening the floor under it. Drawn as plain alpha blends, the opaque glows show as dark panels and the
shadows lighten instead of darken. The mount draws `add` with an additive blend and `sub` as a multiply by
1 − colour × alpha (`MeshFixups.SubtractToMultiply`); about a thousand textures carry one of the two.
