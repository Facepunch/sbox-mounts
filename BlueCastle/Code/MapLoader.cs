using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BlueCastle;

internal sealed class MapLoader( FortuneCity area = null, CitySetting city = null ) : SceneLoader<GameMount>
{
	public override string Title => area?.Name == "boss_battle_kcot" ? "KCOT Platform Prototype" :
		(area?.Name ?? city.Name).Replace( '_', ' ' ).ToTitleCase();

	// The scene camera gives a new editor tab its starting transform.
	// While navigating, use that tab's viewport for streaming and sky.
	internal static CameraComponent View( Scene scene )
	{
		var viewport = scene.IsEditor ? Application.Editor?.Camera : null;
		return viewport.IsValid() && viewport.Scene == scene ? viewport : scene.Camera;
	}

	// The editor can reopen a cached SceneFile after the original tab is gone.
	// It stores resource paths, including those for collision-only and instanced models.
	readonly HashSet<Resource> geometry = [];

	protected override void OnSceneUnloaded() => geometry.Clear();

	void KeepGeometry( GameObject root )
	{
		void Keep( Model model )
		{
			if ( !geometry.Add( model ) ) return;
			geometry.UnionWith( model.Materials );
		}

		foreach ( var renderer in root.GetComponentsInChildren<ModelRenderer>( true ) ) Keep( renderer.Model );
		foreach ( var collider in root.GetComponentsInChildren<ModelCollider>( true ) ) Keep( collider.Model );
		foreach ( var section in root.GetComponentsInChildren<StandSection>( true ) ) Keep( section.Model );
	}

	protected override void BuildScene()
	{
		if ( city is not null )
		{
			BuildCity();
			return;
		}

		using var definitions = Host.OpenMapFile( FortuneCity.Definitions );
		var objects = new FortuneCity.ObjectList( definitions, area );
		var (center, yaw) = Start( objects );
		var root = new GameObject( true, Title );
		var textures = new MapTextures();
		var prefix = $"{Host.Ident}_{area.Name}";
		var additional = new FortuneTextures( Host.OpenMapFile );
		var materials = new MapMaterialLoader( prefix, name => textures.Read( name ) ?? additional.Read( name ) );
		var props = new Dictionary<string, Model>();
		var doors = new List<(ShopDoor Door, Vector3 Edge, Vector3 Arm)>();

		// A material in the first zone can use an image from any other
		// zone streamed with it. Index those images before creating models.
		FortuneZone.SharedTextures( Host.OpenMapFile, area, textures );
		foreach ( var zone in area.Zones ) FortuneZone.CollectTextures( Host.OpenMapFile, area, zone, textures );
		float rail = -96 * Placement.Inches;
		FortuneZone.Populate( Host.OpenMapFile, objects, textures, ( name, parts, pose ) =>
		{
			if ( !props.TryGetValue( name, out var model ) )
			{
				var batch = new MapModelLoader();
				foreach ( var scene in parts ) batch.Add( scene, Placement.Identity );
				props[name] = model = batch.Build( $"{prefix}_object_{props.Count}", materials );
			}
			if ( model is not null && area.Name == "safehouse_poker" && name == "pokertable_strip" )
				pose = pose with { Position = pose.Position - Vector3.Up * model.Bounds.Mins.z };
			if ( model is not null && area.Area == "underground" && name.StartsWith( "kctrain0" ) )
			{
				// Place intact cars on the straight section, with a gap at each coupler.
				var bounds = model.Bounds;
				var anchor = new Vector3( rail - bounds.Maxs.y, 304.6f * Placement.Inches, -8.58f * Placement.Inches - bounds.Mins.z );
				pose = new( anchor, Rotation.FromYaw( -90 ), Vector3.One );
				rail -= bounds.Size.y + 0.25f * Placement.Inches;
			}
			var go = MapModelLoader.Place( root, name, model, pose with { Position = pose.Position - center } );
			if ( go is null ) return;
			if ( !objects.Doors.Contains( (name, pose) ) )
			{
				DisplayStock.Attach( go, Host );
				return;
			}

			var leaf = ShopDoor.Attach( go, model );
			// Opposing hinges that meet at the same edge form a double door.
			var arm = pose.Rotation * model.Bounds.Center.WithZ( 0 );
			var edge = pose.Position + arm * 2;
			foreach ( var (other, tip, reach) in doors )
			{
				if ( other.Partner.IsValid() || (arm + reach).Length > 4 || edge.Distance( tip ) > 6 ) continue;
				other.Partner = leaf;
				leaf.Partner = other;
				return;
			}
			doors.Add( (leaf, edge, arm) );
		} );

		int shelf = 0;
		var shared = area.Name is "main_menu" or "safehouse_poker" ? new SharedFaces() : null;
		foreach ( var zone in area.Zones )
		{
			var batch = new MapModelLoader( shared, zone == area.Name );
			FortuneZone.Read( Host.OpenMapFile, area, zone, ( name, models, pose ) =>
			{
				if ( name == "__tapes_arena_stadium" )
				{
					StadiumLoader.Add( Host, root, models[0], center );
					return;
				}
				// One zone object can contain shelves, lights, desks and even
				// the room floor. Only the shelf shapes should respond to Use.
				var local = pose with { Position = pose.Position - center };
				foreach ( var scene in models )
				{
					if ( !scene.Draws.Exists( d => DisplayStock.Shelf( d ) is not null ) )
					{
						batch.Add( scene, local );
						continue;
					}
					foreach ( var group in scene.Draws.GroupBy( DisplayStock.Shelf ) )
					{
						var part = scene with { Draws = group.ToList() };
						if ( group.Key is null )
						{
							batch.Add( part, local );
							continue;
						}

						var rack = new MapModelLoader();
						rack.Add( part, Placement.Identity );
						var prop = rack.Build( $"{prefix}_shelf_{shelf++}", materials );
						var go = MapModelLoader.Place( root, group.Key, prop, local );
						if ( go is not null ) DisplayStock.Attach( go, Host );
					}
				}
			} );
			var model = batch.Build( $"{prefix}_{zone}", materials );
			MapModelLoader.Place( root, zone, model, Placement.Identity );
		}

		AddStart( root, yaw );
		Daylight( root );
		SkyLoader.Add( Host, root, area.Name );
		KeepGeometry( root );
	}

	static void AddStart( GameObject root, float yaw )
	{
		var spawn = new GameObject( root, true, "Player start" );
		spawn.WorldRotation = Rotation.FromYaw( yaw );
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
	}

	void BuildCity()
	{
		var root = new GameObject( true, Title );
		AddStart( root, city.Yaw );
		Daylight( root );
		SkyLoader.Add( Host, root, city.Name );
		KeepGeometry( root );
		root.AddComponent<CityStreaming>().Layout = city.Key;
	}

	(Vector3 Position, float Yaw) Start( FortuneCity.ObjectList data )
	{
		var (position, yaw) = data.Starts[0];
		// Some original entry points are inside a prop, above the ground
		// or in an incompatible layout. Use a nearby clear floor instead.
		return area.Name switch
		{
			"main_menu" => (new Vector3( 2785.5f, -14252, -299.7f ), -70),
			"safehouse" or "safehouse_breach" => (new Vector3( 480, -299, -27 ), 119),
			"safehouse_after" => (new Vector3( 531, -336, -28 ), 125),
			"americana_casino_aftermath" => (new Vector3( -353, -17722, -171 ), 106),
			"underground_intact" => (new Vector3( -7750, 8510, -280 ), 170),
			"boss_battle_kcot" => (new Vector3( 39, -413, 8 ), 90),
			"boss_battle_train" => (new Vector3( -16, 139, 62.5f ), -92),
			"tape_die" => (new Vector3( -3409, 9537, -164 ), 90),
			"arena_stadium" => (position + Vector3.Up * 24, 0),
			"arena_backstage" => (position + Vector3.Up * 24, 79),
			"tir_bike_shop" or "tir_bike_shop_02" => (position, yaw),
			"tir_zomboni" => (position + Vector3.Up * 24, -15),
			"tir_ramsterball" => (Placement.Convert( 0.1f, 3.7f, 45.5f ), 180),
			"tir_hat_trick" => (Placement.Convert( 6.5f, 0.5f, 0 ), -145),
			"tir_spring_cleaning" => (Placement.Convert( 0, -1.8f, -29 ), 0),
			"tir_ball_buster" => (position.WithX( -594 ) + Vector3.Up * 20, yaw),
			"tir_bounty_hunter" => (new Vector3( -1176, 476, position.z + 20 ), yaw),
			"tir_slice_cycles" or "tir_slice_cycles_training" => (new Vector3( -1370, 378, -72 ), -31),
			"tir_pounds_of_flesh" => (new Vector3( -402, 718, 16 ), -69),
			"tir_stand_up_zomedy" => (new Vector3( 317, -223, -78 ), -130),
			_ => (position + Vector3.Up * 24, yaw)
		};
	}

	internal static void Daylight( GameObject root )
	{
		var sky = new GameObject( root, true, "Daylight" );
		sky.WorldRotation = Rotation.From( 54, 32, 0 );
		var sun = sky.AddComponent<DirectionalLight>();
		sun.SkyColor = new Color( 0.17f, 0.21f, 0.28f );
		sun.LightColor = new Color( 0.66f, 0.62f, 0.57f );
		sun.Shadows = true;
		sky.AddComponent<AmbientLight>().Color = new Color( 0.18f, 0.19f, 0.21f );
	}
}
