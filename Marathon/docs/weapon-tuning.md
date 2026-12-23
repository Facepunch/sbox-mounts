# Weapon tuning

Recoil, charge times and fire-rate ramps come from the game's own tables. They are copied into `Code/Resources/GunTuning.cs`.

## Where the tables are

In a gun's entity (class `8080BAAD`), part 11 (index 10; index 13 on machine guns) has a list of class `80803F8E`. Each 0x38-byte entry holds a list of columns, a list of rows, and the table's number (u32 at `+0x20`).

- There are 11 rows (`8080BC4D`), for the stat at 0, 10, ... 100. Each holds floats (`8080000F`).
- A gun without upgrades sits on row 10. Exceptions: V85 on 30, V75's magazine and V66 on 20.
- Arrays: count (i64) at the field, a relative pointer at field + 8, the header at field + 8 + pointer, the data 16 bytes later.

| Table | Holds | Table | Holds |
|---|---|---|---|
| 0 | fire rate | 11 | charge time |
| 1 | magazine, or volt per shot | 12 | damage |
| 3, 13 | zoom, precision | 15, 16 | equip, aim time |
| 4, 5 | spread from the hip, aimed | 17 | delays |
| 6 | recoil strength | 18 | aim assist cone |
| 8 | falloff (m) | 19 | kick per shot |
| 10 | reload | 31 to 33 | handling |

Table 10 has two columns, in seconds: with rounds left, and empty. The published reload time is the first. Where the two sources differ, the mount takes the published time and keeps the table's ratio for empty reloads. The Misriah's and Repeater's times are per round.

## How rounds fly

A gun's parts name its projectile entities by 64-bit hash. In a projectile's part whose u32 at `+0xAC` is `80803D52`:

| Offset | Holds |
|---|---|
| `+0x2C4` | speed, m/s (9999: hits at once) |
| `+0x2C8` | share of normal gravity |
| `+0x2E8` | farthest it goes, m |

`+0x2CC` isn't understood (600 on snipers, 120 V75, 100 V11 charged).

| Gun | Speed | Gravity | Range |
|---|---|---|---|
| Hardline, Repeater | 880 | | |
| Longshot, Outland | 800 | 0.9 | 5000 |
| Stryder, V66 | 730 | | |
| Conquest | 550 | 0.4 | |
| V11 | 500 | | 60, charged 120 |
| V75 | 400 | | 120 |
| Misriah, WSTR | 350 | 1.3 | 50 |
| V22 | 78 | | 200 |
| Disinjector's grenade | 34 | 0.85 | 3000 |

All others are 9999. The mount uses this table (`Code/Resources/GunFlight.cs`, `Code/Game/GunRound.cs`), with 60 m for both of the V11's shots. The V85 also has a projectile of 170 m/s; when it is used isn't known, so the V85 hits at once. Enemies' guns still hit at once.

## The Biotoxic Disinjector

Two projectiles: a round of 9999 m/s that reaches 77 m (the beam), and the grenade above. The gun has no aimed fire clip, no aimed spread table and no published aimed spread, so the mount puts the grenade on the aim button. Its fire-rate table reads 3.6, 1, 2.52: 3.6 is the published 216 a minute, and 1 is taken to be the grenade's.

Published: the grenade bounces off walls, sticks to walls and enemies, and does splash damage. In the mount it sticks to enemies only.

## The mount's own values

Neither the files nor the published stats give these:

- the Disinjector grenade's damage (120), radius (4 m), fuse (1.3 s) and cost (2 of 40 rounds)
- damage added by charging: V11 +200 %, V66 +100 %, V85 and V99 +25 % a level
- the V85's wider spread at higher levels
- V11 overheating after 12 shots
- volt batteries regaining 3 % a second, 2 s after the last shot
- how long fire-rate ramps take
- recoil settling in 0.25 s, the sight reticle's size, and the speed of a hard landing (550)

The V66's and V99's charge times are the length of the game's charge-up sounds.
