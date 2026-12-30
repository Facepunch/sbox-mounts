using Sandbox;
using Sandbox.Mounting;
using System.Linq;

namespace REEngine.DeadRising;

internal sealed class MapLoader( Willamette area, PakArchive pak ) : SceneLoader<GameMount>
{
	public override string Title => area.Name.Replace( '_', ' ' ).ToTitleCase();

	protected override void BuildScene()
	{
		var source = new MapSource( pak, Host.Open );
		var prefix = $"{Host.Ident}_{area.Name}";
		var materials = new MapMaterialLoader( Host, source, prefix );
		var map = new MapAssembly( source );
		map.Build( area );
		var models = new MapModelLoader( source, materials, prefix, map.Terrain );
		var plants = new FoliageLoader( source, materials, models );
		foreach ( var instance in map.Instances ) plants.Add( instance );

		var root = new GameObject( true, Title );
		var detail = root.AddComponent<MapDetail>();
		models.PlaceDoors( root, area.Start, map.Instances );
		foreach ( var group in map.Instances.Where( x => x.Path.EndsWith( ".mesh" ) ).GroupBy( x => (x.Path, x.Material) ) )
			models.Place( root, area.Start, group, detail );
		plants.Build( root, area.Start, prefix );
		SkyLoader.Add( source, root, prefix );
		var spawn = new GameObject( root, true, "Player start" );
		spawn.WorldRotation = Rotation.FromYaw( area.Yaw );
		spawn.AddComponent<SpawnPoint>();
		var sky = new GameObject( root, true, "Daylight" );
		sky.WorldRotation = Rotation.From( 52, 20, 0 );
		var sun = sky.AddComponent<DirectionalLight>();
		sun.SkyColor = new Color( 0.17f, 0.21f, 0.28f );
		sun.LightColor = new Color( 0.68f, 0.63f, 0.58f );
		sun.Shadows = true;
		sky.AddComponent<AmbientLight>().Color = new Color( 0.19f, 0.2f, 0.22f );
	}
}
