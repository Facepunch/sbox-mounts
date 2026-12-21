using System.Linq;
using System;
using Mgs2Tanker.Formats;
using Sandbox;
using Sandbox.Mounting;

namespace Mgs2Tanker;

/// <summary>
/// A scene per Tanker stage. Only the aft deck appears in the picker. Each scene includes the stage's level model as static world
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

	public new string Title => TankerStages.InMapSelect( _stage ) ? "Tanker – Aft Deck" : $"{TankerStages.AreaName( _stage )} ({_stage})";

	protected override void OnSceneUnloaded() { _world = null; _props.Clear(); _doors.Clear(); }

	protected override void BuildScene()
	{
		try
		{
			_doors.Clear();
			var (model, mesh) = LevelLoader.BuildLevel( _mount, _stage );
			if ( model is null || mesh is null ) return;
			_world = model;

			var world = new GameObject( true, Title ) { IsStatic = true };
			world.AddComponent<ModelRenderer>().Model = model;
			var collider = world.AddComponent<ModelCollider>();
			collider.Model = model;
			collider.Static = true;

			foreach ( var ladder in TankerLadder.For( _stage ) )
			{
				var climb = new GameObject( world, true, "Hold ladder" ) { IsStatic = true };
				climb.WorldPosition = new Vector3( ladder.X, ladder.Y, (ladder.Top + ladder.Bottom) / 2 );
				climb.WorldRotation = Rotation.FromYaw( 90 );
				climb.Tags.Add( "ladder" );
				var zone = climb.AddComponent<BoxCollider>();
				zone.IsTrigger = true;
				zone.Scale = new Vector3( ladder.Depth, ladder.Width, ladder.Top - ladder.Bottom );
			}

			AddLights( world );
			AddBackdrop( world, mesh );
			if ( Backdrop.Raining( _stage ) ) world.AddComponent<TankerRain>();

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
			// picks. Face down the clear aisle on the aft deck (the intro camera faces the rail),
			// otherwise look along the longest open run of floor.
			var own = StageProps.ScriptBytes( _mount.Files!, _stage ) is { } script ? StageStarts.Read( _stage, script ) : new();
			Vector3? at = null; float yaw = 0;
			var floors = StageProps.SpawnFloors( _mount.Files!, mesh, props, _mount.Catalog! );
			var solid = surroundings;   // doors and crates stop the look ahead too
			var starts = own.Where( s => s.To is null );
			if ( _stage == TankerStages.OpeningDeck && StageStarts.Opening( _mount.Files! ) is { } opening )
				starts = starts.Prepend( opening );
			foreach ( var s in starts )
				if ( LevelPieces.Land( floors, s.At ) is { } feet )
				{
					var p = Units.ToSbox( feet );
					at = new Vector3( p.X, p.Y, p.Z + 8 );
					yaw = s.From == "d01t" ? 180f : LevelPieces.SpawnFacing( solid, at.Value );
					Log.Info( $"Map {_stage}: starts where the script puts Snake ({s.From} at 0x{s.Offset:x})" );
					break;
				}
			if ( at is null && LevelPieces.FindSpawn( floors, StageProps.FloorHeight( props ), obstacles, StageProps.Soldiers( _mount.Files!, _stage ),
				StageProps.WalkablePoints( _mount.Files!, _stage ), solid ) is { } found )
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
				spawn.AddComponent<TankerTravel>().Stage = _stage;

				// A player who falls out of the map (overboard on the decks) is put back here.
				if ( LevelPieces.FallLimit( LevelPieces.Combine( new[] { mesh, propsMesh } ) ) is { } limit )
				{
					var guard = world.AddComponent<Mgs2FallGuard>();
					guard.Limit = (Backdrop.HasSea( mesh.BoundsMin.Y ) ? MathF.Max( limit, Backdrop.WaterlineY ) : limit) * Units.Scale;   // MGS2 Y is s&box up
					guard.Home = spawn.WorldPosition;
					AddDeckEdges( world );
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
			var feet = new Vector3( at.X, at.Y, at.Z );
			// These sentries fill the entire catwalk with the player hull. Use the
			// adjoining landing for stationary guards only, leaving patrols intact.
			if ( s.Patrol is null )
			{
				if ( _stage == "w01f" && (feet - new Vector3( 403.54f, 728.35f, 0 )).Length < 1 )
					feet = new Vector3( 411, 759, feet.z );
				else if ( _stage == "w02a" && (feet - new Vector3( -452.76f, 295.28f, -275.59f )).Length < 1 )
					feet = new Vector3( -430, 254, feet.z );
				else if ( _stage == "w02a" && (feet - new Vector3( -19.69f, -216.54f, -354.33f )).Length < 1 )
					feet = new Vector3( 0, -216, feet.z );
			}
			go.WorldPosition = feet;
			go.WorldRotation = Mgs2SoldierPatrol.SoldierFacing( s.Yaw );
			var renderer = go.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			renderer.UseAnimGraph = false;
			renderer.PlayAnimationsInEditorScene = true;
			renderer.Sequence.Name = SoldierModel.Stand;
			go.AddComponent<ModelCollider>().Model = model;
			var guard = go.AddComponent<Mgs2SoldierPatrol>();
			guard.Hearing = s.Hearing * Units.Scale;
			if ( s.Patrol is { } route )
			{
				guard.SetRoute( route, s.Feet, s.Yaw );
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
				var clouds = Backdrop.Clouds( _mount.Files! );
				const int size = 512;
				var px = Backdrop.SkyPixels( clouds, size, Backdrop.Riverbanks( _mount.Files! ) );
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
			const string shader = "shaders/tanker_sea.shader";
			bool animated = FileSystem.Mounted.FileExists( shader + "_c" ) && Shader.Load( shader ) is { IsError: false };
			var model = _mount.PropModels.GetOrAdd( "backdrop:sea", key =>
			{
				const float half = 25600;    // twice the fog distance
				const float tiles = half * 2 / TankerSea.Period;
				float z = Units.ToSbox( new System.Numerics.Vector3( 0, Backdrop.WaterlineY, 0 ) ).Z;
				var n = Vector3.Up; var t = ModelFactory.TangentFor( n );
				var v = new System.Collections.Generic.List<SimpleVertex>
				{
					new( new Vector3( -half, -half, z ), n, t, new Vector2( 0, 0 ) ),
					new( new Vector3( half, -half, z ), n, t, new Vector2( tiles, 0 ) ),
					new( new Vector3( half, half, z ), n, t, new Vector2( tiles, tiles ) ),
					new( new Vector3( -half, half, z ), n, t, new Vector2( 0, tiles ) ),
				};
				var waves = FileIndex.ResolveTexture( _mount.Files!, "wave06.bmp.ctxr" );
				var tex = waves is null ? null : CtxrTextureLoader.LoadFile( _mount.Files!, waves, out _, Backdrop.Waves );
				tex ??= Texture.Create( 1, 1, ImageFormat.RGBA8888 ).WithName( "mgs2tanker/backdrop_sea" )
					.WithData( new byte[] { (byte)Backdrop.Sea.R, (byte)Backdrop.Sea.G, (byte)Backdrop.Sea.B, 255 } ).Finish();
				var mat = Material.Create( "mgs2tanker/backdrop_sea.vmat", animated ? shader : "complex", true );
				mat.Set( "Color", tex );
				if ( animated )
				{
					var strip = Backdrop.Reflection( Backdrop.Riverbanks( _mount.Files! ), 2048, 128 );
					mat.Set( "Shoreline", Texture.Create( 2048, 128, ImageFormat.RGBA8888 )
						.WithName( "mgs2tanker/shoreline" ).WithData( strip ).WithMips().Finish() );
				}
				else
				{
					mat.Set( "Normal", ModelFactory.FlatNormal.Value );
					mat.Set( "AmbientOcclusion", Texture.White );
				}
				mat.SetFeature( "F_RENDER_BACKFACES", 1 );   // seen from above whichever way the quad winds
				var mesh = new Mesh( mat, MeshPrimitiveType.Triangles );
				mesh.CreateVertexBuffer( v.Count, v );
				mesh.CreateIndexBuffer( 6, new System.Collections.Generic.List<int> { 0, 2, 1, 0, 3, 2 } );
				mesh.Bounds = BBox.FromPoints( v.Select( x => x.position ) );
				return Model.Builder.WithName( "mgs2tanker/backdrop_sea" ).AddMesh( mesh ).Create();
			} );
			var sea = new GameObject( true, "sea" ) { Parent = world };
			sea.AddComponent<ModelRenderer>().Model = model;
			if ( !animated ) sea.AddComponent<TankerSea>();
			Log.Info( $"Map {_stage}: sea shader active={animated}" );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Map {_stage}: no backdrop: {e.Message}" );
		}
	}

	void AddLights( GameObject world )
	{
		var ambient = new GameObject( true, "ambient" ) { Parent = world };
		var fill = ambient.AddComponent<AmbientLight>();
		fill.Color = Color.White;

		var lt = StageLights.For( _mount.Files!, _stage, m => Log.Warning( m ) );
		if ( lt is null ) return;
		// Retain the painted shading and restore a portion of the local light tint.
		var tint = LightPlan.Ambient( lt );
		float Mix( float c ) => 0.57f + 0.32f * Math.Clamp( c, 0, 1 );
		fill.Color = new Color( Mix( tint.X ), Mix( tint.Y ), Mix( tint.Z ) );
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
			// The textures already contain painted light. Reserve headroom where cabin lamps overlap.
			float gain = _stage switch
			{
				"w01b" => 0.28f,
				"w01d" => 0.52f,
				"w01e" => 0.35f,
				"w00a" or "w00b" or "w00c" => 0.68f,
				_ => 0.80f
			};
			light.LightColor = new Color( l.Color.X * gain, l.Color.Y * gain, l.Color.Z * gain );
			light.Shadows = false;
			n++;
		}
		Log.Info( $"Map {_stage}: {n} stage lamps placed" );
	}


	// These exits lead into unloaded areas. Stop at the open edges of their
	// floors without blocking the nearby interior doors or the stairs.
	void AddDeckEdges( GameObject world )
	{
		void Edge( float x0, float y0, float x1, float y1, float z )
		{
			var go = new GameObject( true, "deck edge" ) { Parent = world, IsStatic = true };
			go.WorldPosition = new Vector3( (x0+x1)/2, (y0+y1)/2, z+38 );
			go.AddComponent<BoxCollider>().Scale = new Vector3( MathF.Abs(x1-x0)+2, MathF.Abs(y1-y0)+2, 80 );
		}

		foreach ( int side in new[] { -1, 1 } )
		{
			if ( _stage == "w00a" )
			{
				// The upper hatch has only a short landing behind the sliding panel.
				Edge( side*354, 354, side*470, 354, 118 );
				Edge( side*354, 433, side*470, 433, 118 );
				Edge( side*354, 354, side*354, 433, 118 );
			}
			if ( _stage == "w01a" )
			{
				Edge( side*387, 435, side*465, 435, 0 );
				// The two corridor door aprons stop 40 inches beyond the door.
				Edge( side*315, 157, side*394, 157, 0 );
				Edge( side*315, 157, side*315, 205, 0 );
				Edge( side*394, 157, side*394, 205, 0 );
				Edge( side*268, 205, side*315, 205, 0 );
			}
			if ( _stage == "w01f" )
			{
				// The stairhead meets an unloaded corridor of Deck B.
				Edge( side*149, 398, side*149, 550, 118 );
			}
			if ( _stage == "w01e" )
			{
				// The open inner edges of the bridge wings, above the missing lower deck.
				Edge( side*197, 276, side*197, 472, 472 );
				Edge( side*197, 276, side*276, 276, 472 );
				Edge( side*236, 472, side*236, 598, 472 );
				Edge( side*197, 472, side*236, 472, 472 );
			}
		}
		if ( _stage == "w02a" ) Edge( -700, 1360, -610, 1360, -197 );
		if ( _stage == "w01f" )
		{
			Edge( 382, 434, 470, 434, 0 );
			Edge( -351, 204, -351, 284, 0 );
		}
		// Each hold includes a partial preview of the next one beyond
		// its outer bulkhead. The full room loads from the inner hatch.
		if ( _stage is "w04a" or "w04b" )
		{
			Edge( -530, 1119, 530, 1119, -669 );
			Edge( -530, 1119, 530, 1119, -354 );
		}
		if ( _stage is "w04b" or "w04c" )
		{
			Edge( -530, -174, 530, -174, -669 );
			Edge( -530, -174, 530, -174, -354 );
		}
		if ( _stage == "w00b" ) Edge( 39, 567, 79, 567, 472 );
		if ( _stage == "w01e" )
		{
			Edge( 39, 510, 79, 510, 472 );
			Edge( 39, 510, 39, 622, 472 );
			Edge( 79, 510, 79, 622, 472 );
		}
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

		// Keep the far leaf of each hold airlock closed over the unloaded adjoining hold.
		// The near leaf still opens and triggers travel.
		if ( p.Door && (
			((_stage is "w04a" or "w04b") && MathF.Abs( at.Y - 1120.1f ) < 2) ||
			((_stage is "w04b" or "w04c") && MathF.Abs( at.Y + 175.2f ) < 2)) )
			p = p with { DoorKind = DoorKind.None };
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
