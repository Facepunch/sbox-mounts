using GoldSrc.Maps;
using Sandbox.Mounting;

namespace GoldSrc.HalfLife;

internal sealed class CampaignMapLoader( string filePath ) : BspSceneLoader( filePath )
{
	internal override string WorldPath => $"{Path}/world.scene";

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.Scene;
		return name == "world.scene" ? new Maps.MapLoader( BspPath ) : null;
	}

	protected override void BuildScene()
	{
		// Campaign saves identify the persistent map object and component across launches.
		var world = new GameObject();
		world.Deserialize( new() { ["__guid"] = $"{Path}#map".ToGuid(), ["Name"] = "Map", ["Enabled"] = true } );
		var map = world.AddComponent<MapInstance>();
		map.Deserialize( new() { ["__guid"] = WorldPath.ToGuid(), ["__version"] = map.ComponentVersion } );
		map.MapName = WorldPath;
	}
}
