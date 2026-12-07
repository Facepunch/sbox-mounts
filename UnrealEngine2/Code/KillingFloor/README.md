# Killing Floor mount (`killingfloor`)

Loads [Killing Floor](https://store.steampowered.com/app/1250) (Steam app 1250) into s&box at runtime: models,
textures, sounds, animations, every weapon (Gold, Camo and Neon editions as separate weapons, Med-Syringe included),
every Zed in all four editions as hostile NPCs, and every playable character as a friendly, armed NPC.

**No Killing Floor content or code is in this repository.** Everything is read from the player's own install at
runtime, as with every other mount. Killing Floor must be installed through Steam. The mount reads KF's packages and
its shipped UnrealScript sources (`*/Classes/*.uc`) and character lists (`System/*.upl`) for stats and asset
names, and converts them in memory. Nothing is copied or redistributed. The C# here contains only class and
animation *names* used to look things up, and simplified behaviour written for s&box.

## Data flow

```
KillingFloor/*.utx|.uax|.ukx|.usx      ──► shared UE2 readers (Code/Formats)  ──► models, materials, sounds, clips
KillingFloor/<Pkg>/Classes/*.uc        ──► ScriptClasses (defaultproperties, inheritance-resolved)
                                            ├─► WeaponCatalog ──► entities/weapons/<Class>.prefab (+ view/world prefabs, .ag, .ammo, .sound)
                                            └─► NpcCatalog.Zeds ──► entities/npcs/zeds/<edition>/<Class>.prefab (+ .ag)
KillingFloor/System/*.upl              ──► NpcCatalog.Survivors ──► entities/npcs/survivors/<Name>.prefab (+ .ag)
```

| Folder | What it holds |
| --- | --- |
| `Registration/` | `GameMount` (ident, Steam app, packages) and the partials that register gameplay resources, NPCs, ragdoll physics and path helpers. |
| `Script/` | `ScriptClasses`: a small reader for `.uc` `defaultproperties` blocks, following `extends` for inherited defaults. |
| `Weapons/` | `WeaponCatalog` (KF weapon classes → `WeaponInfo`), `HoldPlacement` (third-person offsets), `MuzzlePlacement` (hand-tuned muzzle positions, made with `Components/KfMuzzleTuner.cs`). |
| `Npcs/` | `NpcCatalog` (Zed classes and `.upl` characters → `ZedInfo` / `SurvivorInfo`). |
| `Loaders/` | Generated animation graphs: `KfWeaponViewGraph` (first person), `KfNpcGraph` (NPCs). |
| `Prefabs/` | Prefab builders for weapons, view/world models, projectiles, ammo, sound events and NPCs. |
| `Effects/` | `KfEmitters` (reads KF `Emitter` classes and their light out of `System/*.u`), `KfEffectPrefab`. |
| `Components/` | Runtime components: `KfWeapon`, `KfWeaponModel`, `KfProjectile`, `KfViewModelHands`, `KfNpcAnimator`, `KfNpc`, `KfZed` (+ `KfZed.Burning`), `KfSurvivor`, `KfLightFlicker`. |

## Weapons

- `KfWeapon` derives from the engine's `BaseCombatWeapon`, so it works in the Sandbox game's inventory. Each fire mode
  has a `FireKind` (hitscan, pellets, flame, projectile, throw, melee, heal, weld) taken from the KF fire class.
- **Projectiles** (`KfProjectile`) follow KF's script defaults:
  - **Gravity:** `PHYS_Falling` grenades and `bTrueBallistics` shells (M79, M32) drop under gravity; the LAW and Husk shots fly straight.
  - **Arming distance:** a shell that hits inside its `ArmDistSquared` is a dud that does impact damage only.
  - **Push:** a blast pushes physics objects in proportion to KF's `MomentumTransfer`, full at 50000 and up (every
    explosive), so the Bloat's bile (2000) barely does.
  - **Thrown grenades:** these leave at `FragFire`'s tap speed (`mHoldSpeedMin`).
- **Penetrating shots:** the M99, crossbow and buzzsaw bow inherit `Engine.Projectile`'s blast radius but never explode
  in KF, so the radius is dropped. They pass through bodies instead: damage / 1.25 and speed x 0.85 per body. The
  buzzsaw blade ricochets off walls (`MaxBounces`). Projectiles ignore ragdolls (tag `ragdoll`), since UE2 corpses
  don't block shots; otherwise the blade bounced off the first Zed it killed.
- **Single-round weapons:** the crossbow, buzzsaw bow, M79, M99 and LAW reload inside their fire animation, so they
  have no clip at all and the fire rate alone paces them. The first three have a `ReloadRate` of 0.01; the M99 and LAW
  have no `Reload` sequence, and KF's `M99Fire` and `LAWFire` check only the reserve before firing. A separate reload
  for those two ran unseen after the fire clip, so the gun looked loaded but stayed empty for up to 4.4 s more.
- **Husk gun:** no clip, like Postal 2's machine pistol: all ammo is in reserve. Primary fire charges while held
  (`HuskGunFire`, `MaxChargeTime` 3 s) and fires on release. It costs 1 to 10 ammo, picks the weak, normal or strong
  fireball by charge, and scales impact damage, blast damage and radius up.
- **Trails:** UE2 emitters spawn by time, so a fast shell's smoke broke up (the M79 grenade, at 5440 in/s, left a puff
  every few hundred inches). Projectile trails also spawn by distance, one puff every 10 inches.
- **Held gun shadow:** the third-person gun casts no shadow for its own first-person holder. The body is hidden, but the
  gun in its hands threw a small shadow onto the floor just under the view model.
- **Melee:** holding attack keeps swinging (KF turns `bWaitForRelease` off for melee), at the fire rate.
- **Left out:** the hand grenade (`Frag`) and the flashlight alt fires (pistol, shotgun, Vlad the Impaler: any fire
  class using `FlashlightAmmo`).
- **Pipe bomb:** a proximity mine (`PipeBombProjectile` defaults). It settles, arms after `ArmingCountDown` (1 s), checks
  four times a second for any living creature within `DetectionRadius` (Zeds, other NPCs and players, the thrower
  included: KF sets it off for any non-team pawn), then beeps `Countdown` times and explodes (`KFNadeLExplosion`, as
  `PipeBombProjectile` spawns). Shooting it sets it off. It leaves the hand `ProjectileSpawnDelay` (1.1 s) into the
  toss, and `FlashEmitterClass=None` fire classes show no muzzle flash. Meshes are found even when a KF reference
  leaves out the object's group (`GameMount.ResolveModel`: the pipe bomb pickup, the 40 mm warhead).
- **Chainsaw and flamethrower:** fire classes with a `FireLoopAnim` stream while attack1 is held. They play the start
  sound, then the loop, then the end sound, following Postal 2's chainsaw and flamethrower. The chainsaw and the
  buzzsaw bow idle with their attachment's `AmbientSoundRef`, at its `SoundVolume` / 255 (`IdleVolume`: the chainsaw
  0.9, the buzzsaw bow's faint whir 0.14).
- **Shell-by-shell reloads** (`bHoldToReload`: the pump, combat and Benelli shotguns, Trenchgun, BoomStick, Winchester,
  M32) load one round per `ReloadRate`, as the engine's incremental reload does. KF plays one long `Reload` clip and
  cuts it off when the reload ends; the view graph does the same, leaving the reload state on `b_reload_finish`, so a
  shotgun missing one shell plays one insert, not eight.
- **Scope overlays:** weapons with a `ZoomMatRef` (the M99 and crossbow) draw it full-height in the middle of the screen
  with black bars either side once fully zoomed (KF's `KF_TextureScope.RenderOverlays`), and hide the view model, as
  the Sandbox game's sniper rifle does (`RenderExcludeTags`). The overlay is drawn tinted black: its soft edge fades
  from clear white to opaque black, which UE2's gamma-space blending showed as a dark vignette but linear blending
  shows as a pale ring. The reticles are black, so nothing else changes.
- **Burning:** damage types with `bDealBurningDamage` (flamethrower, Husk gun, flare revolvers, Trenchgun) set Zeds
  alight, as in `KFMonster`. A burning Zed takes 10 one-second ticks of the last fire damage + 3-4, and moves 20%
  slower. It burns with KF's own flame effect (see **Effects** below).
- **Muzzles and brass:** tracers, flashes and shells come from KF's own bones (`FlashBoneName`, default `tip`, and the
  fire class's shell bone; the BoomStick's `Tip_Right`). Dual pistols alternate hands and muzzles each shot, as `DualiesFire` does.
- **HUD icons:** the inventory shows each weapon's KF weapon-select icon (`SelectedHudImageRef`, or
  `SelectedHudImage`), so Gold, Camo and Neon editions get their own. `GameMount.ResolveTexture` finds the texture.
- **Med-Syringe:** primary fire heals the player or NPC you aim at; alt-fire heals yourself (`HealAmount` from KF).
- **Inputs:** right mouse aims down the sights (KF's `_Iron` clips, `ZoomedDisplayFOV`, `ZoomTime`). On weapons that
  can aim, a real alt fire (M4/M7 grenade, medic darts) is on **middle mouse**. Weapons that can't aim (melee,
  syringe, LAW) keep alt fire on right mouse. The pistol, shotgun and Vlad torches are not implemented.
- **Sounds:** script references go through `KfSound`. It also handles UE2 `SoundGroup`s (all Zed voices: one sample
  picked at random) and references that leave out the object's group.
- **Third person:** `HoldType` comes from the KF attachment's idle animation set (see `WeaponCatalog.HoldTypes`).
  The AA12s use the rifle hold, not the shotgun one. The KF third-person mesh is attached to the citizen's `hold_r`.
  On s&box characters, every gun is moved 1.5 in back and 1 in down so it sits in the citizen's grip
  (`HoldPlacement.CitizenNudge`, applied in `KfWeapon.CreateWorldModel`). KF survivors hold the mesh by KF's own
  `WeaponR_Bone` and aren't moved. Per-weapon offsets go in `HoldPlacement.Overrides`.
- **Muzzles:** shots, projectiles, tracers and flashes leave from a `Muzzle` object (`KfMuzzle`) on KF's muzzle
  bone: `tip`, or the fire class's `FlashBoneName`. Where that bone isn't at the barrel's end, `Weapons/MuzzlePlacement.cs`
  holds the muzzle's position in the bone's own space, so it follows the barrel through every animation.
  - **Placement:** muzzles and shell ports are `KfBoneSocket`s. These are children of the mesh's object, not of the
    bone objects. Each frame they're placed from the renderer's own bone transform in model space.
  - **Why not bone objects:** the view model is squashed by a non-uniform scale, which nested bone objects apply again
    in each rotated bone's frame. On the Single that put `tip` 50 in. ahead of the drawn barrel. The tables are `View` (first person), `ViewLeft` (the left gun of dual pistols) and
  `World` (third person). Prefabs are generated from KF's files, so the table is how the change is saved.
- **Placing muzzles in the editor:** in a scene of your own, add a `KfMuzzleTuner` component (Killing Floor →
  Killing Floor Muzzle Tuner) to an object and press **Build**. It lays out every weapon that has a muzzle bone, with
  the first-person mesh on the left and the third-person mesh on the right.
  - **Moving a muzzle:** fly around with the right mouse button and WASD. Click a red ball (cyan for a left pistol),
    or select a `Muzzle` object in the hierarchy, and drag it to the barrel's end with the move gizmo. A yellow
    circle marks KF's own bone, and the line shows how far you've moved it.
  - **Saving:** save the scene. Each `KfMuzzleRig` keeps its `Offset`, which is saved in the scene.
  - **Export:** prints the moved muzzles as lines to paste into `MuzzlePlacement.cs`; then rebuild.
  - **Build:** redoes the gallery. `Filter` limits it to some weapons, for example `gold`. Muzzles already moved keep
    their place.
  - **Meshes:** they're made when the scene opens and aren't saved in it. They're in their bind pose with KF's arms
    hidden. That works because the offset is relative to the bone.
- **In-game check:** `kf_muzzle` marks the held gun's muzzles. `kf_muzzle <x> <y> <z> [left]` moves one live, in
  bone space, and prints the line for the table. `kf_muzzle off` hides the marks.
- **Projectiles:** a player in first person fires from the view model's muzzle, where the barrel appears on screen.
  `PlaceViewModel` stretches the model to the camera's field of view, so that muzzle's world position lines up with
  the screen (KF's view meshes sit about 70 in. ahead of the eye). Third person and NPCs fire from the third-person
  gun's muzzle. Shots aim at the crosshair's point. If anything between the eye and the muzzle is hit by the bullet
  trace, the shot starts at the eye instead. That covers a wall, or a Zed closer than the muzzle.
- **Drawing a weapon:** it can't fire until KF's `SelectAnim` has played (`DeployTime`). Firing sooner skipped the fire
  clip, which is where the M79, crossbows and harpoon bomber show their reload.
- **One-round magazines** with their own reload clip can't have their reload cancelled by the trigger
  (`CanCancelReload = false`), as in KF, and reload as soon as the shot is done (`KfWeapon.AutoReloadSingleRound`). No
  stock weapon is one now that the M99 and LAW have no magazine.
- **Husk gun:** the view model plays KF's `Charge`, then loops `ChargeLoop` while the trigger is held (`_Iron`
  versions through the sights), driven by the `b_charging` graph parameter.
- **Explosions** carry twice as far as other KF sounds and play 1.5 times as loud (`KfProjectile.ExplosionLoudness`,
  `ExplosionDistance`: tune by ear).
- **Slots:** the Med-Syringe and Welder are on the 6 key (slot index 5, where Sandbox keeps its camera).
- **Spawn-menu icons** show the upright third-person mesh side-on (`KfSpawnMenuIcon`, turned by
  `KfWeaponPrefab.IconAngles`). The engine renders thumbnails by spawning the prefab into a scene named
  `RenderGameObjectToBitmap`; there the icon removes the flat pickup mesh, and anywhere else it removes itself and the
  weapon shows its pickup mesh. Pickups take the pickup class's `Skins` (the Golden and Neon guns recolour the shared
  pickup mesh).
- **Adding a weapon:** any concrete `KFMod` subclass of `KFWeapon` is picked up automatically. To hide one, add it to
  `WeaponCatalog.Excluded`.

### Effects

KF's fire and projectile effects are read from the player's install, never shipped. `KfEmitters` loads the `Emitter`
classes' defaults from the compiled `System/Engine.u`, `System/ROEffects.u` (the LAW's `PanzerfaustTrail` and
`LawExplosion` live there) and `System/KFMod.u`. The shared UE2 particle code
(`Base.ParticleEmitterPrefab`, as Postal 2 uses) turns them into `effects/<Package>/<Class>.prefab`. Only effects
something references are registered:

| KF property | Used for |
| --- | --- |
| Zed `BurnEffect` (`KFMonsterFlame`) | A burning Zed. `KfZed` puts one copy on each of up to 8 bones (spine, head, forearms, thighs, calves), like KF's skeletal spawn. When the fire goes out, the flames burn down rather than vanish. |
| Projectile `FlameTrailEmitterClass` (flamethrower tendrils: `FlameThrowerFlameB`) | A looping trail on the projectile. When it hits, the trail stops emitting and fades, as `FlameTrail.Kill()` does. |
| Projectile `ExplosionEmitter` (`FlameImpact_Medium`, `FlareRevolverImpact`, ...) | Spawned on every client where the projectile lands, 20 units off the surface. |

- **Lights:** the effect actor's `LightType`/`LightHue`/`LightSaturation`/`LightBrightness`/`LightRadius` become a
  `PointLight`. `LT_Flicker` lights get `KfLightFlicker`. A burning Zed keeps one light, as KF does.
- **Limits:**
  - Only sprite emitters are converted; beam and mesh emitters are skipped.
  - `PTDS_Modulated` sprites (KF's blood sprays) multiply the scene, which s&box sprites can't. Their sheet is converted
    for alpha blending (`SheetTexture`, decoded by `Base.TextureDecoder`): exact over white, close elsewhere. UE2
    modulates at 2x, so the sprays' mid-grey (127) background is converted to fully clear; before, it drew as squares.
  - Older `xEmitter` effects (the flamethrower's muzzle flame, `KFFlameMuzzFlash`) are not supported.
  - Light is only read from KF's own classes. Engine defaults are not parsed, so an effect that inherits its light
    from `Engine` has none.
- **Format note:** KF's class headers carry 4 more bytes than other UE2 games (`ExportReader.SeekClassDefaults`,
  keyed on licensee 29).

### First-person hands

This uses the method s&box documents for mounted viewmodels (the Source mount's `ViewModelHands` and the Sandbox game's
`MountedHands`): KF's own arm and sleeve material slots are hidden, and the s&box arms model is drawn in their place.
Each frame `KfViewModelHands` copies KF's animated arm bones onto it, so the s&box hands follow KF's animations.

| KF viewmodel bone (`Hands_…`) | Citizen bone |
| --- | --- |
| `LArmCollarbone` / `RArmCollarbone` | `clavicle_L` / `clavicle_R` |
| `LArm1`, `LArm2`, `LArmPalm` | `arm_upper_L`, `arm_lower_L`, `hand_L` (same for R) |
| `ArmThumb1-3` | `finger_thumb_0-2` |
| `ArmFinger11-13` | `finger_index_0-2` |
| `ArmFinger21-23` | `finger_middle_0-2` |
| `ArmFinger31` (metacarpal), `32-34` | `finger_ring_meta`, `finger_ring_0-2` |
| `ArmFinger41` (metacarpal), `42-44` | `finger_pinky_meta`, `finger_pinky_0-2` |

Arm bones take KF's positions. Finger bones keep the citizen's own lengths and take KF's rotations, through a
per-bone offset worked out once from both bind poses. The mapping table is `KfViewModelHands.Rig.Map`.

| ConVar | Default | Meaning |
| --- | --- | --- |
| `killingfloor_viewmodel_hands` | `weapons/shared/first_person/v_first_person_arms_human.vmdl` | Arms model drawn in place of KF's arms; empty keeps KF's own arms. |
| `killingfloor_stock_materials` | `1` | Draw KF models with s&box's stock material instead of the shared UE2 shaders (see below). |

### Materials workaround

On s&box staging 26.12.05 the shared UE2 shaders (`Assets/shaders/ue2/`) render washed-out white. Until that is fixed
upstream, `KfStockMaterials` (added to every KF prefab) swaps UE2-shaded slots on spawn for s&box's stock material with
the same colour texture, keeping alpha test, translucency and two-sidedness. It drops UE2-only effects such as
environment reflections. When the UE2 shaders render correctly again, set `killingfloor_stock_materials 0` to check,
then delete the component and its `AddComponent` calls in `Prefabs/`.

- **Saved paths:** a stock copy is named `<material>.stock.vmat`, and the mount registers that path for every material
  (`Base.GameMount.ModelMaterialSuffix`, `ReplacedMaterial`), so prefabs that save a converted skin load it again. Copies
  named `<material>.vmat.stock` didn't resolve, so every class skin was lost on load: Lee Baron was white, the Christmas
  Siren wore the base dress and the Golden/Neon guns weren't gold or neon.
- **Plain textures** are already on the stock shader; they get a matte copy too, or a gun side-on to the light washes out.

- **Left on the UE2 shader:** additive, modulated, darkening and invisible blends (`F_UE2_BLEND` 1 and 3-7: the Zed
  guns' energy, the flare revolver's flame). The stock material can't blend them and would draw their black
  background as a solid shape.
- **Reflex sights:** KF's sight glass is a `Shader` whose diffuse is a panning reflection and whose `Opacity` is the
  reticle in its own colour (`F_UE2_OPACITY`, e.g. `Aimpoint_sight_shdr`). The stock copy draws the opacity texture
  instead, translucent and self-lit, so the lens shows the red dot or holo ring rather than grey fuzz.
- **Scope lenses:** weapons with a scripted lens (`ScriptedTextureFallbackRef`: the M99 and crossbow) get a glossy,
  dark copy of the stock material on their `lenseMaterialID` slot (`GlossySlots`), instead of matte grey.

Material fallbacks in the shared loaders (`Base/Loaders`), which Postal 2 also uses:

- A `Combiner` whose operation can't be built falls back to any loadable input (texture, shader, oscillator, nested
  combiner), not only a plain `Texture`. This fixed Thorne's face (`mutantskin_wiggle_cmb`).
- Bitmap inputs follow `MaterialReference`s (`KFZED_Energy_Shdr`, a rotator over a `MaterialSequence`).
- A `Shader` with a separate `Opacity` texture has it merged into the colour's alpha (`MergeOpacity`), so the
  Christmas Siren's torn dress (`caroler_shdr`) cuts out. Its mip chain goes to the texture builder smallest first, as
  `UnrealTexture.Read` does; largest first scrambled the dress into stripes.
- Static mesh vertices carry a tangent. The engine's `Vertex` streams one, and a zero tangent drew every static mesh
  (pickups, props) black.

## NPCs

Both NPC kinds use the engine's NPC system, built like the Sandbox game's NPCs and the GoldSrc mount's
`NpcPrefabLoader`. Each prefab has these parts:
- a `SkinnedModelRenderer` with hitboxes, scaled by the Zed's KF `DrawScale`. Hitboxes use the `flesh` surface (by
  name: a resource path isn't resolved by traces), so shots spray blood; the head hitbox is tagged `head`;
- a hull collider and a locked `Rigidbody`;
- a `NavMeshAgent`;
- navigation, senses, speech and animation layers;
- a `KfNpcAnimator`, which loads the KF graph, drives it from the animation layer, and plays pain and death sounds.

They need a navmesh to move. Ledges are crossed by the navmesh's generated links, which the agent takes by itself:
the scene must have `GenerateLinks` on (the Sandbox game's scene does), and Zeds then drop from anything up to the
scene's `AgentMaxDrop` (192 inches there). Taller drops have no link, so a Zed stops at the edge.

- **Ragdolls** use the capsule bodies and joints made in `GameMount.Physics.cs`. Each joint frame's Z axis runs down
  the bone, as the solver twists about Z (the GoldSrc mount's `NpcRagdoll` does the same): KF's `CHR_` bones point
  down X, and using their own axes bent arms and legs 90 degrees off. The Siren's arms are bound in her straitjacket,
  so her arm joints are fixed and her forearms are joined to each other. Elbows and knees are hinges, as the s&box
  citizen's are: they fold only forward (elbows) or back (knees), up to 140 and 120 degrees, and stop just past
  straight. KF's bind pose has them slightly bent, so the limits are measured from it, and the solver counts folding
  as a negative angle. Shoulders and hips use the citizen's swing and twist limits.
- **The Patriarch's minigun** draws the engine's default muzzle flash and tracer from his gun's `tip` bone.

- **Placement:** the model sits on the prefab root at its KF collision height, raised if needed so no part of the
  reference pose is below the root. The prefab's renderer is left **empty**; `KfNpcAnimator.ModelPath` puts the model
  on it when the NPC wakes, as the GoldSrc mount's `alignModelToFloor` NPCs do. The spawn menu measures an empty
  renderer with the preview model at that renderer's offset, so the NPC stands on its feet. With the model set in the
  prefab, it measured the raw mesh at the root instead, and NPCs spawned half their height in the air.
- **Skins** go through the game's material hook (`ModelSkins.Apply` with `GameMount.ModelMaterial`) when the prefab is
  built, so spawn-menu icons get the same opaque stock materials as the spawned NPC. Stock copies are fully rough
  and non-metallic (`KfStockMaterials.MatteNormal`), as KF's materials have no specular.
- **Zeds** (`KfZed` on `BaseNpc`, faction `monster`) hunt players and survivors, with KF's melee clips, damage and
  sounds. As in `KFMonsterController.FindNewEnemy`, a Zed with nothing in sight goes after the nearest living hostile
  anywhere (`NearestHostile`), so one facing away from you still turns and comes. Animation notify sounds (attacks,
  the Siren's scream, footsteps) play through the shared `AnimationSounds`: a `SoundGroup` notify picks one of its
  members each time, and UE2's `Radius` (where a sound starts to fade) is scaled up to s&box's audible distance. A loud notify (UE2 volume above 1, as the Siren's scream stores 255) carries
  at least 2048 inches, as far as KF's Zed voices. Specials are simplified from KF's script (see `ZedSpecial`):

  | Zed | Special |
  | --- | --- |
  | Gorefast | charges within 700 units: `ZombieRun` at 1.875x speed (`RunningState`); a standing attack ends it |
  | Crawler | leaps at its target |
  | Stalker | cloaks until near or hurt |
  | Bloat | vomits within 250 units, and bursts on death (below) |
  | Clot | its hit grabs a player, who can't move until the Clot dies or is knocked away (`KfGrabbedMoveMode`) |
  | Siren | screams for area damage |
  | Husk | fires fireballs (reuses the Husk gun projectile) |
  | Scrake, Fleshpound | rage when hurt |
  | Patriarch | chaingun, rockets (the L.A.W. projectile), impale and self-heal |
- **Standing specials:** the Fleshpound's rage, the Siren's scream, the Husk's fireball and the Patriarch's heal,
  rocket and minigun stop the Zed for the length of the KF clip (`KfZed.GestureLengths`, read from the sequences), as
  KF's `bShotAnim` does. The Scrake's rage is its charge, so it keeps running.
- **Clot grab:** `KfGrabbedMoveMode` is a move mode, built like the Sandbox game's `NoclipMoveMode`. A broadcast RPC
  adds it on the client that moves the player. While held it outscores every other mode and asks for no movement; the
  player can still look and shoot. It removes itself when the Clot dies or is more than 100 inches away.
- **Hit reactions** follow `KFMonster.PlayDirectionalHit`. A hit plays an upper-body flinch (`HitReactionF/B/L/R`)
  over the walk, so Zeds keep moving. A front hit stuns instead, with a full-body `HitAnims` clip and no attacks for
  `StunTime`, when it takes half the Zed's health, or more than a tenth from a player's melee at close range. Scrakes
  and Fleshpounds can be stunned once (`StunsRemaining`).
- **Attacking on the move:** as in KF, some Zeds attack while they walk. Their clips play from `FireRootBone`
  (`CHR_Spine1`) up, and nothing holds them in place. `KfZed.MovingAttackChance` keeps them chasing, and their graph
  plays `attack_move` or `bile_move` on the upper body. The table is `NpcCatalog.MovingAttacks`; the chances are
  KF's Normal difficulty:

  | Zed | On the move |
  | --- | --- |
  | Scrake, Fleshpound | every swing (`DoAnimAction`; the Scrake's `SawingLoop` keeps walking it at its target) |
  | Gorefast | 20% of swings, only while charging (`ClawAndMove`) |
  | Bloat | 40% of its vomits (`ZombieBarfMoving`) |
- **Bloat bile:** `KFBloatVomit` globs (puke-chunk mesh, gravity, a 120-unit splash, the acid-splash sound). Its
  vomit throws three (`SpawnTwoShots`). Globs burst on the first thing they touch: KF's linger on the ground as a
  hazard for 2.25 s, which isn't done. Bloats ignore bile (tagged `vomit`), as in KF.
- **Bloat death,** from `ZombieBloat.PlayDyingAnimation` (`KfBloatBurst` on the networked corpse, so every client
  sees it):
  - Everything from `CHR_Spine3` up is gone (KF's `HideBone(SpineBone2)`). s&box has no bone scale, so those bones
    are collapsed just before rendering, and their physics bodies are switched off.
  - Its `BileExplosion` effect plays, and `Bloat_DeathPop` sounds.
  - A jet throws four globs up and around (`BileJet`). They leave the corpse alone. The spread is an approximation of
    `BileJet`'s rotation maths.
- **Survivors** (`KfSurvivor`) are the engine's combat NPC (`BaseCombatNpc`), the same AI as the Sandbox game's rebel,
  in the `ally` faction. They hold a post or patrol, engage Zeds in bursts, call them out to each other, and follow
  you when you press Use on them.
  - **Weapon:** a KF weapon prefab, the 9mm by default. Change `WeaponChoices` on the prefab, or use the Sandbox spawn
    menu's NPC weapon override, to arm them with something else. Its third-person mesh goes on KF's own
    `WeaponR_Bone`, so it sits as it does in KF. Melee weapons work too: they close to the weapon's reach plus a body
    radius (`NpcUsage`) and swing from their eyes (`KfWeapon.MeleeRay`; the NPC's own aim ray starts at its feet).
  - **Animations:** the KF soldier set that matches the weapon (`KfWeapon.AnimSet`, from the attachment's
    `IdleWeaponAnim`). The graph's `kf_weapon` ID parameter picks each set's `Idle_`, `WalkF_`, `JogF_`, `Fire_` or
    melee `Attack1_`/`FastAttack1_`, and `HitF_` clips (`NpcAnimations.WeaponSets`), with the 9mm set as the
    fallback. It isn't called `holdtype`, because the engine's animation layer writes the citizen `holdtype` int.
- **Adding a Zed type:** add its class prefix to `NpcCatalog.Types`, plus any special clips to `NpcCatalog.SpecialClips`.
- **Animation:** `KfNpcGraph` builds a graph per mesh with these parameters:
  - `speed` blends idle → walk → run;
  - `kf_weapon` (survivors) picks the weapon set's locomotion and one-shots;
  - `b_attack`, `b_hit` and `b_<special>` are full-body one-shot triggers;
  - `b_attack_move` and `b_bile_move` (see `NpcAnimations.MovingClips`) drive a state machine layered with the
    `attack_body` bone mask, rooted at `CHR_Spine1`;
  - `b_hit_f/b/l/r` drive a second state machine. It is layered over locomotion with the skeleton's `upper_body` bone
    mask, rooted at `CHR_Spine2`, KF's own `AnimBlendParams` bone.
  - **Bone masks:** KF overrides the shared UE2 `GameMount.AddBoneMasks` hook to build the masks in its `BoneMasks` (mask name → root
    bone), for its two layered state machines.

## Finding it in game

- **Spawn menu:** weapon prefabs are registered with the `weapon` loader tag and NPC prefabs with `npc`. The Sandbox
  spawn menu lists them on its Weapons and NPCs tabs under "Killing Floor".
- **Console commands** (`Registration/KfConsoleCommands.cs`): these pass each prefab to the game's own
  `spawn mountprefab:<path>` command. Weapons go into your inventory and NPCs spawn where you look.

  | Command | Does |
  | --- | --- |
  | `kf_give_all [filter]` | Every weapon, or those whose class contains the filter (`kf_give_all gold`, `kf_give_all neon`) |
  | `kf_give <name>` | One weapon by (part of) its class name (`kf_give syringe`, `kf_give ak47`) |
  | `kf_spawn_npc <name> [count] [edition]` | A Zed type (`clot`, `crawler`, `fleshpound`, `boss`...) in `standard`, `circus`, `halloween` or `christmas`. Also accepts a survivor name, or `survivor` for a random one |
  | `kf_list weapons` / `kf_list npcs` | Prints the names the commands accept |

## Difficulty and damage

Weapons and Zeds use KF's own numbers, unscaled. Three console variables adjust them. Both are `Server | Replicated`:
the host sets them for everyone.

| Variable | Default | Does |
| --- | --- | --- |
| `killingfloor_difficulty` | `2` | KF's `GameDifficulty`: 1 Beginner, 2 Normal, 4 Hard, 5 Suicidal, 7 Hell on Earth. Applies to Zeds as they spawn. |
| `killingfloor_player_damage_scale` | `1` | Multiplies the damage KF weapons do to anything that isn't a Zed. Zeds always take KF's damage. |
| `killingfloor_maxammo` | `9999` | While playing Sandbox, replaces every KF ammo type's carry limit, as `gmod_maxammo` does for HL2. `0` keeps KF's own limits (`Components/KfAmmoResource.cs`). |

- **Difficulty** (`Components/KfDifficulty.cs`), from `KFMonster.PostBeginPlay`. `KfZed.OnStart` applies it once, on
  the host. Zeds already alive keep the difficulty they spawned with.

  | | Beginner | Normal | Hard | Suicidal | Hell on Earth |
  | --- | --- | --- | --- | --- | --- |
  | Health (`DifficultyHealthModifer`) | 0.5 | 1 | 1.35 | 1.55 | 1.75 |
  | Melee and scream damage (`DifficultyDamageModifer`) | 0.3 | 1 | 1.25 | 1.5 | 1.75 |
  | Speed (`MovementSpeedDifficultyScale`) | 0.95 | 1 | 1.15 | 1.22 | 1.3 |

  - As in KF, damage is ×0.75 with a single player, and never below 1.
  - **Not done:** KF's extra health per additional player (`PlayerCountHealthScale`), head health, and difficulty rules
    inside individual Zed classes. Those stay at Normal: moving-attack chances, the Patriarch's minigun, Bloat bile and
    Husk fireballs.
- **Player damage scale** (`Components/KfPlayerDamageScale.cs`): a `GameObjectSystem` listening to every hit
  (`IDamageable.IEvents.OnDamaging`). It scales a hit when its `DamageInfo.Weapon` is a `KfWeapon` (projectiles carry
  the weapon that fired them) and the victim isn't a `KfZed`. That covers players, KF survivors and other games' NPCs.
  - Sandbox's own ×2 headshot still applies on top.
  - Props that don't publish damage events aren't affected.

## Units

KF is scaled at **0.6 inches per Unreal unit** (`Units.cs`). Measured in game, a survivor's head bone is then level
with the s&box citizen's. Zeds are drawn larger by their own `DrawScale`, as in KF: Clot 1.1, Gorefast 1.2, Husk 1.4.
Distances in code are written in Unreal units and converted with `Units.Inches`.
