# Audio

Audio is Audiokinetic Wwise data wrapped in Tiger packages, mostly `w64_sr_audio_*`.

- **Sound files:** type 26.7 entries are WEM files: RIFF/WAVE, format tag `0xFFFF` (Wwise Vorbis), typically 48 kHz stereo.
- **Per-event soundbanks:** type 26.6 entries are small soundbanks (`BKHD` + `HIRC`), one per event. A sound tag's bank is the package entry just before it (tag − 1). See *Soundbanks* below.
- **Sound tags** (class `8080B128`, about 30,000):
  - `+0x08` event id, `+0x0C` a second event id that stops it, for loops (0x811C9DC5, the empty name, when there is none)
  - `+0x14` a `8080B12E` attenuation settings tag (12 bytes)
  - `+0x30` a `8080B12F` tag (shared; bus or global settings)
  - an inline array (class `80800014`) of type 26.7 WEM tags: every file the bank uses. Each entry's Reference is its Wwise source id. They are **layers as well as variations**, so playing one at random is wrong
- **Event ids** are the 32-bit **FNV-1** hash (multiply, then xor; basis 0x811C9DC5, prime 16777619) of the lowercase event name. Checked: all 996 event names found in animation-event tags resolve to a sound tag.
- **Where event names are written out:**
  - animation-event tags (class `8080AE2E`): source paths ending `….wwise_event`
  - some clips (`8080AE01`)
  - one global UI/announcer table (`808075EC`)

  Names follow `<archetype>_<1p|3p>_<variant>_<action>`, for example a bolt-action reload split into parts, mech cycle open/close, ready, stow and toggle_fire_mode.
- **Archetypes seen:** ar, ar_brknck, bdmr, bpstl, br, bsmg, bsr, bsr_bolt, dmr, hdmr, hmg, hsmg, lar, lmg, lmg2, mp, pl, psg, rg_blstc, rg_fsn, sg_brk, and the cleaver melee.
- **Firing sounds:** found by hash, not by name; see the next section.

## From a gun to its sounds

Gun entity (`8080BAAD`) → part record (`8080BADB`) → 64-bit hash → sound entity → sound record (`8080BADB`) with named events. The tag of the gun's mounting points identifies its entity exactly.

The part record holds a sound record per slot: the first is firing, +0x30 dry fire, +0x90 loops and others, about +0x718 charging. In a sound record each event's name hash is the field after `80807ECA`:

| Hash | Event |
|---|---|
| `E4C74811`, `98DAFDB3` | the shot, first person |
| `9ADB0099`, `E2C7454B`, `4E64F9D3` | the shot, as others hear it |
| `3B946D86`, `3B224AAB` | accent on the first round |
| `6F69CE65` / `6D69CA9F` | accent when firing stops, 1p / 3p |
| `A5C25787` / `A7C25B6D` | dry fire, 1p / 3p |
| `464472DA` / `44446FF4` | charging, 1p / 3p |
| `4959EDA6` / `4759EAC0` | charge held, 1p / 3p |
| `55E6A37E` | hold loop (V66, V85) |
| `E53090D6`, `C6DA6EFB` | `fire_loop`, `fire_suppressed_loop` |

The descriptions are readings of what the events hold, except the last row, whose names were recovered. The per-gun result is `Code/Resources/GunSounds.cs`. Exactly when the first/last accents and charge sounds trigger is the mount's reading too.

**Endless shots.** About a dozen guns' distant shots (M77, Impact, Demolition, ...) are marked endless, though each recording is a single shot and its echo. `MarathonAudio.Post` repeats a sound only when asked to with `held`, and the caller must stop it.

## Reload and handling sounds

A clip carries cues (class `8080AE32`: u16 frame, cue id at +0x0C). The gun's cue table (`8080AE2E`) turns an id into sounds: count at 8, list at `0x20 + u32(0x10)`, 24-byte entries `{id, item count at +8, relative pointer at +16}`. Items are 0x38 bytes: perspective at +4 (2 = first person), name pointer at +0x10, sound tag's 64-bit hash at +0x20. See `Code/Audio/GunCues.cs`.

## Soundbanks

Bank version 154. `Code/Audio/SoundBank.cs` parses all 10,968 nodes of the guns' banks with nothing left over. A gunshot is a blend of layers (body, punch, mechanism, tail), each a random pick with its own properties: volume (0), make-up gain (5), pitch in cents (1), delay (34), loops (74).

Curves by parameter: `2ACC9909` is distance in metres; `32CC5402` is read as the percentage of ammunition left (it fades in a nearly-empty layer).

Not reproduced: filters (properties 2 and 3), reverb sends, the other parameters, and switches, which stay on the bank's default.

## Playback in the mount

`Code/Audio/WwiseVorbis.cs` rebuilds a WEM into Ogg Vorbis the way ww2ogg does: identification, comment and setup headers from the fmt/vorb data and the packed codebook library (`Code/Audio/VorbisCodebooks.cs`, BSD, notice retained), plus restored packet-type and window bits. `Code/Audio/MarathonAudio.cs` indexes all 30,205 sound tags by event id and plays an event's layers through its bank (`Post`). Checked: rebuilt files decode cleanly in ffmpeg, and s&box loads them as valid `SoundFile`s.

## Weapon event names

- Firing events use internal weapon codenames, not the reload archetypes. Examples: `smg_light_03_1p_fire_first` / `_fire_last`, `wpn_pistol_light_02_1p_fire_first`, `wpn_revolver_heavy_01_1p_fire_last` (each also has 3p variants).
- The codename list (31 names: auto_light_1, dmr_heavy_2, railgun_mips_1, ...) is in a sanctuary `8080B1E2` tag.
