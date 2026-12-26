# GCX stage scripts (placements only)

Source: inspection of the user's install, cross-checked against level geometry. Only the parts the mount needs to
place props are decoded. Files: `assets/gcx/{us,eu}/_bp/scenerio_stage_<id>.gcx`; the Tanker ones are under `eu`.
These are compiled GCL scripts, Konami's in-house script language. Names are 24-bit hashes.

## Model placements

A command that creates an actor contains the bytes `A7 92 65`, the hash of `chara`, then a tag byte (`08` mostly;
`05`, `09`, `0C`, `10` too), then its arguments. Besides values, arguments can be `0D` + 4 bytes (a reference) and
single bytes `40`–`4F` before the options.

Names are hashed to 24 bits: start at 0; for each byte, rotate left by 5 within 24 bits, then add the byte. This
reproduces every name in `bp_assets.txt` (`gbs` → `01A8B3`, `w03a0` → `88D857`) and names the commands `chara`,
`if`, `trap`, `print` and the actor kinds `delay`, `demo`. The first argument is the actor kind, a hash: `7A8EC1` static model, `55B942` door, `9307AB`/`A895C4`
level parts, `35A2CF` level pieces, `EBEC24` shutters and trays, and so on. Options follow, each `0x5N` then N
bytes: the option letter, then its values. `0x5D` escapes longer options: `5D`, a length byte, then that many bytes.

| Value encoding | Meaning |
|---|---|
| `01` + s16 LE | number |
| `02` + u8 | number |
| `06` + 3 bytes LE | name hash |
| `09` + s32 LE | number (positions past ±32767 mm: the fore sections, the w03 corridors) |
| `C1`…`FF` | small number, byte − 0xC1 (so `C1` = 0) |

| Option | Values | Meaning |
|---|---|---|
| `m` | hashes | models. Hash → name through the stage's `bp_assets.txt` (`assets/kms/us/<name>.cmdl,…,<hash8>.cmdl`) |
| `k` | hash, then optionally x, y, z | models too (shutters, trays, pipes, and level pieces). The level-piece actor gives each piece an offset: w03a puts its corridor `w03a1` at z −39500, −68000 and −96500 |
| `p` | 3 numbers | position, mm, MGS2 space (Y up) |
| `r` | 3 numbers | rotation about X, Y, Z in 4096ths of a turn. Doors give theirs as `d` |
| `s` | 3 numbers | scale in percent. A single-number `s` means something else |

Example (w04a's cargo box): `m` = `w04_box`, `r` = (0, 1024, 0), `s` = (100, 120, 100), `p` = (−9500, −17000, −15500).

- One command can list several models with one position each (10 crates, 10 positions), or with one position for
  all of them. A second model can be a separate part (a searchlight pole and its lamp head `…x`) or a state the game
  swaps in (`…_brk` broken, `…_bro`, lit/unlit `…a`/`…b`). The mount draws separate parts and only the first state.
- Rotation order Z, then X, then Y, with standard right-handed direction. Of the two directions, this is the one that
  keeps rotated props out of walls: 0 clipping level vertices in w01d, w02a and w04b, against 12, 3 and 2.
- World position of a model vertex = `p` + rotation(scale × (vertex + kms origin)).
- Level pieces get no `p`; they sit at their .kms origin plus their `k` offset, once per offset.
- The fore sections `w00_f1`…`f4` are placed at z −180000, −120000, −60000 and 0: about 60 m each, they tile
  forward of the deck.
- Props placed per Tanker stage, 2026-12-19, after the skips below: w00a 28, w00b 47, w00c 62, w01a 30, w01b 18,
  w01c 5, w01d 52, w01e 18, w01f 57, w02a 34, w03a 22, w03b 13, w04a 23, w04b 26, w04c 12.

## Moving props

Actor kind `72F23C` places a model that the game moves with a motion archive (`-m` names the `.mar`, `-k` the model):
the hold hatches (`hatch`, `hatch_w04.mar`), a w01a shutter's wheel handle and a w03a pipe. It gives its facing as a
single `-d` number, a turn about the vertical in 4096ths (0 or 2048 on the hatches, 2048 on the handle, 1024 on the
pipe); the mount reads it as the rotation. Before it did, the starboard hatches on w04a and w04b faced the wrong
way: each lay on solid deck and left its well open.

## Soldiers

Actor kind `F7F777` is a soldier: `-d` x, y, z (mm, at the feet) and a name hash; `-r` the patrol route, an index into the stage's `.hzx` routes ([hzx.md](hzx.md)); `-h`
hearing range (4000). A soldier with several routes (difficulty, alert) has one command per route from the same
start, so the mount places one soldier per distinct start. Most of the 32 Tanker starts sit within 6 cm of a level
floor; the others stand on the separate reflective floor pieces (`w01ar`, `w01fr`). Starts per stage: w00a 6,
w00c 1, w01a 1, w01b 3, w01c 1, w01d 10, w01f 3, w02a 7. One w02a start, (-12500, 0, -18750), has nothing under
it (no level or prop surface within 3 m); the same coordinates recur in other commands there, so it is an event
position. The mount places a soldier only where a level or prop surface lies under the feet
(`StageProps.StandsOn`), which drops that one and keeps the other 31. The script gives no facing; the route does (see [hzx.md](hzx.md)). The `-d` hash, also
used with point lists of actor `DDF5CA`, seems to name the navigation area a point lies in: w00a has one (`5FA5C4`),
w02a five. It is not stored in the `.hzx` (as 24 or 16 bits) and no file or path name in the install hashes to it.

The soldier's eyes are a separate model, `gbs_eye0`, on head bone 12: all its vertices sit within 25 mm of the
face there. Other gear (`gbs_bp`, `gbs_hlst`, `gbs_sling`, `gbs_mag`, `gbs_knif`) fits no bone clearly, so it is
left off.

`CC9A07` takes a reference argument and options `-r`, `-c`, `-e`, `-q`, usually in numbered pairs (8 in w01f), with `-d` starts only in w01a. It has no model or hearing range: likely a squad or route controller, not a character. It is left out.

## Item boxes

Actor `9AFF54` makes an item box: `-p` where it sits, `-k` the box model (`ration_ibox_stage_a03b`, an ammo case for
`rifle_amo_ibox_…`; the bottom sits at the model's 0), `-s` the flat shadow card under it, `-l` a model or label,
`-f` and `-i` which item, `-n` how many, `-h 300`. Each stage also has five to ten boxes whose `-p` reads three
variables (`19 00 0B 9C`, `…A0`, `…A4`) rather than numbers: the same set everywhere (ration, rifle ammo, medicine, two
grenades, dog tag), so these are most likely the drops a soldier leaves, placed while playing (w04a has some with no soldiers on the stage, so not all of them). The mount places the boxes with
numbers, each listed twice in the script: 10 across the Tanker (w00b 2, w02a 1, w03a 2, w03b 3, w04a 2), all on a
floor. They are static and can't be picked up.

## Player starts

Snake's position and facing are four variable assignments in a row. Each has the form `<size> 19 <var u24 BE> <value> b6 a0`. The size byte is `0x36` plus the encoded value length. The value is `01 <s16 LE>`, `02 <u8>`, `09 <s32 LE>` or a single byte `c1 + n` for small n. The variables are x 0x90, y 0xAB0, z 0x94 (mm) and facing 0xAA8, the soldiers' convention: 4096 a turn, 0 faces +Z, 1024 +X (s&box yaw = facing × 360 / 4096 − 90). In 24 of the 31 start sets that land on floor, that direction is within 45° of the longest run of floor ahead (2 point the other way, 5 sideways). For ordinary starts the mount looks along open floor to keep closed doors out of the camera. Snake's `chara` command (`-a` hashes to "snake") reads them.

The map picker lists only the aft deck (`w00a`). Its start comes from the first transfer to that deck in the introduction (`d01t`). The height is encoded as `c1` with size byte `37`. The mount starts at (4839, 0, 16224) mm and faces down the aisle at s&box yaw 180°. All other scenes remain loadable through passages.

Most sets sit inside exit blocks: the stage name the block loads (`07 05 "w01a" 00`) follows within 200 bytes, so a set in w00a's script is where Snake arrives in w01a. Sets with no stage name are the stage's own starts (w00c, w01e, w02a, w04c); in w00c two branch on variables that start at 0, and the first is taken. y is either at the feet or about a metre above them. Decoded together with the Perfect Dark mount's session. See [StageStarts](../../Code/Formats/StageStarts.cs).

## Script layout (partial)

The file opens with 4 bytes of magic, a 4-byte timestamp, then a table of 8-byte entries: a procedure id (small,
e.g. `0x13491`) and its offset into the code that follows; the table ends at the first zero id (144 entries in
w00b). A few small words and a 4-byte length come next, then code, each procedure starting with byte `8D`. Which
procedures run when the stage loads and which only on events is not decoded: in w00b 194 of 199 `chara` calls
lie inside procedure code yet its props are the stage's normal furniture, while in w00a, w01d and w04a the length
covers only a few hundred bytes and every call lies after it. So the mount still places every model command, and
props that only events create can appear alongside the rest.

## What the mount leaves out

- Models whose name contains `_def` (characters: Olga, crew bodies posed for events) and sky cards (`*_sky`).
- Item boxes (`*_ibox*`) among ordinary props (they are placed on their own, below) and broken states (`…brk`, `…bro`, `…bros`, `…brol`: shot glass, smashed dishes).
- Models whose .kms has no texture at all (shadow or collision helper volumes, e.g. `w00k2`).
- Small models built around their own origin (origin + bounds straddling 0 in X and Z, under 3 m) when the command
  gives no decoded `p`: placed at (0,0,0) they would all pile up in one spot. World-space models (origin zero, bounds far from
  0, e.g. `w00_sl3x`) are kept: they are already where they belong.
- Known oddity: the shadow card `sdw03b_cvtd` lands about 9 m past w03b. Its .kms origin (z −70000) seems to include
  the room's offset, which the script then adds again.
