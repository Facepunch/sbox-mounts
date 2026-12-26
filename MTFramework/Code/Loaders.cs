using System;
using DeadRising.Formats;
using DeadRising.Formats.Audio;
using DeadRising.Formats.Export;
using DeadRising.Formats.Models;
using DeadRising.Formats.Textures;

namespace DeadRising.Mount;

/// <summary>
/// A loader whose decode failures stay local: it logs "{Path}: {message}" and yields nothing,
/// so one bad file never takes down the scene or the rest of the mount.
/// </summary>
abstract class SafeLoader : ResourceLoader<GameMount>
{
	protected sealed override object Load()
	{
		try
		{
			return Build();
		}
		catch ( Exception e )
		{
			Log.Warning( $"{Path}: {e.Message}" );
			return null;
		}
	}

	protected abstract object Build();
}

sealed class TextureLoader( string file ) : SafeLoader
{
	protected override object Build()
	{
		var data = Host.ReadEntry( file );
		if ( data is null ) return null;
		var img = TexFile.Read( data, file );
		// The game's own mip chain, decoded level by level as s&box asks for it.
		return Texture.Create( img.Width, img.Height, ImageFormat.RGBA8888 )
			.WithName( Path )
			.WithMipSource( img.MipCount, request =>
			{
				foreach ( var mip in request )
				{
					var px = TexFile.ToRgba( img, mip.Level );
					var dst = mip.Data;
					for ( int y = 0; y < mip.Height; y++ )
					for ( int x = 0; x < mip.Width; x++ )
					{
						var c = px[y * mip.Width + x];
						int o = y * mip.RowPitch + x * 4;
						dst[o] = c.R; dst[o + 1] = c.G; dst[o + 2] = c.B; dst[o + 3] = c.A;
					}
				}
			} )
			.Finish();
	}
}

/// <summary>A game model, with collision unless it is a sky.</summary>
sealed class ModelLoader( string file ) : SafeLoader
{
	protected override object Build()
	{
		return BuildModel( Host, file, Path, null );
	}

	internal static Model BuildModel( GameMount host, string file, string path, StageFaces faces )
	{
		var mod = host.Mod( file );
		var g = host.Geometry( file );
		if ( mod is null || g is null ) return null;
		var builder = Model.Builder.WithName( path );
		int drawn = 0;
		foreach ( var part in g.Parts )
		{
			if ( part.Indices.Length == 0 ) continue;
			var material = host.MaterialFor( mod, file, part.MaterialIndex, part.HasUv2 );
			if ( material is null ) continue;   // not drawn by the game as a surface; its triangles still collide
			var indices = part.Indices;
			if ( faces is not null && mod.Materials[part.MaterialIndex].Textures.TryGetValue( TextureSlot.Color, out var texture ) )
				indices = faces.Filter( part, texture, StageMaterials.ObjectMode( mod.Materials[part.MaterialIndex] ) );
			if ( indices.Length == 0 ) continue;
			var verts = new Vertex[part.Vertices.Length];
			var min = new Vector3( float.MaxValue );
			var max = new Vector3( float.MinValue );
			for ( int i = 0; i < verts.Length; i++ )
			{
				var v = part.Vertices[i];
				var p = V( v.Position );
				verts[i] = new Vertex
				{
					Position = p,
					Normal = V( v.Normal ),
					Tangent = new Vector4( 1, 0, 0, 1 ),
					TexCoord0 = new Vector4( v.Uv.X, v.Uv.Y, 0, 0 ),
					TexCoord1 = new Vector4( v.Uv2.X, v.Uv2.Y, 0, 0 ),
					Color = Color32.White,
				};
				min = Vector3.Min( min, p );
				max = Vector3.Max( max, p );
			}
			var mesh = new Sandbox.Mesh( material );
			mesh.CreateVertexBuffer( verts.Length, Vertex.Layout, verts.AsSpan() );
			mesh.CreateIndexBuffer( indices.Length, indices.AsSpan() );
			mesh.Bounds = new BBox( min, max );
			builder.AddMesh( mesh );
			drawn++;
		}

		if ( !IsSky( file ) && g.CollisionIndices.Length > 0 )
			builder.AddCollisionMesh( g.CollisionPositions.Select( V ).ToArray().AsSpan(), g.CollisionIndices.AsSpan() );

		return builder.Create();
	}

	internal static bool IsSky( string file ) => System.IO.Path.GetFileNameWithoutExtension( file ).StartsWith( "sky", StringComparison.Ordinal );

	internal static Vector3 V( System.Numerics.Vector3 v ) => new( v.X, v.Y, v.Z );
}

sealed class MusicLoader( string rel ) : SafeLoader
{
	protected override object Build()
	{
		var clip = AstlFile.Decode( Host.ReadLoose( rel ), System.IO.Path.GetFileNameWithoutExtension( rel ) );
		return SoundFile.FromWav( Path, WavWriter.ToBytes( clip ), null );
	}
}

sealed class ClipLoader( string bank, bool archived, int number ) : SafeLoader
{
	protected override object Build()
	{
		var clip = Host.Clip( bank, archived, number );
		return clip is null ? null : SoundFile.FromWav( Path, WavWriter.ToBytes( clip ), null );
	}
}

/// <summary>A mall area (or every area) as a walkable scene. Stage models share world space, so no placement is applied.</summary>
sealed class AreaSceneLoader( IReadOnlyList<MallArea> areas, string title ) : SceneLoader<GameMount>
{
	protected override void BuildScene()
	{
		// A loader can be reused on return visits. Keep triangles only for this build.
		var floors = new FloorIndex();
		// The flyover contains several city-sized backdrops and no AI. Avoid
		// generating navigation tiles across the distant, disconnected terrain.
		if ( title == "stage8" ) Game.ActiveScene.NavMesh.IsEnabled = false;
		AddEnvironment();
		var standable = new List<StageGeometry>();
		var start = StageSpawn.Start( areas.Select( a => a.Id ) );   // the roof's helipad: no floor search needed
		var skyArea = SkyPlacement.Choose( areas.Where( a => a.Models.Any( ModelLoader.IsSky ) ).Select( a => a.Id ) );   // one dome per scene
		var standIns = StandInsOf( areas );
		var faces = new StageFaces();
		foreach ( var area in areas )
		{
			var areaObject = new GameObject( true, area.Id );
			foreach ( var file in area.Models )
			{
				if ( ModelLoader.IsSky( file ) && area.Id != skyArea ) continue;
				if ( standIns.Contains( file ) ) continue;
				Model model;
				try
				{
					// Only the combined scene owns this filter. A standalone model
					// still needs all of its faces when loaded from the browser.
					model = ModelLoader.IsSky( file ) ? Model.Load( Host.ModelPath( file ) )
						: ModelLoader.BuildModel( Host, file, $"{title}/{file}.vmdl", faces );
				}
				catch ( Exception e )
				{
					Log.Warning( $"{file}: {e.Message}" );
					continue;
				}
				if ( model is null || model.IsError ) continue;
				var go = new GameObject( areaObject, true, System.IO.Path.GetFileNameWithoutExtension( file ) );
				var renderer = go.AddComponent<ModelRenderer>();
				renderer.Model = model;
				if ( ModelLoader.IsSky( file ) )
				{
					renderer.RenderType = ModelRenderer.ShadowRenderType.Off;   // the dome only shows the area's sky image
					var dome = go.AddComponent<SkyDome>();
					try
					{
						if ( Host.Geometry( file ) is { } sky ) { dome.BoundsMin = ModelLoader.V( sky.BoundsMin ); dome.BoundsMax = ModelLoader.V( sky.BoundsMax ); }
					}
					catch ( Exception e )
					{
						Log.Warning( $"{file}: {e.Message}" );
					}
					continue;
				}
				var collider = go.AddComponent<ModelCollider>();
				collider.Model = model;
				collider.Static = true;
				try
				{
					if ( Host.Geometry( file ) is { } g )
					{
						floors.Add( g );
						if ( start is null ) standable.Add( g );
					}
				}
				catch ( Exception e )
				{
					Log.Warning( $"{file}: {e.Message}" );
				}
				Host.Release( file );
			}
		}

		// The game's opening spot (the roof's helipad) when the roof is loaded; otherwise where the main area stands its zombies.
		var spawn = new GameObject( true, "Spawn" );
		var at = start ?? AuthoredSpawn( standable, floors ) ?? StageSpawn.Pick( standable );
		spawn.WorldPosition = at is { } p ? new Vector3( p.X, p.Y, p.Z ) : Vector3.Zero;
		// Face down the maintenance tunnel instead of across it at the side wall.
		if ( title == "stage6" ) spawn.WorldRotation = Rotation.From( 0, 90, 0 );
		spawn.AddComponent<SpawnPoint>();
		var arrivals = spawn.AddComponent<SectionArrival>();
		arrivals.Section = title;
		// Use the destination geometry to settle cross-section entries. The
		// originating section can have only a low detail stand-in at this spot.
		var local = areas.Select( area => area.Id ).ToHashSet();
		if ( local.Contains( "s230" ) && local.Contains( "s231" ) ) spawn.AddComponent<WarehouseView>();
		foreach ( var from in Host.AreaIds )
		{
			if ( local.Contains( from ) || Host.ReadEntry( AreaDoors.FileFor( from ) ) is not { } bytes ) continue;
			try
			{
				foreach ( var entry in AreaDoors.Parse( System.Text.Encoding.UTF8.GetString( bytes ), from ) )
				{
					var door = AreaDoors.ForSection( entry, Host.AreaIds );
					if ( !local.Contains( door.To ) ) continue;
					var raw = AreaDoors.ArrivalPosition( door );
					arrivals.Requested.Add( ModelLoader.V( raw ) );
					arrivals.Supported.Add( ModelLoader.V( floors.Arrival( raw ) ) );
				}
			}
			catch ( Exception e ) { Log.Warning( $"Door arrivals from {from} could not be read. {e.Message}" ); }
		}
		if ( at is null ) Log.Warning( $"{title}: no floor found for a spawn point" );
		AddDoors( floors );
		AddItems();
		AddZombies( floors );
		AddSurvivors( floors );
		AddSounds();
	}

	/// <summary>
	/// The survivors whose spot is in this section, each where it waits for rescue, standing in the upright idle with
	/// its feet on the floor. Which way the game faces them isn't in their markers, so they all face the same way.
	/// </summary>
	void AddSurvivors( FloorIndex floors )
	{
		var here = Host.SurvivorPlacements.Where( s => areas.Any( a => a.Id == s.Area ) ).ToList();
		if ( here.Count == 0 ) return;
		var survivorsObject = new GameObject( true, "Survivors" );
		int placed = 0, stiff = 0;
		foreach ( var s in here )
		{
			var model = Model.Load( Host.ModelPath( s.Path ) );
			if ( model is null || model.IsError ) { Log.Warning( $"{s.Path}: can't load this survivor" ); continue; }
			var go = new GameObject( survivorsObject, true, $"Survivor {s.Npc}" );
			var feet = floors.Settle( CoordinateSystem.MtToSbox( s.Stand ), null );
			go.WorldPosition = ModelLoader.V( feet ) + Vector3.Down * (s.Lift / 2.54f);
			var renderer = go.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			renderer.UseAnimGraph = true;
			renderer.Animation.Graph = Sandbox.Animation.Graph.Load( $"{Host.ModelPath( s.Path )}/{ZombieModelLoader.Graph}" );
			if ( renderer.Animation.Graph is null ) stiff++;
			go.AddComponent<ZombieIdle>().Rate = 1;
			placed++;
		}
		Log.Info( $"{title}: {placed} of {here.Count} survivors placed, {stiff} without their idle" );
	}

	/// <summary>
	/// Each area's own sounds where its sound layout puts them, playing whenever someone is near (see
	/// <see cref="AreaSound"/>). Zones that wait on a story condition are left out.
	/// </summary>
	void AddSounds()
	{
		var soundsObject = new GameObject( true, "Sounds" );
		int placed = 0, zones = 0, missing = 0;
		foreach ( var area in areas )
		{
			var number = area.Id[1..];
			var data = Host.ReadEntry( $"sound/se/seg{number}.seg" );
			if ( data is null ) continue;
			IReadOnlyList<SoundZone> layout;
			try { layout = SoundZones.Parse( data ); }
			catch ( Exception e ) { Log.Warning( $"{area.Id}: sound layout: {e.Message}" ); continue; }
			var bank = $"sound/se/{SoundZones.Bank( number )}";
			var requests = Host.Requests( bank );
			var clips = Host.ClipNumbers( bank );
			GameObject areaObject = null;
			foreach ( var z in SoundZones.Plays( layout, SoundZones.StartHour ) )
			{
				zones++;
				if ( SoundZones.Cue( z, requests, clips ) is not { } cue ) { missing++; continue; }
				areaObject ??= new GameObject( soundsObject, true, area.Id );
				var go = new GameObject( areaObject, true, $"Sound {z.Cue}" );
				go.WorldPosition = ModelLoader.V( CoordinateSystem.MtToSbox( z.Center ) );
				var sound = go.AddComponent<AreaSound>();
				sound.Clip = Host.ClipPath( bank, cue.Clip );
				sound.Volume = cue.Volume / 100f;
				sound.Seed = StableSeed( area.Id ) ^ (placed * 7919);
				placed++;
			}
		}
		// A zone naming a blank cue, or a clip its bank lacks, is silent in the game too (see SoundZones.Cue).
		Log.Info( $"{title}: {placed} of {zones} area sounds placed, {missing} silent (their cue or clip isn't in the bank)" );
	}

	/// <summary>Where the main area (the lowest numbered with zombies) stands them: floor the game itself uses.</summary>
	System.Numerics.Vector3? AuthoredSpawn( IReadOnlyList<StageGeometry> models, FloorIndex floors )
	{
		foreach ( var area in areas.OrderBy( a => a.Id, StringComparer.Ordinal ) )
		{
			var data = Host.ReadEntry( EnemyLayouts.FileFor( area.Id ) );
			if ( data is null ) continue;
			try { return StageSpawn.FromLayout( EnemyLayouts.Parse( data ), floors, models ); }
			catch ( Exception e ) { Log.Warning( $"{EnemyLayouts.FileFor( area.Id )}: {e.Message}" ); }
		}
		return null;
	}

	/// <summary>
	/// The area's zombies in its normal state, scattered over the game's spawn spaces with a fixed seed, stood on
	/// the nearest floor, each wearing one of the kits' looks and playing its kit's standing idle (each a little
	/// faster or slower, so the crowd drifts out of step). While the game runs they wander (see <see cref="ZombieWalk"/>).
	/// </summary>
	void AddZombies( FloorIndex floors )
	{
		var looks = Host.ZombieLooks;
		if ( looks.Count == 0 ) return;
		var zombiesObject = new GameObject( true, "Zombies" );
		var loaded = new Dictionary<string, Model>( StringComparer.Ordinal );
		int placed = 0, expected = 0, stiff = 0, voiced = 0;
		foreach ( var area in areas )
		{
			var data = Host.ReadEntry( EnemyLayouts.FileFor( area.Id ) );
			if ( data is null ) continue;
			EnemyLayout layout;
			IReadOnlyList<ZombieSpawn> spawns;
			try
			{
				layout = EnemyLayouts.Parse( data );
				spawns = EnemyLayouts.Place( layout, StableSeed( area.Id ) );
			}
			catch ( Exception e ) { Log.Warning( $"{EnemyLayouts.FileFor( area.Id )}: {e.Message}" ); continue; }
			var areaObject = new GameObject( zombiesObject, true, area.Id );
			expected += spawns.Count;
			for ( int i = 0; i < spawns.Count; i++ )
			{
				var z = spawns[i];
				var path = looks[(int)((uint)(StableSeed( area.Id ) ^ (i * 2654435761u)) % (uint)looks.Count)];
				if ( !loaded.TryGetValue( path, out var model ) )
				{
					model = Model.Load( Host.ModelPath( path ) );
					if ( model is { IsError: true } ) model = null;
					loaded[path] = model;
				}
				if ( model is null ) continue;
				var go = new GameObject( areaObject, true, $"Zombie {System.IO.Path.GetFileNameWithoutExtension( path )}" );
				float? fix = z.HeightFix is { } y ? CoordinateSystem.MtToSbox( z.Position with { Y = y } ).Z : null;
				var centre = CoordinateSystem.MtToSbox( layout.Spaces[z.Space].Centre );
				var feet = floors.CrowdPoint( CoordinateSystem.MtToSbox( z.Position ), fix, centre );
				go.WorldPosition = ModelLoader.V( feet );   // the idle stands the model's origin on the ground
				var r = ItemLayouts.Rotation( new System.Numerics.Vector3( 0, z.Yaw, 0 ) );
				go.WorldRotation = new Rotation( r.X, r.Y, r.Z, r.W );
				var renderer = go.AddComponent<SkinnedModelRenderer>();
				renderer.Model = model;
				renderer.UseAnimGraph = true;
				renderer.Animation.Graph = Sandbox.Animation.Graph.Load( $"{Host.ModelPath( path )}/{ZombieModelLoader.Graph}" );
				if ( renderer.Animation.Graph is null ) stiff++;
				go.AddComponent<ZombieIdle>().Rate = 0.85f + 0.3f * ((uint)(StableSeed( area.Id ) * 31 + i * 40503) % 1000u) / 1000f;
				if ( WalkSpeed( path ) is { } speed )
				{
					var walker = go.AddComponent<ZombieWalk>();
					walker.Speed = speed;
					walker.Seed = StableSeed( area.Id ) ^ (i * 7919);
					walker.Home = go.WorldPosition;
				}
				if ( ZombieKits.TryParseLookPath( path, out var kitMod, out _ ) && Host.Moans( kitMod ) is [var rest, var chase] && rest.Length > 0 )
				{
					var moan = go.AddComponent<ZombieMoan>();
					moan.Rest = [.. rest.Select( m => m.Clip )];
					moan.RestVolume = [.. rest.Select( m => m.Volume )];
					moan.Chase = [.. chase.Select( m => m.Clip )];
					moan.ChaseVolume = [.. chase.Select( m => m.Volume )];
					moan.Seed = StableSeed( area.Id ) ^ (i * 104729);
					voiced++;
				}
				placed++;
			}
		}
		foreach ( var mod in looks.Select( l => ZombieKits.TryParseLookPath( l, out var m, out _ ) ? m : null ).Distinct() )
			if ( mod is not null ) Host.Release( mod );
		Log.Info( $"{title}: {placed} of {expected} zombies placed, {stiff} without their idle, {voiced} with a voice" );
	}

	readonly Dictionary<string, float?> _walkSpeeds = new( StringComparer.Ordinal );

	/// <summary>How fast a look's kit shambles (inches a second at normal playback); null if it has no walk.</summary>
	float? WalkSpeed( string look )
	{
		if ( !ZombieKits.TryParseLookPath( look, out var mod, out _ ) ) return null;
		if ( _walkSpeeds.TryGetValue( mod, out var known ) ) return known;
		float? speed = null;
		if ( Host.Walk( mod ) is { FrameCount: > 1 } walk && walk.Travel().Length() > 1 )
			speed = walk.Travel().Length() / ((walk.FrameCount - 1) / ZombieModelLoader.FrameRate) / CoordinateSystem.CentimetresPerInch;
		return _walkSpeeds[mod] = speed;
	}

	/// <summary>A seed from the area's name that doesn't change between runs (string.GetHashCode does).</summary>
	static int StableSeed( string s )
	{
		uint h = 2166136261;
		foreach ( var c in s ) h = (h ^ c) * 16777619;
		return (int)h;
	}

	/// <summary>
	/// The objects the game places in each area at the start of the story: benches, plants, shelves, goods and the
	/// rest. They stand where the game puts them and block the way, but don't move yet.
	/// </summary>
	void AddItems()
	{
		var itemsObject = new GameObject( true, "Items" );
		int placed = 0, unmodelled = 0;
		var loaded = new Dictionary<string, Model>( StringComparer.Ordinal );
		foreach ( var area in areas )
		{
			var file = ItemLayouts.FileFor( area.Id );
			var data = Host.ReadEntry( file );
			if ( data is null ) continue;
			IReadOnlyList<PlacedItem> items;
			try { items = ItemLayouts.Parse( System.Text.Encoding.UTF8.GetString( data ) ); }
			catch ( Exception e ) { Log.Warning( $"{file}: {e.Message}" ); continue; }
			var areaObject = new GameObject( itemsObject, true, area.Id );
			foreach ( var item in items )
			{
				var path = ItemLayouts.ModelFor( item, Host.HasEntry );
				if ( path is null ) { unmodelled++; continue; }
				if ( !loaded.TryGetValue( path, out var model ) )
				{
					model = Model.Load( Host.ModelPath( path ) );
					if ( model is { IsError: true } ) model = null;
					loaded[path] = model;
					Host.Release( path );
				}
				if ( model is null ) { unmodelled++; continue; }
				var go = new GameObject( areaObject, true, item.ClassName );
				go.WorldPosition = ModelLoader.V( CoordinateSystem.MtToSbox( item.Position ) );
				var r = ItemLayouts.Rotation( item.Angle );
				go.WorldRotation = new Rotation( r.X, r.Y, r.Z, r.W );
				go.AddComponent<ModelRenderer>().Model = model;
				var collider = go.AddComponent<ModelCollider>();
				collider.Model = model;
				collider.Static = true;
				placed++;
			}
		}
		Log.Info( $"{title}: {placed} items placed, {unmodelled} without a model" );
	}

	/// <summary>The game's doors out of each area: to an area of this scene they move the player, otherwise they load its section.</summary>
	void AddDoors( FloorIndex floors )
	{
		var here = new HashSet<string>( areas.Select( a => a.Id ), StringComparer.Ordinal );
		var doorsObject = new GameObject( true, "Doors" );
		int count = 0, travel = 0;
		foreach ( var area in areas )
		{
			var data = Host.ReadEntry( AreaDoors.FileFor( area.Id ) );
			if ( data is null ) continue;
			IReadOnlyList<AreaDoor> doors;
			try { doors = AreaDoors.Parse( System.Text.Encoding.UTF8.GetString( data ), area.Id ); }
			catch ( Exception e ) { Log.Warning( $"{AreaDoors.FileFor( area.Id )}: {e.Message}" ); continue; }
			foreach ( var entry in doors )
			{
				var d = AreaDoors.ForSection( entry, Host.AreaIds );
				if ( !Host.AreaIds.Contains( d.To ) ) continue;   // a story-only variant of the area
				var zone = AreaDoors.Zone( d );
				var go = new GameObject( doorsObject, true, $"{d.From} to {d.To}" );
				go.WorldPosition = ModelLoader.V( zone.Centre );
				var door = go.AddComponent<SectionDoor>();
				door.To = d.To;
				door.TargetScene = here.Contains( d.To ) ? "" : Host.MountPath( $"scenes/{AreaDoors.SectionOf( d.To )}.scene" );
				door.Centre = ModelLoader.V( zone.Centre );
				door.HalfX = zone.HalfX;
				door.HalfY = zone.HalfY;
				door.Radius = zone.Radius;
				door.ByButton = d.ByButton;
				var arrival = AreaDoors.ArrivalPosition( d );
				door.ArrivePosition = ModelLoader.V( here.Contains( d.To ) ? floors.Arrival( arrival ) : arrival );
				door.ArriveYaw = AreaDoors.ArrivalYaw( d );
				count++;
				if ( door.TargetScene != "" ) travel++;
			}
		}
		Log.Info( $"{title}: {count} doors, {travel} of them to other sections" );
	}

	/// <summary>
	/// Models that only stand in for another area of the same scene (see <see cref="StandIns"/>). Decodes each model
	/// once for its footprint and lets the decode go, so the check never holds the whole scene decoded.
	/// </summary>
	HashSet<string> StandInsOf( IReadOnlyList<MallArea> areas )
	{
		if ( areas.Count < 2 ) return new HashSet<string>();
		var footprints = new List<Footprint>();
		foreach ( var area in areas )
		{
			foreach ( var file in area.Models )
			{
				if ( ModelLoader.IsSky( file ) ) continue;
				try
				{
					if ( Host.Mod( file ) is { } mod )
						footprints.Add( Footprint.Of( file, area.Id, mod.Meshes.SelectMany( m => m.Vertices.Positions ) ) );
				}
				catch ( Exception e )
				{
					Log.Warning( $"{file}: {e.Message}" );
				}
				Host.Release( file );
			}
		}
		var found = StandIns.Find( footprints );
		if ( found.Count > 0 ) Log.Info( $"{title}: leaving out {found.Count} stand-in models: {string.Join( ", ", found.Select( System.IO.Path.GetFileNameWithoutExtension ) )}" );
		return new HashSet<string>( found, StringComparer.Ordinal );
	}

	static void AddEnvironment()
	{
		var sun = new GameObject( true, "Sun" );
		sun.WorldRotation = Rotation.From( new Angles( 50, -30, 0 ) );
		var light = sun.AddComponent<DirectionalLight>();
		light.LightColor = new Color( 0.94f, 0.98f, 1f );
		light.Shadows = true;

		// The stage is unlit (its lighting is baked); the sun and ambient light only the player and props.
		// The sky is the area's own dome (sky.mod) with its daytime sky image, served as a stage model.
		var ambient = new GameObject( true, "Ambient" );
		ambient.AddComponent<AmbientLight>().Color = new Color( 0.35f, 0.35f, 0.35f );
	}
}

/// <summary>
/// Keeps an area's sky dome around the camera and inside its far plane. The game's domes are about 110,000
/// units across, far past s&box's usual far plane, which would slice them; a dome that moves with the camera
/// and is scaled to fit looks the same, as skyboxes do.
/// </summary>
public sealed class SkyDome : Component
{
	/// <summary>The dome model's bounds in s&box units; the default is a dome of radius 279,696 cm on its origin.</summary>
	[Property] public Vector3 BoundsMin { get; set; } = new( -279696f / 2.54f, -279696f / 2.54f, 0 );
	[Property] public Vector3 BoundsMax { get; set; } = new( 279696f / 2.54f, 279696f / 2.54f, 0 );

	protected override void OnPreRender()
	{
		var camera = Scene.Camera;
		if ( camera is null ) return;
		var eye = camera.WorldPosition.WithZ( camera.WorldPosition.z - 64 );
		var (origin, scale) = SkyPlacement.Place( N( BoundsMin ), N( BoundsMax ), N( eye ), camera.ZFar );
		WorldPosition = new Vector3( origin.X, origin.Y, origin.Z );
		WorldScale = scale;
	}

	static System.Numerics.Vector3 N( Vector3 v ) => new( v.x, v.y, v.z );
}
