using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;
using static Wolf3D.ClassicMap;

namespace Wolf3D;

internal sealed class ClassicScene( int slot, bool spear ) : SceneLoader<WolfMount>
{
	public override string Title => spear ? $"Spear of Destiny — Map {slot + 1:D2}" : $"Wolfenstein 3D — E{slot / 10 + 1}M{slot % 10 + 1}";
	readonly List<Resource> geometry = [];

	static string SurfacePath( int page ) => page < 0 ? $"flats/{-page}" : $"walls/{page:D3}";

	sealed class Sample( int id ) : ResourceLoader<WolfMount>
	{
		protected override object Load()
		{
			if ( IsShutdown || Host?.Pictures is not { } data ) return null;
			var pcm = id >= 64 ? Host.Audio.Effect( id - 64 ) : data.SoundPcm( id );
			return SoundFile.FromPcm( Path, pcm, new SoundFile.PcmOptions { Rate = 44100, Bits = 16 } );
		}
	}

	sealed class Cue( string file ) : ResourceLoader<WolfMount>
	{
		protected override object Load()
		{
			if ( IsShutdown || Host?.Pictures == null ) return null;
			if ( Application.IsHeadless ) return new SoundEvent();
			var sample = SoundFile.Load( file );
			return sample == null ? null : new SoundEvent { Sounds = [sample] };
		}
	}

	internal static void Register( MountContext context, int spriteStart, int sounds, MapArchive maps, bool sod, WolfMount owner )
	{
		for ( int page = 86; page <= (sod ? 137 : 132); page++ )
			if ( page == 86 || page >= 91 ) context.Add( ResourceType.Texture, $"hud/{page}", new HudPage( page ) );
		for ( int tier = 0; tier < 4; tier++ )
		{
			var art = new HandTexture( tier );
			context.Add( ResourceType.Texture, $"held/{tier}", art );
			context.Add( ResourceType.Material, $"held/{tier}", new HandMaterial( art.Path ) );
			context.Add( ResourceType.Model, $"held/{tier}", new HandModel( tier, art ) );
			var weapon = new WeaponPrefab( tier );
			owner.MenuEntry( weapon, "weapon" );
			context.Add( ResourceType.PrefabFile, $"weapons/{tier}", weapon );
		}
		CataloguePrefab.Register( context, sod, owner );
		var songs = new HashSet<int> { 16 };
		if ( !sod ) songs.Add( 24 );
		foreach ( int index in maps.Slots.Where( i => Supported( i ) && (!sod || i < 21) ) )
		{
			int song = Song( index, sod );
			songs.Add( song );
			context.Add( ResourceType.Scene, $"maps/{ClassicMap.Name( index, sod )}", new ClassicScene( index, sod ) );
		}
		foreach ( int song in songs ) context.Add( ResourceType.Sound, $"music/{song}", new LevelTrack( song ) );
		foreach ( int i in Enumerable.Range( 0, sounds ).Concat( (sod ? AdLib.SpearEffects.ToArray() : AdLib.Effects).Select( n => n + 64 ) ) )
		{
			var sample = new Sample( i );
			context.Add( ResourceType.Sound, $"sounds/{i}", sample );
			context.Add( ResourceType.GameResource, $"sounds/{i}.sound", new Cue( sample.Path ) );
		}
		for ( int page = 0; page < spriteStart; page++ )
			context.Add( ResourceType.Material, SurfacePath( page ), new Surface( page ) );
		context.Add( ResourceType.Material, SurfacePath( Floor ), new Surface( Floor ) );
		foreach ( int page in maps.Slots.Where( i => Supported( i ) && (!sod || i < 21) ).Select( i => Ceiling( i, sod ) ).Distinct() )
			context.Add( ResourceType.Material, SurfacePath( page ), new Surface( page ) );
		owner.ShowCatalogue();
	}

	sealed class Surface( int page ) : ResourceLoader<WolfMount>
	{
		protected override object Load()
		{
			var pictures = Host?.Pictures;
			if ( IsShutdown || pictures is null ) return null;
			int id = page;
			var texture = id >= 0 ? Texture.Load( $"mount://{Host.Ident}/{SurfacePath( id )}.vtex" )
				: Texture.Create( 1, 1 ).WithName( $"{Path}.vtex" )
					.WithPixelSource( pixels => pictures.WriteColor( -id, pixels ) ).Finish();
			var material = Material.Create( Path, "shaders/wolf3d.shader" );
			material.Set( "Color", texture );
			return material;
		}
	}

	protected override void OnSceneUnloaded() => geometry.Clear();

	protected override void BuildScene()
	{
		var map = new ClassicMap( Host.Maps.Decode( slot ), Host.Pictures.SpriteStart, spear );
		var root = new GameObject( true, Title );
		var spawn = new GameObject( root, true, "Player start" )
		{
			LocalPosition = Center( map.Start.X, map.Start.Y, 32 ),
			LocalRotation = Rotation.FromYaw( map.Start.Yaw )
		};
		spawn.AddComponent<SpawnPoint>();
		root.AddComponent<AmbientLight>().Color = Color.White;
		// Sandbox defers its adaptive AgX pass to a map's global volume.
		var palette = new GameObject( root, true, "DOS palette" );
		var volume = palette.AddComponent<PostProcessVolume>();
		volume.SceneVolume = volume.SceneVolume with { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Infinite };
		var tone = palette.AddComponent<Tonemapping>();
		tone.AutoExposureEnabled = false;
		tone.Mode = Tonemapping.TonemappingMode.Linear;
		// Snapshot-only map geometry is built locally. The fixed mechanisms and
		// pickups share one host-owned sync table. Enemies can retire independently.
		var state = new GameObject( root, true, "Floor state" )
		{
			NetworkMode = NetworkMode.Object
		};
		state.Network.Flags |= NetworkFlags.NoTransformSync;
		var world = state.AddComponent<WolfWorld>();
		world.MapSlot = slot;
		world.Spear = spear;
		world.GatlingDuration = Host.Audio.Duration( 38 );
		foreach ( var item in map.Bonuses )
		{
			var obj = new GameObject( state, true, $"Bonus {item.Id}" ) { LocalPosition = Center( item.X, item.Y, 2 ) };
			var bonus = obj.AddComponent<WolfBonus>();
			bonus.World = world;
			bonus.Item = item.Id;
			world.Bonuses.Add( bonus );
		}
		world.Planes = map.Encode();
		world.BulletColor = Nearest( Host.Pictures, 255, 255, 190 );
		world.FlashColor = Nearest( Host.Pictures, 255, 210, 120 );
		for ( int i = 0; i < 4096; i++ )
		{
			if ( !DosWorld.Spawn( map.Simulation[i + 4096], 3, out var kind, out _, spear ) ) continue;
			var def = DosWorld.Profile( kind );
			world.ActorKinds |= 1 << (int)kind;
			if ( kind == DosWorld.Kind.Schabbs ) world.ActorKinds |= 1 << (int)DosWorld.Kind.Mutant;
			if ( kind == DosWorld.Kind.Hitler ) world.ActorKinds |= 1 << (int)DosWorld.Kind.HitlerReal;
			var enemy = new GameObject( root, true, def.Name )
			{
				LocalPosition = Center( 63 - i % 64, i / 64, 2 ),
				NetworkMode = NetworkMode.Object
			};
			enemy.Network.Flags |= NetworkFlags.NoTransformSync;
			var npc = world.AddEnemy( enemy, kind, i );
			if ( def.Drop >= 0 )
			{
				var clip = new GameObject( state, true, "Enemy drop" ).AddComponent<WolfBonus>();
				clip.World = world;
				clip.Item = def.Drop;
				clip.IsDrop = true;
				npc.Loot = clip;
				world.Bonuses.Add( clip );
			}
		}

		// Batch fixed faces by material. Collision uses the source chunk boundaries independently.
		root.AddComponent<ModelRenderer>().Model = BuildModel( "world", map.Faces );
		foreach ( var group in map.Boxes.GroupBy( b => ((int)(b.X / (8 * Tile)), (int)(b.Y / (8 * Tile)), b.Z == 2) ) )
		{
			var (x, y, decor) = group.Key;
			var origin = new Vector3( x * 8 * Tile, y * 8 * Tile, 0 );
			var bodies = CollisionBodies( group, origin, spear );
			var chunk = new GameObject( root, true, $"World {x},{y}" ) { LocalPosition = origin };
			chunk.Tags.Add( "world" );
			chunk.Tags.Add( "wolf3dsolid" );
			if ( decor )
			{
				chunk.Tags.Add( "wolfdecor" );
				chunk.Tags.Add( "playerclip" ); // BaseBulletWeapon skips these movement blockers.
			}
			var collider = chunk.AddComponent<PhysicsCollider>( false );
			collider.Static = true;
			collider.Physics = PhysicsGroupDescription.Create( $"{Host.Ident}/{ClassicMap.Name( slot, spear )}/cell_{x}_{y}_{decor}.vphys", bodies );
			geometry.Add( collider.Physics );
			collider.Enabled = true;
		}

		var models = new Dictionary<int, Model>();
		foreach ( var lift in map.Elevators )
		{
			var go = TileHull( state, "Elevator switch", lift.X, lift.Y, 40, true );
			go.Tags.Add( "wolf3dsolid" );
			go.AddComponent<ElevatorSwitch>().World = world;
		}
		foreach ( var door in map.Doors )
		{
			var go = TileHull( state, "Door", door.X, door.Y, door.Page );
			var panel = new GameObject( go, true, "Panel" );
			Face face = door.Vertical ? new( 0, -0.5f, 0, 0.5f, door.Page, false ) : new( -0.5f, 0, 0.5f, 0, door.Page );
			if ( !models.TryGetValue( door.Page, out var model ) )
				models[door.Page] = model = BuildModel( $"door_{door.Page}", [face] );
			panel.AddComponent<ModelRenderer>().Model = model;
			var control = go.AddComponent<SlidingDoor>();
			control.World = world;
			world.Doors.Add( control );
			control.Panel = panel;
			control.Lock = door.Lock;
			control.Slide = (door.Vertical ? Vector3.Left : Vector3.Forward) * (door.Sign * Tile);
		}
		foreach ( var block in map.Secrets )
		{
			var go = TileHull( state, "Pushwall", block.X, block.Y, block.Page );
			if ( !models.TryGetValue( block.Page, out var model ) )
				models[block.Page] = model = BuildModel( $"secret_{block.Page}", [
				new( 0.5f, -0.5f, -0.5f, -0.5f, block.Page ),
				new( -0.5f, 0.5f, 0.5f, 0.5f, block.Page ),
				new( 0.5f, 0.5f, 0.5f, -0.5f, block.Page + 1 ),
				new( -0.5f, -0.5f, -0.5f, 0.5f, block.Page + 1 )] );
			go.AddComponent<ModelRenderer>().Model = model;
			var wall = go.AddComponent<Pushwall>();
			wall.World = world;
			wall.Origin = go.LocalPosition;
			world.Secrets.Add( wall );
		}

		foreach ( var item in map.Decorations )
		{
			var go = new GameObject( root, true, $"Decoration {item.Sprite}" ) { LocalPosition = Center( item.X, item.Y, 2 ) };
			var dressing = go.AddComponent<WolfDecoration>();
			dressing.World = world;
			dressing.Page = item.Sprite;
		}
	}

	internal static Color Nearest( VSwap pictures, int red, int green, int blue )
	{
		var pixel = new byte[4];
		var best = Color.White;
		int distance = int.MaxValue;
		for ( int i = 0; i < 256; i++ )
		{
			pictures.WriteColor( i, pixel );
			int r = pixel[0] - red, g = pixel[1] - green, b = pixel[2] - blue;
			int d = r * r + g * g + b * b;
			if ( d >= distance ) continue;
			distance = d;
			best = new Color( pixel[0] / 255f, pixel[1] / 255f, pixel[2] / 255f );
		}
		return best;
	}

	static Vector3 Center( int x, int y, float z ) => new( (x + 0.5f) * Tile, (y + 0.5f) * Tile, z );

	// VSWAP pairs differ in shading. The final eight pages are doors and jambs.
	static string WallSurface( int page, bool sod )
	{
		if ( page < 0 ) return "default";
		if ( page >= (sod ? 126 : 98) ) return "metal";
		return (page & ~1) switch
		{
			8 or 12 or 24 or 26 or 28 or 40 or 42 or 118 or 120 => "metal",
			18 or 20 or 22 or 44 or 94 => "wood",
			64 => "glass",
			_ => "default" // core concrete
		};
	}

	static List<PhysicsBodyBuilder> CollisionBodies( IEnumerable<Box> boxes, Vector3 origin, bool sod )
	{
		// SetSurface affects the entire body. Keep the same chunk and partition by surface.
		var bodies = new Dictionary<string, PhysicsBodyBuilder>();
		void Add( Box box, string material )
		{
			if ( !bodies.TryGetValue( material, out var body ) )
				bodies[material] = body = new PhysicsBodyBuilder().SetSurface( ResourceLibrary.Get<Sandbox.Surface>( $"surfaces/{material}.surface" ) );
			var half = new Vector3( box.Width, box.Depth, box.Tall ) * .5f;
			body.AddBox( half, new Transform( new Vector3( box.X, box.Y, box.Z ) + half - origin ) );
		}
		foreach ( var box in boxes )
		{
			var material = WallSurface( box.Page, sod );
			var core = box;
			// A door paints only the adjoining face metal. Partition inside the original hull.
			if ( material != "metal" && box.Jambs != 0 )
			{
				if ( (box.Jambs & 1) != 0 )
				{
					Add( core with { Width = 1 }, "metal" );
					core = core with { X = core.X + 1, Width = core.Width - 1 };
				}
				if ( (box.Jambs & 2) != 0 )
				{
					Add( core with { X = core.X + core.Width - 1, Width = 1 }, "metal" );
					core = core with { Width = core.Width - 1 };
				}
				if ( (box.Jambs & 4) != 0 )
				{
					Add( core with { Depth = 1 }, "metal" );
					core = core with { Y = core.Y + 1, Depth = core.Depth - 1 };
				}
				if ( (box.Jambs & 8) != 0 )
				{
					Add( core with { Y = core.Y + core.Depth - 1, Depth = 1 }, "metal" );
					core = core with { Depth = core.Depth - 1 };
				}
			}
			Add( core, material );
		}
		return bodies.Values.ToList();
	}

	GameObject TileHull( GameObject root, string name, int x, int y, int page, bool fixedHull = false )
	{
		var go = new GameObject( root, true, name ) { LocalPosition = Center( x, y, 0 ) };
		var box = go.AddComponent<BoxCollider>();
		box.Scale = new Vector3( Tile, Tile, Height );
		box.Center = Vector3.Up * (Height / 2);
		box.Surface = ResourceLibrary.Get<Sandbox.Surface>( $"surfaces/{WallSurface( page, spear )}.surface" );
		box.Static = fixedHull;
		return go;
	}

	Model BuildModel( string name, List<Face> faces )
	{
		var builder = Model.Builder.WithName( $"{Host.Ident}/{ClassicMap.Name( slot, spear )}/{name}" );
		foreach ( var group in faces.GroupBy( f => f.Page ) )
		{
			var material = Material.Load( $"mount://{Host.Ident}/{SurfacePath( group.Key )}.vmat" );
			var vertices = new List<Vertex>( group.Count() * 4 );
			var indices = new List<int>( group.Count() * 6 );
			BBox bounds = new() { Mins = float.MaxValue, Maxs = float.MinValue };
			foreach ( var face in group )
			{
				bool flat = face.Page < 0;
				float z = flat && face.Page != Floor ? Height : 0;
				var a = new Vector3( face.X * Tile, face.Y * Tile, z );
				var b = new Vector3( face.EndX * Tile, (flat ? face.Y : face.EndY) * Tile, z );
				var rise = flat ? new Vector3( 0, (face.EndY - face.Y) * Tile, 0 ) : Vector3.Up * Height;
				var tangent = (b - a).Normal;
				var normal = Vector3.Cross( tangent, rise ).Normal * (flat || !face.ReverseU ? 1 : -1);
				float u = face.ReverseU ? 1 - Inset : Inset;
				int first = vertices.Count;
				vertices.Add( new Vertex( a, normal, tangent, new Vector2( u, 1 - Inset ) ) );
				vertices.Add( new Vertex( b, normal, tangent, new Vector2( 1 - u, 1 - Inset ) ) );
				vertices.Add( new Vertex( b + rise, normal, tangent, new Vector2( 1 - u, Inset ) ) );
				vertices.Add( new Vertex( a + rise, normal, tangent, new Vector2( u, Inset ) ) );
				bounds = bounds.AddPoint( a ).AddPoint( b + rise );
				indices.Add( first ); indices.Add( first + 1 ); indices.Add( first + 2 );
				indices.Add( first ); indices.Add( first + 2 ); indices.Add( first + 3 );
			}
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
