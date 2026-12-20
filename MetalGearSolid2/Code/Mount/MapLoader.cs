using System.Linq;
using System;
using Mgs2Tanker.Formats;
using Sandbox;
using Sandbox.Mounting;

namespace Mgs2Tanker;

/// <summary>
/// A playable map per Tanker stage, listed in s&amp;box's map picker: the stage's level model as static world
/// geometry with collision, the props its script places (doors, crates, lights…) and its item boxes as static models,
/// the stage's own lights from its light file, the stage's soldiers (animated: standing guard or
/// walking their patrol routes), and a spawn point on the
/// floor the props stand on.
/// </summary>
internal sealed class MapLoader : SceneLoader<Mgs2TankerMount>, ITitleProvider
{
	readonly Mgs2TankerMount _mount;
	readonly string _stage;

	/// <summary>Held while the scene is loaded so the generated models are not collected under it.</summary>
	Model? _world;
	readonly System.Collections.Generic.List<Model> _props = new();

	public MapLoader( Mgs2TankerMount mount, string stage ) { _mount = mount; _stage = stage; }

	public new string Title => $"{TankerStages.AreaName( _stage )} ({_stage})";

	protected override void OnSceneUnloaded() { _world = null; _props.Clear(); }

	protected override void BuildScene()
	{
		try
		{
			var (model, mesh) = LevelLoader.BuildLevel( _mount, _stage );
			if ( model is null || mesh is null ) return;
			_world = model;

			var world = new GameObject( true, Title ) { IsStatic = true };
			world.AddComponent<ModelRenderer>().Model = model;
			var collider = world.AddComponent<ModelCollider>();
			collider.Model = model;
			collider.Static = true;

			AddLights( world );

			var props = StageProps.For( _mount.Files!, _stage, m => Log.Warning( m ) );
			int placed = 0;
			foreach ( var p in props ) if ( Place( world, p ) ) placed++;
			Log.Info( $"Map {_stage}: {placed} of {props.Count} props placed" );

			// Item boxes with a fixed place (rations, ammo), with their shadow cards; they can't be picked up.
			var items = StageProps.Items( _mount.Files!, _stage, m => Log.Warning( m ) );
			int itemParts = 0;
			foreach ( var p in items ) if ( Place( world, p ) ) itemParts++;
			if ( items.Count > 0 ) Log.Info( $"Map {_stage}: {itemParts} item box parts placed" );

			// Soldiers, animated: those near their patrol route walk it, the rest stand guard at their start. Without a
			// usable rig, they stand rigid in their rest pose.
			var propsMesh = StageProps.WorldMesh( _mount.Files!, props.Concat( items ), _mount.Catalog!, m => Log.Warning( m ) );
			var surroundings = LevelPieces.Combine( new[] { mesh, propsMesh } );
			var soldiers = StageProps.SoldierPlacements( _mount.Files!, _stage, _mount.Catalog!, surroundings, m => Log.Warning( m ) );
			if ( !PlaceSoldiers( world, surroundings ) )
			{
				int standing = 0;
				foreach ( var s in soldiers ) if ( Place( world, s ) ) standing++;
				if ( soldiers.Count > 0 ) Log.Info( $"Map {_stage}: {standing} rigid soldier parts placed" );
			}

			var obstacles = LevelPieces.Combine( new[] { propsMesh, StageProps.WorldMesh( _mount.Files!, soldiers, _mount.Catalog!, m => Log.Warning( m ) ) } );
			if ( LevelPieces.FindSpawn( mesh, StageProps.FloorHeight( props ), obstacles, StageProps.Soldiers( _mount.Files!, _stage ) ) is { } at )
			{
				var spawn = new GameObject( true, "spawn" ) { Parent = world };
				spawn.WorldPosition = new Vector3( at.X, at.Y, at.Z );
				spawn.AddComponent<SpawnPoint>();
			}
			else Log.Warning( $"Map {_stage}: found no floor to start on" );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Map {_stage}: could not build: {e.Message}" );
		}
	}

	/// <summary>
	/// One placed prop: a static object at the script's position, rotation and scale, with the model offset by its
	/// .kms origin inside it (models are built re-centred, the way they appear in the spawn menu).
	/// </summary>
	/// <summary>The stage's soldiers as animated models; false when the soldier rig can't be built.</summary>
	bool PlaceSoldiers( GameObject world, Formats.CmdlMesh surroundings )
	{
		var spawns = StageProps.SoldierSpawns( _mount.Files!, _stage, surroundings, m => Log.Warning( m ) );
		if ( spawns.Count == 0 ) return true;
		var model = _mount.PropModels.GetOrAdd( "soldier:animated", _ =>
		{
			try { return SoldierModel.Build( _mount, m => Log.Warning( m ) ); }
			catch ( Exception e ) { Log.Warning( $"Soldier rig: {e.Message}" ); return null; }
		} );
		if ( model is null ) return false;

		var group = new GameObject( true, "soldiers" ) { Parent = world, IsStatic = false };
		int walking = 0;
		foreach ( var s in spawns )
		{
			var go = new GameObject( true, s.Patrol is null ? "soldier" : "soldier (patrol)" ) { Parent = group, IsStatic = false };
			var at = Units.ToSbox( s.Feet );
			go.WorldPosition = new Vector3( at.X, at.Y, at.Z );
			go.WorldRotation = Mgs2SoldierPatrol.SoldierFacing( s.Yaw );
			var renderer = go.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			renderer.UseAnimGraph = false;
			renderer.PlayAnimationsInEditorScene = true;
			renderer.Sequence.Name = SoldierModel.Stand;
			go.AddComponent<ModelCollider>().Model = model;
			if ( s.Patrol is { } route )
			{
				go.AddComponent<Mgs2SoldierPatrol>().SetRoute( route, s.Feet, s.Yaw );
				walking++;
			}
		}
		Log.Info( $"Map {_stage}: {spawns.Count} soldiers placed, {walking} on patrol" );
		return true;
	}

	/// <summary>
	/// The stage's own lights from its .lt2: ambient, one directional light and its point and spot lights, none casting
	/// shadows (the Tanker is mostly interiors, so a shadowed sun would never reach a wall). Without a light file, a
	/// plain ambient and sun.
	/// </summary>
	void AddLights( GameObject world )
	{
		var ambient = new GameObject( true, "ambient" ) { Parent = world };
		var sun = new GameObject( true, "sun" ) { Parent = world };
		var directional = sun.AddComponent<DirectionalLight>();
		directional.Shadows = false;

		var lt = StageLights.For( _mount.Files!, _stage, m => Log.Warning( m ) );
		if ( lt is null )
		{
			ambient.AddComponent<AmbientLight>().Color = Color.White * 0.6f;
			sun.WorldRotation = Rotation.From( 50, 30, 0 );
			return;
		}
		ambient.AddComponent<AmbientLight>().Color = ToColor( LightPlan.Color( lt.Ambient ) );
		sun.WorldRotation = Rotation.LookAt( ToVec( LightPlan.SunDirection( lt ) ) );
		directional.LightColor = ToColor( LightPlan.Color( lt.Sun ) );

		var lights = new GameObject( true, "lights" ) { Parent = world };
		int n = 0;
		foreach ( var l in LightPlan.For( lt ) )
		{
			var go = new GameObject( true, l.IsSpot ? "spot" : "light" ) { Parent = lights };
			go.WorldPosition = ToVec( l.Position );
			Light light;
			if ( l.IsSpot )
			{
				go.WorldRotation = Rotation.LookAt( ToVec( l.Direction ) );
				var spot = go.AddComponent<SpotLight>();
				spot.Radius = l.Radius;
				spot.ConeInner = l.ConeInner;
				spot.ConeOuter = l.ConeOuter;
				light = spot;
			}
			else
			{
				var point = go.AddComponent<PointLight>();
				point.Radius = l.Radius;
				light = point;
			}
			light.LightColor = ToColor( l.Color );
			light.Shadows = false;
			n++;
		}
		Log.Info( $"Map {_stage}: {n} stage lights placed" );
	}

	static Vector3 ToVec( System.Numerics.Vector3 v ) => new( v.X, v.Y, v.Z );
	static Color ToColor( System.Numerics.Vector3 c ) => new( c.X, c.Y, c.Z );

	bool Place( GameObject world, PropPlacement p )
	{
		var model = _mount.PropModels.GetOrAdd( p.CmdlPath, path =>
		{
			try
			{
				var mesh = ModelLoader.Load( _mount.Files!, path, _mount.Catalog!, m => Log.Warning( m ) );
				var stem = path[(path.LastIndexOf( '/' ) + 1)..^5];
				return ModelFactory.Build( _mount, mesh, $"map_{stem}", meshCollision: true );   // static, so exact shapes; hulls would fill hollow parts
			}
			catch ( Exception e ) { Log.Warning( $"Map {_stage}: skipping {path}: {e.Message}" ); return null; }
		} );
		if ( model is null ) return false;
		_props.Add( model );

		var stem = p.CmdlPath[(p.CmdlPath.LastIndexOf( '/' ) + 1)..^5];
		var at = Units.ToSbox( p.Position );
		var rot = Units.RotationToSbox( p.Rotation );
		var scale = Units.ScaleToSbox( p.Scale );
		var origin = Units.ToSbox( ModelLoader.Origin( _mount.Files!, p.CmdlPath ) );

		var go = new GameObject( true, stem ) { Parent = world, IsStatic = true };
		go.WorldPosition = new Vector3( at.X, at.Y, at.Z );
		go.WorldRotation = new Rotation( rot.X, rot.Y, rot.Z, rot.W );
		go.LocalScale = new Vector3( scale.X, scale.Y, scale.Z );
		var body = new GameObject( true, "model" ) { Parent = go, IsStatic = true };
		body.LocalPosition = new Vector3( origin.X, origin.Y, origin.Z );
		body.AddComponent<ModelRenderer>().Model = model;
		var collider = body.AddComponent<ModelCollider>();
		collider.Model = model;
		collider.Static = true;
		return true;
	}
}
