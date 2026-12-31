using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;
using System.Linq;

namespace REEngine.DeadRising;

internal sealed class MapLoader( Willamette area, PakArchive pak ) : SceneLoader<GameMount>
{
	public override string Title => area.Name.Replace( '_', ' ' ).ToTitleCase();

	// The scene camera gives a new editor tab its starting transform.
	// While navigating, use that tab's viewport for streaming and sky.
	internal static CameraComponent View( Scene scene )
	{
		var viewport = scene.IsEditor ? Application.Editor?.Camera : null;
		return viewport.IsValid() && viewport.Scene == scene ? viewport : scene.Camera;
	}

	// A cached SceneFile stores paths to generated models. Keep them and the
	// foliage shader bindings for every LOD until the file itself unloads.
	readonly HashSet<Model> geometry = [];
	MapMaterialLoader materials;

	protected override void OnSceneUnloaded()
	{
		geometry.Clear();
		materials = null;
	}

	protected override void BuildScene()
	{
		var source = new MapSource( pak, Host.Open );
		var prefix = $"{Host.Ident}_{area.Name}";
		materials = new MapMaterialLoader( Host, source, prefix );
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
		foreach ( var renderer in root.GetComponentsInChildren<ModelRenderer>( true ) ) geometry.Add( renderer.Model );
		foreach ( var planting in root.GetComponentsInChildren<Planting>( true ) ) geometry.UnionWith( planting.Models );

		var spawn = new GameObject( root, true, "Player start" );
		spawn.WorldRotation = Rotation.FromYaw( area.Yaw );
		spawn.AddComponent<SpawnPoint>();

		// Framing the world bounds puts the editor outside the playable area.
		if ( Game.IsEditor )
		{
			var view = new GameObject( root, true, "Editor view" );
			view.Flags |= GameObjectFlags.EditorOnly;
			view.WorldPosition = Vector3.Up * 38;
			view.WorldRotation = spawn.WorldRotation;
			view.AddComponent<CameraComponent>().ZFar = 65000;
		}

		var sky = new GameObject( root, true, "Daylight" );
		sky.WorldRotation = Rotation.From( 52, 20, 0 );
		var sun = sky.AddComponent<DirectionalLight>();
		sun.SkyColor = new Color( 0.17f, 0.21f, 0.28f );
		sun.LightColor = new Color( 0.68f, 0.63f, 0.58f );
		sun.Shadows = true;
		sky.AddComponent<AmbientLight>().Color = new Color( 0.19f, 0.2f, 0.22f );
	}
}
