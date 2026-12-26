using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;
using static BlakeStone.Floor;

namespace BlakeStone;

internal sealed class BlakeScene( int slot ) : SceneLoader<BlakeStoneMount>
{
	public override string Title => $"Blake Stone — {Floor.Name( slot ).ToUpperInvariant()}";
	readonly List<Resource> geometry = [];

	sealed class Sample( int id ) : ResourceLoader<BlakeStoneMount>
	{
		protected override object Load()
		{
			if ( IsShutdown || Host?.Pictures is not { } data ) return null;
			var pcm = id >= 64 ? Host.Audio.Effect( id - 64 ) : data.SoundPcm( id );
			return SoundFile.FromPcm( Path, pcm, new SoundFile.PcmOptions { Rate = 44100, Bits = 16 } );
		}
	}

	sealed class Cue( string file ) : ResourceLoader<BlakeStoneMount>
	{
		protected override object Load()
		{
			if ( IsShutdown || Host?.Pictures == null ) return null;
			if ( Application.IsHeadless ) return new SoundEvent();
			var sample = SoundFile.Load( file );
			return sample == null ? null : new SoundEvent { Sounds = [sample] };
		}
	}

	internal static void Register( MountContext context, int count, MapArchive maps )
	{
		static void Sound( MountContext context, int id )
		{
			var sample = new Sample( id );
			context.Add( ResourceType.Sound, $"sounds/{id}", sample );
			context.Add( ResourceType.GameResource, $"sounds/{id}.sound", new Cue( sample.Path ) );
		}
		for ( int i = 0; i < 58; i++ ) if ( i != 38 ) Sound( context, i );
		foreach ( int effect in AdLib.Effects ) Sound( context, 64 + effect );
		ItemPrefab.Register( context );
		ActorPrefab.Register( context );
		for ( int rank = 0; rank <= 5; rank++ )
		{
			var art = new HandTexture( rank );
			context.Add( ResourceType.Texture, $"held/{rank}", art );
			context.Add( ResourceType.Material, $"held/{rank}", new HandMaterial( art.Path ) );
			context.Add( ResourceType.Model, $"held/{rank}", new HandModel( rank, art ) );
		}
		for ( int rank = 0; rank < 5; rank++ )
		{
			var gun = new GunPrefab( rank );
			gun.Tags.Add( "weapon" );
			context.Add( ResourceType.PrefabFile, $"weapons/{rank}", gun );
		}
		var songs = new HashSet<int>();
		foreach ( var index in maps.Slots )
		{
			// BS6 slot 74 is a header without an original player start.
			if ( index >= 90 || index == 74 ) continue;
			int track = AdLib.Track( index );
			if ( songs.Add( track ) ) context.Add( ResourceType.Sound, $"music/{track}", new LevelTrack( track ) );
			context.Add( ResourceType.Scene, $"maps/{Floor.Name( index )}", new BlakeScene( index ) );
		}
		for ( int page = 0; page < count; page++ )
		{
			context.Add( ResourceType.Material, $"walls/{page:D3}", new Surface( page, false ) );
			if ( page % 2 == 1 ) context.Add( ResourceType.Material, $"shade/{page:D3}", new Surface( page, true ) );
		}

	}

	internal static Material Page( int page, bool shade = false ) =>
		Material.Load( $"mount://bstone/{(shade ? "shade" : "walls")}/{page:D3}.vmat" );

	sealed class Surface( int page, bool shade ) : ResourceLoader<BlakeStoneMount>
	{
		protected override object Load()
		{
			if ( IsShutdown || Host?.Pictures == null ) return null;
			var material = Material.Create( Path, "shaders/bstone.shader" );
			material.Set( "Color", Texture.Load( $"mount://bstone/walls/{page:D3}.vtex" ) );
			material.Set( "PageLight", shade ? 160f / 255 : 1f );
			return material;
		}
	}

	protected override void OnSceneUnloaded() => geometry.Clear();

	protected override void BuildScene()
	{
		var level = Host.Maps.Decode( slot );
		var map = new Floor( level, Host.Pictures.SpriteStart, Host.Pictures );
		var start = map.Start.Value;
		var root = new GameObject( true, Title );
		var spawn = new GameObject( root, true, "Player start" )
		{
			LocalPosition = Center( start.X, start.Y ) + Vector3.Up * 32,
			LocalRotation = Rotation.FromYaw( start.Yaw )
		};
		spawn.AddComponent<SpawnPoint>();
		root.AddComponent<AmbientLight>().Color = Color.White;
		var palette = new GameObject( root, true, "DOS palette" );
		var volume = palette.AddComponent<PostProcessVolume>();
		volume.SceneVolume = volume.SceneVolume with { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Infinite };
		var tone = palette.AddComponent<Tonemapping>();
		tone.AutoExposureEnabled = false;
		tone.Mode = Tonemapping.TonemappingMode.Linear;
		var panels = map.Faces.Where( f => f.Switch >= 0 ).ToLookup( f => f.Switch );
		map.Faces.RemoveAll( f => f.Switch >= 0 );
		root.AddComponent<ModelRenderer>().Model = BuildModel( "world", map.Faces, flats: map );
		var chunks = new Dictionary<string, PhysicsBodyBuilder>[64];
		PhysicsBodyBuilder Body( int chunk, string surface )
		{
			var group = chunks[chunk] ??= new();
			if ( !group.TryGetValue( surface, out var body ) )
				group[surface] = body = new PhysicsBodyBuilder().SetSurface( ImpactSurface( surface ) );
			return body;
		}
		for ( int i = 0; i < chunks.Length; i++ )
			Body( i, "default" ).AddBox( new Vector3( Tile * 4, Tile * 4, 8 ), new Transform( new Vector3( Tile * 4, Tile * 4, -8 ) ) );
		var parts = new WallPart[5];
		foreach ( int cell in map.Solid )
		{
			int x = cell % 64, y = cell / 64;
			int count = WallParts( level, x, y, parts );
			for ( int j = 0; j < count; j++ )
			{
				var part = parts[j];
				var half = new Vector3( part.Width, part.Depth, Height ) * .5f;
				var origin = new Vector3( x % 8 * Tile + part.X, y % 8 * Tile + part.Y, 0 );
				Body( y / 8 * 8 + x / 8, part.Surface ).AddBox( half, new Transform( origin + half ) );
			}
		}
		for ( int i = 0; i < chunks.Length; i++ )
		{
			var go = new GameObject( root, true, $"World {i}" ) { LocalPosition = new Vector3( i % 8, i / 8, 0 ) * (8 * Tile) };
			go.Tags.Add( "world" );
			var collider = go.AddComponent<PhysicsCollider>( false );
			collider.Static = true;
			collider.Physics = PhysicsGroupDescription.Create( $"bstone/{Floor.Name( slot )}/cell_{i}.vphys", [.. chunks[i].Values] );
			geometry.Add( collider.Physics );
			collider.Enabled = true;
		}
		var state = new GameObject( root, true, "Floor state" ) { NetworkMode = NetworkMode.Object };
		state.Network.Flags |= NetworkFlags.NoTransformSync;
		var world = state.AddComponent<BlakeWorld>();
		world.MapSlot = slot;
		// The engine caches this resource across sessions. Only invariant
		// placements belong to the scene template.
		foreach ( var item in Placement.Scan( level, 3 ) ) BuildStatic( world, item );
		foreach ( int cell in map.Lights )
		{
			var light = new GameObject( state, true, "Security light" )
			{
				LocalPosition = Center( cell % 64, cell / 64 ) + Vector3.Up * 2
			}.AddComponent<SecurityLight>();
			light.World = world;
			world.Lights.Add( light );
		}
		var switches = new Dictionary<int, int>();
		var fields = new Dictionary<int, int>();
		new Circuits().Connect( level, switches, fields );
		foreach ( var (cell, code) in fields )
		{
			var go = Hull( state, "Barrier", cell % 64, cell / 64 );
			var field = go.AddComponent<BlakeBarrier>();
			field.Code = code;
			field.World = world;
			field.Arc = level.Entities[cell ^ 63] == 174;
			world.Barriers.Add( field );
		}
		foreach ( int cell in map.Mechanisms )
		{
			int x = cell % 64, y = cell / 64;
			var go = Hull( state, "Mechanism", x, y );
			int tile = Level.GetCell( level.Geometry, x, y ).Value;
			go.GetComponent<BoxCollider>().Surface = ImpactSurface( WallSurface( tile ) );
			int value = Level.GetCell( level.Entities, x, y ).Value;
			if ( switches.TryGetValue( cell, out int code ) )
			{
				var sw = go.AddComponent<WallSwitch>();
				sw.World = world;
				sw.Cell = cell;
				sw.Code = code;
				sw.Darkened = tile == 57;
				world.Switches.Add( sw );
				if ( panels.Contains( cell ) )
				{
					ModelRenderer Panel( int wall )
					{
						var r = new GameObject( go, true, "Panel" ).AddComponent<ModelRenderer>();
						var sides = panels[cell].Select( f => new Face( f.X - x - .5f, f.Y - y - .5f, f.EndX - x - .5f, f.EndY - y - .5f,
							(wall - 1) * 2 + (f.Page & 1), f.Shade ) ).ToList();
						r.Model = BuildModel( $"panel_{cell}_{wall}", sides );
						r.Enabled = tile == wall;
						return r;
					}
					sw.Lit = Panel( 45 );
					sw.Dark = Panel( 57 );
				}
			}
			if ( tile == 21 ) go.AddComponent<ElevatorPanel>().World = world;
			if ( tile == 32 )
			{
				var transport = go.AddComponent<DirectTransport>();
				transport.World = world;
				transport.Icon = Floor.TransportIcon( level, cell );
			}
			if ( tile is 15 or 18 )
			{
				var machine = go.AddComponent<Concession>();
				machine.World = world;
				machine.Food = tile == 18;
				machine.Stock = (value >> 8) is 0 or 0xfc ? value & 255 : 0;
			}
			if ( value != 98 ) continue;
			go.Tags.Add( "bstone-wall" );
			var wall = go.AddComponent<Pushwall>();
			wall.World = world;
			wall.X = x;
			wall.Y = y;
			int page = (Level.GetCell( level.Geometry, x, y ).Value - 1) * 2;
			go.AddComponent<ModelRenderer>().Model = BuildModel( $"secret_{cell}", [
				new(.5f,-.5f,-.5f,-.5f,page), new(-.5f,.5f,.5f,.5f,page),
				new(.5f,.5f,.5f,-.5f,page+1,160), new(-.5f,-.5f,-.5f,.5f,page+1,160)] );
		}
		var doors = new Dictionary<int, BlakeDoor>();
		var models = new Dictionary<int, Model>();
		foreach ( var d in Door.Enumerate( level ) )
		{
			var go = Hull( state, "Door", d.X, d.Y );
			go.GetComponent<BoxCollider>().Surface = ImpactSurface( d.Style == "office" ? "wood" : "metal" );
			int page = d.Texture( Host.Pictures.SpriteStart, d.X, d.Y, d.InitialLock != null );
			if ( !models.TryGetValue( page, out var model ) )
			{
				Face face = d.Vertical ? new( 0, -.5f, 0, .5f, page ) : new( -.5f, 0, .5f, 0, page );
				models[page] = model = BuildModel( $"door_{page}", [face], true );
			}
			go.AddComponent<ModelRenderer>().Model = model;
			go.Tags.Add( "bstone-wall" );
			var door = go.AddComponent<BlakeDoor>();
			door.World = world;
			door.X = d.X;
			door.Y = d.Y;
			door.Code = d.Code;
			door.Key = d.InitialLock;
			door.SpriteStart = Host.Pictures.SpriteStart;
			world.Doors.Add( door );
			doors.Add( d.Y * 64 + d.X, door );
		}
		foreach ( var d in Door.Enumerate( level ) )
			if ( d.LinkX is >= 0 and < 64 && d.LinkY is >= 0 and < 64 )
				doors[d.Y * 64 + d.X].Linked = doors.GetValueOrDefault( d.LinkY.Value * 64 + d.LinkX.Value );
	}

	static GameObject BuildStatic( BlakeWorld world, Placement item )
	{
		var go = new GameObject( world.GameObject, true, $"Static {item.Index}" ) { LocalPosition = Center( item.X, item.Y ) + Vector3.Up * 2 };
		var obj = go.AddComponent<BlakeObject>();
		obj.World = world;
		obj.Index = item.Index;
		if ( item.Kind == StaticKind.Bonus ) world.Bonuses.Add( obj );
		if ( item.Kind != StaticKind.Block ) return go;
		world.Blockers.Add( item.Y * 64 + item.X );
		go.Tags.Add( "playerclip" );
		var box = go.AddComponent<BoxCollider>();
		box.Static = true;
		box.Scale = new Vector3( 80, 80, Height );
		box.Center = Vector3.Up * (Height / 2);
		return go;
	}

	internal static void Populate( BlakeWorld world, bool restoring )
	{
		var level = world.Areas.Map;
		var metadata = new MapParameters( level );
		int skill = world.Skill;
		if ( skill < 3 )
			foreach ( var item in Placement.Scan( level, skill, metadata, fallbackOnly: true ) )
			{
				var go = BuildStatic( world, item );
				if ( !go.NetworkSpawn( true, null ) )
				{
					world.Blockers.Remove( item.Y * 64 + item.X );
					go.Destroy();
				}
			}
		foreach ( var (cell, kind, page) in metadata.Environment( level, skill ) )
		{
			var e = new GameObject( world.GameObject, true, "Environment" )
			{
				LocalPosition = Center( cell % 64, cell / 64 ) + Vector3.Up * 2
			}.AddComponent<BlakeEnvironment>();
			e.World = world;
			e.Kind = kind;
			e.Page = page;
			if ( e.GameObject.NetworkSpawn( true, null ) ) world.EnvironmentObjects.Add( e );
			else e.GameObject.Destroy();
		}
		if ( restoring ) return;
		foreach ( var row in ActorSpawn.Scan( level, skill, metadata ) )
		{
			var actor = world.AddActor( row, Center( row.Cell % 64, row.Cell / 64 ) + Vector3.Up * 2 );
			if ( !actor.GameObject.NetworkSpawn( true, null ) ) actor.GameObject.Destroy();
		}
	}

	static Vector3 Center( int x, int y ) => new( (x + .5f) * Tile, (y + .5f) * Tile, 0 );

	static Sandbox.Surface ImpactSurface( string name ) =>
		ResourceLibrary.Get<Sandbox.Surface>( $"surfaces/{name}.surface" );

	static GameObject Hull( GameObject parent, string name, int x, int y )
	{
		var go = new GameObject( parent, true, name ) { LocalPosition = Center( x, y ) };
		var box = go.AddComponent<BoxCollider>();
		box.Scale = new Vector3( Tile, Tile, Height );
		box.Center = Vector3.Up * (Height / 2);
		return go;
	}

	Model BuildModel( string name, List<Face> faces, bool door = false, Floor flats = null )
	{
		var builder = Model.Builder.WithName( $"bstone/{Floor.Name( slot )}/{name}" );
		foreach ( var group in faces.GroupBy( f => (f.Page, f.Shade, f.Flat) ) )
		{
			var vertices = new List<Vertex>();
			var indices = new List<int>();
			BBox bounds = new() { Mins = float.MaxValue, Maxs = float.MinValue };
			foreach ( var f in group )
			{
				float z = f.Flat > 0 ? Height : 0;
				var a = new Vector3( f.X * Tile, f.Y * Tile, z );
				var b = new Vector3( f.EndX * Tile, (f.Flat == 0 ? f.EndY : f.Y) * Tile, z );
				var rise = f.Flat == 0 ? Vector3.Up * Height : new Vector3( 0, (f.EndY - f.Y) * Tile, 0 );
				var tangent = (b - a).Normal;
				var normal = Vector3.Cross( tangent, rise ).Normal;
				float u0 = door ? Inset : f.Flat == 0 ? 1 - Inset : f.EndX - f.X;
				float u1 = door ? 1 - Inset : f.Flat == 0 ? Inset : 0;
				float v0 = f.Flat == 0 ? 1 - Inset : MathF.Abs( f.EndY - f.Y );
				float v1 = f.Flat == 0 ? Inset : 0;
				int first = vertices.Count;
				vertices.Add( new Vertex( a, normal, tangent, new Vector2( u0, v0 ) ) );
				vertices.Add( new Vertex( b, normal, tangent, new Vector2( u1, v0 ) ) );
				vertices.Add( new Vertex( b + rise, normal, tangent, new Vector2( u1, v1 ) ) );
				vertices.Add( new Vertex( a + rise, normal, tangent, new Vector2( u0, v1 ) ) );
				bounds = bounds.AddPoint( a ).AddPoint( b + rise );
				indices.Add( first ); indices.Add( first + 1 ); indices.Add( first + 2 );
				indices.Add( first ); indices.Add( first + 2 ); indices.Add( first + 3 );
			}
			var key = group.Key;
			Material material;
			if ( key.Page == 255 && key.Flat != 0 )
			{
				int? index = key.Flat > 0 ? flats.CeilingColor : flats.FloorColor;
				byte grey = (byte)key.Shade;
				byte[] color = [grey, grey, grey, 255];
				if ( index.HasValue ) Host.Pictures.WriteColor( index.Value, color );
				var texture = Texture.Create( 1, 1 ).WithData( color ).Finish();
				material = Material.Create( $"bstone/{Floor.Name( slot )}/flat_{key.Flat}", "shaders/bstone.shader" );
				material.Set( "Color", texture );
				geometry.Add( texture );
				geometry.Add( material );
			}
			else material = Page( key.Page, key.Shade == 160 );
			var mesh = new Mesh( material );
			mesh.CreateVertexBuffer( vertices.Count, vertices );
			mesh.CreateIndexBuffer( indices.Count, indices );
			mesh.Bounds = bounds;
			builder.AddMesh( mesh );
		}
		var model = builder.Create();
		geometry.Add( model );
		return model;
	}
}
