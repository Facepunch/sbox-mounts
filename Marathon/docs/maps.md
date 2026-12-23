# Maps

Five maps: Perimeter, Dire Marsh, Outpost, Cryo Archive and Sanctuary. s&box's map picker lists them as scenes
(`mount://marathon/maps/<id>.scene`). The scene only holds a sun, a sky, fog, places to spawn and a `MarathonMap`
component. That component reads the packages itself when the scene runs, on every player's computer.

All positions in the files are metres with Z up, on the same axes as s&box. Multiply by 39.37.

## From a map to its contents

| Class | What it is |
| --- | --- |
| `8080A7BB` | A map. `Code/Resources/MapCatalog.cs` holds the tag of each |
| `8080A7BD`, `8080A7C1` | Containers under it. The second lists its tables at `0x28` |
| `8080B1A7` | A table. Its rows are class `8080B3F5`, `0x90` bytes: rotation, position, scale, entity, and a data pointer at `+0x78`. The class of the data is in the 4 bytes before where it points |

What a row is depends on the class of its data: scenery, terrain, collision, lights (`80808335`) or something else.
`MapLayout.Read` sorts them. Everything it doesn't know ends up in `MapLayout.Things`.

## What is seen

- **Scenery** (`MapData.cs`, `MapModels.Scenery`): an area (`8080A7F1`) lists meshes (`80808635`, `80808620`) and the
  places of each. A large map has some 12,000 different meshes. All copies of a mesh are one
  `SceneModelInstances`. Beyond the game's last level of detail comes an empty one, so the graphics card hides each copy by
  itself. Markings and glass are separate blended meshes in the same model.
- **Streaming** (`MarathonMap.Survey`, `Show`, `Wish`): a piece is only made when the camera is within its reach, first without
  its finest level, and again with it close by. It goes when far. An object only gets the copies in reach. Switching is done at most every 6 s,
  as the renderer takes new buffers each time; after a jump of 60 m or more it doesn't wait. Some pieces lack parts without their finest level.
- **Ground** (`80808567`, `MapModels.Ground`): tiles with up to four tiling layers. A blend map per tile group says which
  layer shows; all of them share one atlas. `GroundBake` learns the layers of a material by running its shader with test
  colours, and `marathon_ground.shader` draws them. Cliffs use a second projection from the side.
- **Materials** are baked as for props (see [materials.md](materials.md)). Bakes are stored, so only the first visit to
  a map is slow: it gets quick 64-pixel materials first, which are replaced by proper ones in the background. Pictures with
  lettering or stripes get 512 pixels instead of 256.

## Sun, sky and air

- **Sun** (`MapLayout.SunOf`): data class `80808346` holds the time the map is played at (`0x18`, a share of the day) and a tag
  (`80808349`) that names four paths of directions over the day. The first is used for the sun:
  11 degrees up on Dire Marsh, 37 on Perimeter.
- **Colours are the mount's** (`MapLook` in `MapCatalog.cs`). The game's
  atmosphere and sky materials come out black when their shaders are run: the running game fills their colours in. Target colours (sRGB):

  | Level | Sky | Rest |
  | --- | --- | --- |
  | Outpost | (70,90,101) high up, (55,63,82) low | dark teal overcast, thick fog, dark rooms with strongly coloured lamps |
  | Perimeter | (73-91,105-113,130), up to (150,165,175) by the sun | pale blue-grey overcast, small pale sun |
  | Dire Marsh | (215,222,205) by the sun, (65-85,85-105,103-120) high up | milky green-white air, purple planet |

  Sanctuary and Cryo Archive use s&box's own sky.
- **Sky** (`MapSky.cs`, `marathon_sky.shader`): an overcast from top to horizon, brighter round the sun. The cloud pattern is the game's own noise
  (`80A5EC07`), and planets have the game's own textures, places and sizes. Colours, how thick the clouds are and how they are put
  together are the mount's. The map's fog isn't laid over the sky: that hid the clouds.
- Values meant for a material must be declared as material inputs in the shader. With `Attribute( "..." )` they are ignored without a word.
- **Haze** is weak (0.015 to 0.03): strong haze swallows the light of the sky and of everything far away.
- **Grading** (`MapSceneLoader`, object "Grade"): a global volume with ACES tone mapping, more saturation (`MapLook.Vivid`) and bloom
  (`MapLook.Glow`). It takes the place of the player's own tone mapping. Exposure is fixed, or dark Outpost would be brightened away,
  so brightness is set by the lights alone. More contrast, or saturation above about 1.2, turns the dark parts black.
- **Motes** (`MapMotes.cs`): specks adrift round the viewer, in the colour of the haze. Their number and drift are the mount's.
- **Not drawn**: the game's sky models themselves, listed in `8080837C` (data class `80808378`; count at `0x08`, entries of `0x90` bytes from
  `0x80`: matrix, bounds, model at `+0x60`, order at `+0x64`): cloud sheets and cards, nebulae, stars, rings.

## Lamps

Data class `80808335` names a set of class `8080854B`: lamps at `0x30` (stride `0x130`) and places at `0x40` (stride
`0x20`: rotation, position, scale). In a lamp, the box it lights is on the diagonal at `0x90`, `0xA4` and `0xB8` and its
first material is at `0xF4`. That material's constants hold the rest (`MapLamps.cs`):

- **Colour**, already multiplied by its strength: a register after 45 whose fourth number is its own brightness
  (0.3, 0.59, 0.11). A flickering lamp makes its colour in the material's small program instead, so there it is read from
  the program's constants.
- **Cone**: register 51 (or near it) starts with a scale and an offset that add up to 1. `-offset / scale` is the cosine
  of the outer angle. The light points along the lamp's Y axis.

The strengths differ five hundredfold, for a camera whose exposure adapts. s&box's doesn't, so `MarathonMap` squeezes
them (`MapLook.Lamps`, power 0.6). That squeeze is the mount's, not the game's. The lamps nearest the camera are lit (32 to 120, by
quality), without shadows.

## Collision

A tag of class `8080A66C` lists Havok shapes at `0x48` and a file of places at `0x58`; ground shapes are listed at
`0x18`. `HavokShape.cs` reads both (Havok tagfiles: compressed mesh trees and convex shapes). The low 18 bits at
`+0x58` of a place are its layer: `0x107FF` is detailed, `0x107C0` is a simpler version for movement. The simple one does
not cover everything, so the detailed one is used.

A large map has some 37 million collision triangles. As one body they take 19 s and 2 GB to make, so only the ground is always there. The
rest is made in 12 m squares within 110 m (70 m on Cryo Archive) of players, enemies and the camera, in chunks of up to 4,000 triangles for at most
4 ms a frame, and dropped at half as far again. Squares around the places to spawn are always kept.

**A shape's origin says little about where it is.** Some floors reach hundreds of metres from it (up to 515 m on Dire Marsh). So a
shape that reaches further than the squares next to its origin's is put in every square it covers, each with the triangles that touch it.

Kinds of convex part in a shape file: `542` polytope, `592` rounded, `611` a single triangle that patches a gap. All name their points and faces alike.

The engine measures the world for its navigation mesh before the map is there, and doesn't look again by itself.
`MarathonMap` sets the bounds with an empty grid and makes squares one by one near enemies only. Without enemies there is no navigation mesh,
which saves over a gigabyte. Far squares are dropped again.

## Quality levels

`MapQuality.cs`: `marathon_map_quality` 0 by itself, 1 performance, 2 low, 3 medium, 4 high. It holds from the next map on. By itself it takes performance
below 24 GB of memory or 7.5 GB of video memory, low below 40 or 9.5, medium below 60 or 14, else high.

- Lower levels show small pieces less far, keep only coarse versions of far pieces and ground, solid ground nearer the player, fewer lamps, and a shorter shadow distance.
- All levels: map vertices are 32 bytes, without tangents (the shader works them out from the picture; at most 0.07 of 255 off). Unpacked blocks and
  pictures of the packages are let go once a map stands (`KeepBlocks`, `Images.Trim`).
- s&box doesn't let mounts call the garbage collector, so what loading leaves behind goes when .NET sees fit.

## What costs a frame

The engine keeps a list of all it draws and uses it again as long as no object is added, removed or switched. If one is, it makes
the whole list anew: 50 to 80 ms on a large map, the same for one object as for a thousand. So:

- Finished models wait in `_arrivals` and go into the world together, when pieces are switched anyway (every 6 s at most, unless the camera was moved elsewhere).
- Lamps are never taken out of the world: ones that go out are kept to be used again. Moving and colouring a light costs nothing; removing one does.
- What is taken out leaves its model and materials for another 5 s (`Retire`), as the graphics card may still be drawing them.
- New materials take turns on the main thread, a millisecond or two a frame (`MapModels.Make`).
- Above 12 m/s no finest levels are made. They follow once the player slows down.


## Places to spawn

The game's own player spawns haven't been identified. The places in `MapCatalog.cs` are the mount's:
level, open ground next to the game's own crates and containers.

## Traps

- `Model.Builder.Create()` and `Material.Create()` only work on the main thread. Meshes can be made on any.
- Materials made in code are emptied when nothing managed holds them: `MarathonMount.Holding`, `MapMaterials`.
- Switching `RenderingEnabled` on any piece makes the engine go over everything that is on: 70 to 100 ms on a large map, for one
  piece or a hundred. Changing lights every frame costs too.
- `MapInstance.UnloadMap()` alone makes the map load again. Clear `MapName` too.
- Numbers put into a scene's JSON by code can't be read back as another type. `MapSceneLoader` goes through text.

## Pictures in the map picker

They are the game's own, from its zone screen (`MapKind.Picture`, shown by `MapSceneLoader.Thumbnail`). Tag `80A84117`
lists six groups of them (class `80805335`, then `80805350`, which names the textures): Cryo Archive, Dire Marsh, Dire Marsh at night, Outpost,
Perimeter and Sanctuary, two or three places each. The groups have no names.

## Not there yet

Not built: doors, containers and other placed entities; the game's own cloud sheets, nebulae and rings.
Large rocks are blurry close up, because a whole one gets a single small baked texture.
