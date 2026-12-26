using Sandbox;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

// The existing loader owns the immutable profiles, just like its model resources.
// Runtime copies resolve the loader by its serialized mount path.
internal abstract class FootScene : LitScene
{
	(GameObject World, SurfaceLight.Builder Light, LevelData.CityFloors Floors) pending;

	// Derived loaders still have actors and scripts to decode after BuildWorld.
	// Publish only on success and never retain a failed builder or its PE reader.
	protected sealed override void BuildScene()
	{
		try
		{
			BuildLevel();
			InstallLight( pending.World, pending.Light );
			Floors = pending.Floors;
		}
		finally { pending = default; }
	}

	protected abstract void BuildLevel();
	internal LevelData.CityFloors Floors { get; private set; }
	internal int[][] PickupLinks { get; private set; }
	internal LevelData.FogMap Profiles { get; private set; }
	internal (int Region, float EyeZ) Start { get; private set; }

	protected GameObject BuildWorld( int data, LevelData level, LevelData.Region[] regions,
		PcMeshes meshes, List<Resource> assets, string name, bool scriptedFloors = false, HashSet<int> movingFloors = null, bool gallB = false, LevelData.Control[] panels = null )
	{
		var profiles = level.ReadFogMap( data, regions );
		var start = level.FogSpawn( regions );
		var light = new SurfaceLight.Builder( level, meshes.Units );
		var world = FootWorld.Build( level, regions, meshes, assets, name, Title, scriptedFloors, movingFloors, gallB, data, panels, light );
		level.BuildPickups( world, data, meshes, name, regions );
		PickupLinks = System.Array.ConvertAll( regions, r => r.Links );
		world.AddComponent<EchoView>().SourcePath = Path;
		world.AddComponent<FootCeiling>();
		pending = (world, light, level.BuildCityFloors( regions ));
		Start = start;
		Profiles = profiles;
		return world;
	}

	protected sealed override void ReleaseScene()
	{
		Floors = null;
		PickupLinks = null;
		Profiles = null;
		Start = default;
		ReleaseLevel();
	}

	protected abstract void ReleaseLevel();
}
