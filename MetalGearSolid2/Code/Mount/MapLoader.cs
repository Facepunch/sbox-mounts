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

	/// <summary>Doors placed so far, by where they stand: a handle joins the door it sits on.</summary>
	readonly System.Collections.Generic.List<(Vector3 At, Rotation Rot, GameObject Go)> _doors = new();

	/// <summary>How close (inches) a door part must be to a door already placed to be part of it: under a door's width.</summary>
	const float DoorPartReach = 40;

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
			AddBackdrop( world, mesh );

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
			// Where the stage's own script starts Snake, dropped to the floor. (Where its neighbours' exits bring him in
			// are doorways, opening onto the void when the stage is loaded alone.) Failing that, an open floor the mount
			// picks. Either way he faces along the longest run of floor, stopped by doors: the script's facing mostly
			// agrees (docs/formats/gcx.md) but can leave a closed door in front of the camera.
			var own = StageProps.ScriptBytes( _mount.Files!, _stage ) is { } script ? StageStarts.Read( _stage, script ) : new();
			Vector3? at = null; float yaw = 0;
			var solid = LevelPieces.Combine( new[] { mesh, propsMesh } );   // doors and crates stop the look ahead too
			foreach ( var s in own.Where( s => s.To is null ) )
				if ( LevelPieces.Land( mesh, s.At ) is { } feet )
				{
					var p = Units.ToSbox( feet );
					at = new Vector3( p.X, p.Y, p.Z + 8 ); yaw = LevelPieces.SpawnFacing( solid, at.Value );
					Log.Info( $"Map {_stage}: starts where the script puts Snake ({s.From} at 0x{s.Offset:x})" );
					break;
				}
			if ( at is null && LevelPieces.FindSpawn( mesh, StageProps.FloorHeight( props ), obstacles, StageProps.Soldiers( _mount.Files!, _stage ),
				StageProps.WalkablePoints( _mount.Files!, _stage ) ) is { } found )
			{
				at = new Vector3( found.X, found.Y, found.Z );
				yaw = LevelPieces.SpawnFacing( solid, found );
			}
			if ( at is { } spot )
			{
				var spawn = new GameObject( true, "spawn" ) { Parent = world };
				spawn.WorldPosition = spot;
				spawn.WorldRotation = Rotation.FromYaw( yaw );
				spawn.AddComponent<SpawnPoint>();

				// A player who falls out of the map (overboard on the decks) is put back here.
				if ( LevelPieces.FallLimit( LevelPieces.Combine( new[] { mesh, propsMesh } ) ) is { } limit )
				{
					var guard = world.AddComponent<Mgs2FallGuard>();
					guard.Limit = limit * Units.Scale;   // MGS2 Y is s&box up
					guard.Home = spawn.WorldPosition;
				}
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
	/// <summary>
	/// The night around the ship (<see cref="Backdrop"/>): a dark teal sky, fog of the same colour so distant decks
	/// fade into it, and the sea at the waterline where the stage lies above it.
	/// </summary>
	/// <summary>The night colour as linear light, for the sky texture and the fog.</summary>
	static Color SkyColor => new( Backdrop.Linear( Backdrop.Sky.R ), Backdrop.Linear( Backdrop.Sky.G ), Backdrop.Linear( Backdrop.Sky.B ) );

	void AddBackdrop( GameObject world, Formats.CmdlMesh level )
	{
		try
		{
			var skyGo = new GameObject( true, "sky" ) { Parent = world };
			var box = skyGo.AddComponent<SkyBox2D>();
			box.SkyMaterial = _mount.Materials.GetOrAdd( "backdrop:sky", _ =>
			{
				// The sky shader reads its texture as linear light: store the colour linear, in half floats (8 bits
				// can't hold a colour this dark).
				const int size = 4;
				var sky = SkyColor;
				var rgba = new[] { (Half)sky.r, (Half)sky.g, (Half)sky.b, (Half)1f };
				var px = new byte[size * size * 6 * 8];
				for ( int i = 0; i < px.Length; i += 2 )
					BitConverter.TryWriteBytes( px.AsSpan( i, 2 ), BitConverter.HalfToInt16Bits( rgba[(i / 2) % 4] ) );
				var cube = Texture.CreateCube( size, size, ImageFormat.RGBA16161616F ).WithName( "mgs2tanker/backdrop_sky" ).WithData( px ).Finish();
				var m = Material.Create( "mgs2tanker/backdrop_sky.vmat", "shaders/sky.shader", false );
				m.Set( "g_tSkyTexture", cube );
				m.Set( "SkyTexture", cube );
				return m;
			} );
			box.SkyIndirectLighting = false;

			// This fog fades out below its object's height, so it sits above everything (as the Unity mount does).
			var fogGo = new GameObject( true, "fog" ) { Parent = world, WorldPosition = Vector3.Up * 1000000 };
#pragma warning disable CS0618 // The fog that replaces it can't end at a distance.
			var fog = fogGo.AddComponent<GradientFog>();
#pragma warning restore CS0618
			fog.Height = 1000000;
			fog.Color = SkyColor;
			fog.StartDistance = 1500;   // about 40 m: rooms stay clear, the far decks and the bow fade out
			fog.EndDistance = 12000;    // about 300 m

			if ( !Backdrop.HasSea( level.BoundsMin.Y ) ) return;
			var model = _mount.PropModels.GetOrAdd( "backdrop:sea", _ =>
			{
				const float half = 200000;   // about 5 km each way
				float z = Units.ToSbox( new System.Numerics.Vector3( 0, Backdrop.WaterlineY, 0 ) ).Z;
				var n = Vector3.Up; var t = ModelFactory.TangentFor( n );
				var v = new System.Collections.Generic.List<SimpleVertex>
				{
					new( new Vector3( -half, -half, z ), n, t, new Vector2( 0, 0 ) ),
					new( new Vector3( half, -half, z ), n, t, new Vector2( 1, 0 ) ),
					new( new Vector3( half, half, z ), n, t, new Vector2( 1, 1 ) ),
					new( new Vector3( -half, half, z ), n, t, new Vector2( 0, 1 ) ),
				};
				var tex = Texture.Create( 1, 1, ImageFormat.RGBA8888 ).WithName( "mgs2tanker/backdrop_sea" )
					.WithData( new byte[] { (byte)Backdrop.Sea.R, (byte)Backdrop.Sea.G, (byte)Backdrop.Sea.B, 255 } ).Finish();
				var mat = Material.Create( "mgs2tanker/backdrop_sea.vmat", "complex", true );
				mat.Set( "Color", tex );
				mat.Set( "AmbientOcclusion", Texture.White );
				mat.SetFeature( "F_RENDER_BACKFACES", 1 );   // seen from above whichever way the quad winds
				var mesh = new Mesh( mat, MeshPrimitiveType.Triangles );
				mesh.CreateVertexBuffer( v.Count, v );
				mesh.CreateIndexBuffer( 6, new System.Collections.Generic.List<int> { 0, 2, 1, 0, 3, 2 } );
				mesh.Bounds = BBox.FromPoints( v.Select( x => x.position ) );
				return Model.Builder.WithName( "mgs2tanker/backdrop_sea" ).AddMesh( mesh ).Create();
			} );
			var sea = new GameObject( true, "sea" ) { Parent = world, IsStatic = true };
			sea.AddComponent<ModelRenderer>().Model = model;
		}
		catch ( Exception e )
		{
			Log.Warning( $"Map {_stage}: no backdrop: {e.Message}" );
		}
	}

	/// <summary>
	/// The Tanker's levels have no per-vertex shading: their light and shade are painted into the textures and laid on
	/// as overlays. So they get a plain white fill (the textures at their own brightness), with no sun and no stage
	/// ambient, which only darkened and tinted them. On top go the stage's lamps (.lt2 points and spots, without the
	/// 0x100 character lights), which brighten up to twice a texture's own brightness, as the game's do.
	/// </summary>
	void AddLights( GameObject world )
	{
		var ambient = new GameObject( true, "ambient" ) { Parent = world };
		ambient.AddComponent<AmbientLight>().Color = Color.White;

		var lt = StageLights.For( _mount.Files!, _stage, m => Log.Warning( m ) );
		if ( lt is null ) return;
		var lights = new GameObject( true, "lights" ) { Parent = world };
		int n = 0;
		foreach ( var l in LightPlan.LevelLights( lt ) )
		{
			var go = new GameObject( true, l.IsSpot ? "spot" : "light" ) { Parent = lights };
			go.WorldPosition = new Vector3( l.Position.X, l.Position.Y, l.Position.Z );
			Light light;
			if ( l.IsSpot )
			{
				go.WorldRotation = Rotation.LookAt( new Vector3( l.Direction.X, l.Direction.Y, l.Direction.Z ) );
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
			light.LightColor = new Color( l.Color.X, l.Color.Y, l.Color.Z );
			light.Shadows = false;
			n++;
		}
		Log.Info( $"Map {_stage}: {n} stage lamps placed" );
	}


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

		var where = new Vector3( at.X, at.Y, at.Z );
		var turn = new Rotation( rot.X, rot.Y, rot.Z, rot.W );
		GameObject go;
		// A handle (or second part) of a door already placed moves with it: one door, one hinge.
		if ( p.Door && _doors.FirstOrDefault( d => (d.At - where).Length < DoorPartReach && d.Rot.Distance( turn ) < 1 ) is { Go: { } door } )
			go = door;
		else
		{
			go = new GameObject( true, stem ) { Parent = world, IsStatic = !p.Door };   // doors open, so they can't be static
			go.WorldPosition = where;
			go.WorldRotation = turn;
			go.LocalScale = new Vector3( scale.X, scale.Y, scale.Z );
			if ( p.Door ) { go.AddComponent<Mgs2Door>().Kind = p.DoorKind; _doors.Add( (where, turn, go) ); }
		}
		var body = new GameObject( true, p.Door ? stem : "model" ) { Parent = go, IsStatic = !p.Door };
		body.LocalPosition = new Vector3( origin.X, origin.Y, origin.Z ) + go.WorldTransform.PointToLocal( where );
		body.AddComponent<ModelRenderer>().Model = model;
		var collider = body.AddComponent<ModelCollider>();
		collider.Model = model;
		collider.Static = true;
		return true;
	}
}
