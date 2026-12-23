# Packages, models and loading

## Packages

Tiger engine packages, version 53 (as Destiny 2). A package is a set of patch files `{base}_{patch}.pkg`; the highest patch holds the header, and each 256 KiB block names the patch file it lives in. Blocks are AES-GCM encrypted and Kraken compressed. See `Code/Tiger`.

- **Tag hash:** `0x80800000 + (package id << 13) + entry index`. Other tags point at entries with it.
- **64-bit hashes:** some references use a 64-bit hash instead; each package publishes the pairs it owns.
- **Class:** an entry's `Reference` field is its class (for example `8080BADB`, a gear part).
- **Inline array:** `{u64 count, u64 relative offset}` pointing at `{u64 count, u32 class, u32 pad}`, then the data. The marker `8080BFCD` sits just before that header, which makes arrays easy to spot in a dump.
- **Names:** hashed with 32-bit FNV. Clips, events, rigs and UI use FNV-1 (multiply, then xor); skeleton bones use FNV-1 too (`b_magazine`, `b_trigger`).

A search of all 830,000 structured tags for a 32-bit value takes about 10 s in the editor. That is usually the quickest way to find who uses something.

## Models

- `8080881C` gear model, owned by a gear part (`8080BADB`).
- **Render stages:** each mesh lists its parts once per stage. The mesh at +0x30 has 25 u16 part offsets: 24 stages and the end. Known stages: 0 solid geometry, 2 decals, 4 shadows, 8 glass, 13 depth, 15 lens mask, 18 sight reticle. The mount draws stage 0 at the highest detail.
- **Skinned bodies:** bone count at 0x98 of the model; the skin stream is the mesh's fifth buffer (+0x18). See `animation-format.md`.

## What happens at start-up

1. Open every package header.
2. Load the index from s&box's cache: visible models, their owners, gear parts, skinned models. Its key is a hash of the packages' ids, patches and sizes, so a game update makes a new one.
3. With no cached index, search the packages for it and save it (about 6 s).
4. Register the resources. Nothing is loaded until something asks for it.

Raise `MountIndex.Version` whenever the stored data changes.

**Measured:** start-up takes about 0.1 s with a stored index. 40 weapon models load in about 0.6 s and 120 props in about 2.8 s.

## The spawn menu

- The menu's Weapons and NPCs tabs show a mounted game as one grid without headings, sorted by title. Until an icon has been drawn its title
  is made from the file name, and the order isn't updated afterwards. So prefabs are named after their titles (`MarathonMount.FileName`), and
  skins are numbered with two digits.
- The Spawnlists tab does have headings. `SpawnLists.cs` adds "Marathon Weapons" (a heading per weapon) and "Marathon NPCs" (one per kind) as
  the sandbox's own `SpawnlistResource`, made by name through the type library.
- Older names (`weapons/{slot}/{model}`, `enemies/{id}`) still lead to the same prefabs, untagged and so unlisted, for saved games and the scripts here.


## Toolbar icons

`Code/Resources/WeaponIcons.cs`. Marathon's only gun silhouettes are 13 images of 137×76 in `w64_ui_pvp_014a`, for kinds of gun, so the icons are drawn the way the sandbox made its own: the gun from the side in `materials/default/hud_icon.vmat` with a 1.5 outline, white on transparent. The toolbar colours them.

- Drawn at 512×256 when somebody first carries that model, kept at 320×160 (0.2 MB). A model just loaded can lack its body, so it is drawn again until two pictures match.
- The texture needs a name (`WithName( Path )`), or it has no path and can't be saved or sent to other players for the kill feed.
- A carried gun that isn't held is disabled and runs no code, so the system hands out the icons, not the gun.

## The weapons list

The spawn menu loads every weapon to draw its icon. `MarathonMount.WarmUp` works out the materials of all weapons and enemies (3,337) in the
background after the first start and stores them; that is done once for each version of the game and of the baking. Until then the list is slower.
With them stored, all 300 load in 15 s with no frame over 0.8 s.

`WarmUp` has to be started from a worker thread. Started on the mounting thread, its tasks report back to a queue that is gone by then, which ends the game.

## Video memory

Opening the spawn menu can load every listed item. So the shader reads the game's compressed textures directly, s&box streams them, and textures and models are held weakly. Loading 160 items adds about 200 MB.

## Rules of s&box's sandbox

- **Not allowed in a mount:** `Parallel`, `Task.Run/WaitAll`, `ThreadPool`, `ConfigureAwait`, `Thread.Sleep`, `ManualResetEventSlim`, `Monitor.Wait`, `Environment.ProcessorCount`. Use `GameTask.RunInThreadAsync` with a `SemaphoreSlim`.
- `Mount` runs in a message pump that ends with its task. It must wait for its own background jobs (`GameTask.WhenAll`), or they crash.
- `MountContext` can't be a parameter of an async method.
