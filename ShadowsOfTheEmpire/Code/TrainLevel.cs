using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	// DATA08 TxAn. 498FA0 and 408080 advance material UVs in texels.
	internal (int Picture, Vector4 Scroll) Swamp()
	{
		var group = ReadGroups().Single( g => g.Type == 0x5478416e );
		Require( group.Count == 2 && group.Stride == 116 );
		int p = objectOrigin + group.Offset;
		Require( (Big( p + 4 ) & 0x10000) != 0 && Big( p + 88 ) == 0x0700009e );
		int material = Pointer( header + 44 ) + 12 * (Big( p + 88 ) & 0xffffff);
		int descriptor = Pointer( material + 8 );
		int id = Word( descriptor + 8 );
		int width = Word( descriptor ) & 65535, height = Word( descriptor ) >> 16;
		Require( width > 0 && height > 0 && Word( material + 4 ) == 0 );
		// PcMeshes batches by picture. Never apply this scroll to a static use.
		for ( int i = 0; i < Count; i++ )
			if ( Picture( i ) == id ) Require( Pointer( Record( i ) + 36 ) == material );
		var rate = Position( p + 100, true );
		return (id, new Vector4( rate.x, rate.y, width, height ));
	}
}

internal sealed class TrainLevel : LitScene
{
	protected override Texture GetThumbnail() => Host.MissionArt( 8 );

	public override string Title => "4a. Ord Mantell – Train";
	readonly List<Resource> resources = new();
	internal TrainRoute.Definition Source;
	internal LevelData.TrainRoster Roster;
	internal LevelData.Region[] Regions;
	protected override void ReleaseScene()
	{
		Source = null;
		Roster = null;
		Regions = null;
		resources.Clear();
	}

	protected override void BuildScene()
	{
		using var data = Host.OpenData( "DATA08.DLL" );
		using var exe = Host.OpenData( "Shadows.exe" );
		Build( data, exe );
	}

	internal GameObject Build( Stream data, Stream exe )
	{
		var level = LevelData.Read( data );
		var route = level.ReadRoute( exe );
		var sectors = level.ReadRegions();
		var staged = new List<Resource>();
		exe.Position = 0;
		const string path = "sote/train";
		var meshes = new PcMeshes( level, new PcPictures( exe ), path, staged ) { Scroll = level.Swamp() };
		var world = new GameObject( true, Title ) { NetworkMode = NetworkMode.Never };
		var models = new Dictionary<int,(Model Model, PhysicsGroupDescription Physics)>();
		try
		{
			(Model, PhysicsGroupDescription) Make( string name, IEnumerable<LevelData.Part> render, IEnumerable<LevelData.Part> solid )
			{
				var model = meshes.BuildModel( name, render );
				var collisionMesh = new PcCollision( level, meshes.Units );
				collisionMesh.IndexParts( render );
				foreach ( var part in solid ) collisionMesh.AddSector( part );
				var physics = collisionMesh.Build( name + ".vphys" );
				staged.Add( physics );
				return (model, physics);
			}

			void Install( GameObject obj, (Model Model, PhysicsGroupDescription Physics) assets, bool fixedWorld )
			{
				obj.Tags.Add( "world" );
				obj.AddComponent<ModelRenderer>().Model = assets.Model;
				var collider = obj.AddComponent<PhysicsCollider>( false );
				collider.Static = fixedWorld;
				collider.Physics = assets.Physics;
				collider.Enabled = true;
			}

			var visible = new List<LevelData.Part>();
			var collision = new List<LevelData.Part>();
			foreach ( var sector in sectors )
			{
				var matrix = level.TrainPlacement( sector );
				HashSet<int> Records( int tag )
				{
					int value = sector.Value( tag );
					if ( value >> 24 != 3 ) throw new InvalidDataException( "Unexpected sector hierarchy" );
					return level.TrainGeometry( 28, value & 0xffffff );
				}
				// Tag 9 covers the channel and rail top. The sector root also
				// owns the sides of the rail and the non-colliding scenery.
				foreach ( int id in level.ModelGeometry( level.TrainRoot( sector ) ) )
					visible.Add( new( id, matrix ) );
				foreach ( int id in Records( 1 ).Union( Records( 3 ) ) ) collision.Add( new( id, matrix ) );
			}
			Install( world, Make( path + "/landscape", visible, collision ), true );
			world.AddComponent<PitFloor>().Train = true;
			level.BuildPickups( world, 8, meshes, path, sectors );
			var platforms = new GameObject[route.Cars.Length];
			for ( int i = 0; i < platforms.Length; ++i )
			{
				int id = route.Cars[i].Model;
				if ( id < 0 ) continue;
				if ( !models.TryGetValue( id, out var pair ) )
				{
					var parts = level.TrainGeometry( 36, id ).Select( n => new LevelData.Part( n, LevelData.Basis.Identity ) ).ToArray();
					models[id] = pair = Make( $"{path}/car{id}", parts, parts );
				}
				var car = platforms[i] = new GameObject( true, $"Train car {i}" ) { Parent = world };
				car.WorldTransform = TrainRun.TransformFor( route.Live[i] );
				Install( car, pair, false );
			}
			var spawn = new GameObject( true, "Train checkpoint" ) { Parent = world };
			spawn.AddComponent<SpawnPoint>();
			world.AddComponent<TrainAudio>();
			world.AddComponent<EchoView>();
			Roster = level.ReadRoster( exe, meshes, route );
			world.AddComponent<TrainRun>().Init( route, platforms, sectors, spawn, Roster );
			Source = route.Source;
			Regions = sectors;
			var light = new SurfaceLight.Builder( level, meshes.Units );
			light.Add( visible );
			InstallLight( world, light );
			resources.AddRange( staged );
			return world;
		}
		catch
		{
			world.Destroy();
			throw;
		}
	}
}

public sealed class TrainRun : Component, Component.IDamageable.IEvents
{
	internal const float Units = PcMeshes.Scale * 10;
	[Sync( SyncFlags.FromHost )] internal int FogCheckpoint { get; private set; }
	OrdMotion motion;
	internal OrdMotion Motion => motion.IsValid() ? motion : null;
	TrainRoute route;
	[Property] public GameObject[] Cars { get; set; }
	LevelData.Region[] sectors;
	[Property] public GameObject StartPoint { get; set; }
	PlayerController player;
	int sector;
	bool riding;
	float finishTime;

	internal static Transform TransformFor( TrainRoute.State state ) =>
		new( state.Position * Units, Rotation.LookAt( state.Forward, state.Up ) * Rotation.FromYaw( -90 ) );

	internal void Init( TrainRoute data, GameObject[] cars, LevelData.Region[] regions, GameObject start, LevelData.TrainRoster source )
	{
		roster = source;
		route = data;
		Cars = cars;
		sectors = regions;
		StartPoint = start;
		PlaceStart();
	}

	LevelData.TrainRoster roster;
	TrainEnemy[] enemies;
	EchoEncounter combat;

	internal void Deploy()
	{
		if ( roster == null || enemies != null ) return;
		combat = EchoEncounter.Join( this, null );
		if ( !combat.IsValid() ) return;
		combat.OrdUsers++;
		enemies = new TrainEnemy[roster.Guns.Length + roster.Riders.Length];
		int index = 0;
		TrainEnemy Create( string name )
		{
			var obj = new GameObject( true, name ) { Parent = GameObject };
			obj.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			var actor = obj.AddComponent<TrainEnemy>();
			actor.RosterIndex = index;
			return enemies[index++] = actor;
		}
		foreach ( var gun in roster.Guns ) Create( $"TGun {gun.Slot}" ).Init( this, combat, gun, null );
		foreach ( var guard in roster.Riders ) Create( $"TTrp {guard.Slot}" ).Init( this, combat, null, guard );
	}

	internal void PublishEnemies( NetDictionary<int, Transform> roots, NetDictionary<int, Vector4> states )
	{
		if ( enemies == null ) return;
		for ( int i = 0; i < enemies.Length; ++i )
		{
			var actor = enemies[i];
			if ( !actor.IsValid() )
			{
				if ( roots.ContainsKey( i ) ) roots.Remove( i );
				if ( states.ContainsKey( i ) ) states.Remove( i );
				continue;
			}
			var pose = actor.Capture();
			if ( !roots.TryGetValue( i, out var prior ) || !pose.Root.Equals( prior ) ) roots[i] = pose.Root;
			var value = pose.Encode();
			if ( !states.TryGetValue( i, out var previous ) || !value.Equals( previous ) ) states[i] = value;
		}
	}

	internal void RestoreEnemies( NetDictionary<int, Transform> roots, NetDictionary<int, Vector4> states, bool reset )
	{
		if ( enemies == null )
		{
			if ( states.Count == 0 ) return;
			var mount = Sandbox.Mounting.Directory.Get( "sote" );
			if ( mount?.GetByPath( CampaignTransfer.TrainStart ) is not TrainLevel level || level.Roster == null ) return;
			roster = level.Roster;
			Deploy();
			if ( enemies == null ) return;
		}
		if ( reset && combat.IsValid() ) combat.ClearTrainShots( this );
		for ( int i = 0; i < enemies.Length; ++i )
		{
			if ( !enemies[i].IsValid() ) continue;
			if ( roots.TryGetValue( i, out var root ) && states.TryGetValue( i, out var state ) )
				enemies[i].Restore( TrainEnemy.Snapshot.Decode( root, state ), reset );
			else enemies[i].GameObject.Enabled = false;
		}
	}

	internal void Flash( Vector3 point, Vector3 normal, float size )
	{
		if ( combat.IsValid() ) combat.TrainExplosion( point, normal, size );
	}

	internal void Bolt( int slot, Vector3 start, Vector3 direction, float speed, float length )
	{
		if ( enemies == null || !combat.IsValid() || (uint)slot >= enemies.Length || !enemies[slot].IsValid() ) return;
		enemies[slot].ShowShot( start, direction, speed, 0, length );
	}

	internal bool AwakeAt( Vector3 position ) => System.Array.IndexOf( sectors[sector].Links, Nearest( position ) ) >= 0;
	internal TrainRoute Route => route;

	protected override void OnStart()
	{
		if ( Scene.IsEditor || !Networking.IsHost ) return;
		if ( route == null ) LoadRoute();
		motion = OrdMotion.Create( this );
	}

	void LoadRoute()
	{
		var mount = Sandbox.Mounting.Directory.Get( "sote" );
		if ( mount?.GetByPath( "mount://sote/maps/ord_mantell_train.scene" ) is not TrainLevel { Source: not null } level )
			throw new InvalidDataException( "Train source was unloaded" );
		Init( new TrainRoute( level.Source ), Cars, level.Regions, StartPoint, level.Roster );
	}

	protected override void OnDestroy()
	{
		if ( motion.IsValid() ) motion.GameObject.Destroy();
		motion = null;
		if ( combat.IsValid() )
		{
			combat.ClearTrainShots( this );
			combat.OrdUsers--;
		}
		combat = null;
		roster = null;
		enemies = null;
		route = null;
		sectors = null;
		player = null;
	}

	internal bool PickupSector( PlayerController pc, out int region, out int[] neighbors )
	{
		region = sectors == null ? -1 : Nearest( WorldTransform.PointToLocal( pc.WorldPosition ) / Units + Vector3.Up * .21f );
		neighbors = region < 0 ? null : sectors[region].Links;
		return region >= 0;
	}

	int Nearest( Vector3 position )
	{
		int best = 0;
		float distance = float.MaxValue;
		for ( int i = sectors.Length - 1; i >= 0; --i )
		{
			float d = (position - sectors[i].Point).LengthSquared;
			if ( d >= distance ) continue;
			distance = d;
			best = i;
		}
		return best;
	}

	void PlaceStart()
	{
		var car = route.Live[route.Rider];
		StartPoint.WorldPosition = (car.Position + Vector3.Up * .5f) * Units;
		StartPoint.WorldRotation = Rotation.LookAt( car.Forward.WithZ( 0 ) );
		sector = Nearest( car.Position + Vector3.Up * .71f );
	}

	void PlaceCars()
	{
		for ( int i = 0; i < Cars.Length; i++ )
			if ( Cars[i].IsValid() ) Cars[i].WorldTransform = TransformFor( route.Live[i] );
	}

	internal void RestorePose( NetDictionary<int, Transform> cars, Transform spawn, int checkpoint, bool reset )
	{
		FogCheckpoint = checkpoint;
		StartPoint.WorldTransform = spawn;
		for ( int i = 0; i < Cars.Length; i++ )
		{
			var car = Cars[i];
			if ( !car.IsValid() ) continue;
			var hull = reset ? car.GetComponent<PhysicsCollider>() : null;
			if ( hull.IsValid() ) hull.Enabled = false;
			car.WorldTransform = cars[i];
			if ( hull.IsValid() ) hull.Enabled = true;
		}
	}

	internal void Respawn()
	{
		route.Restore( route.Checkpoint );
		// A keyframed move would sweep kilometres through the level on a reset.
		foreach ( var car in Cars )
		{
			if ( car.IsValid() ) car.GetComponent<PhysicsCollider>().Enabled = false;
		}
		PlaceCars();
		foreach ( var car in Cars )
		{
			if ( car.IsValid() ) car.GetComponent<PhysicsCollider>( true ).Enabled = true;
		}
		PlaceStart();
		if ( enemies != null )
		{
			combat.ClearTrainShots( this );
			foreach ( var enemy in enemies ) if ( enemy.IsValid() ) enemy.ResetPosition();
		}
		if ( motion.IsValid() ) motion.Publish( this, true );
		finishTime = 0;
		riding = false;
		player = null;
	}

	void IDamageable.IEvents.OnDied( IDamageable.DeathEvent death )
	{
		if ( Networking.IsHost && route is { Ending: false } && player.IsValid() && death.Victim == player.GameObject ) Respawn();
	}

	static bool Rider( PlayerController pc ) =>
		EchoEncounter.Living( pc ) && !pc.GetComponentInParent<BaseChair>().IsValid();

	protected override void OnFixedUpdate()
	{
		if ( Scene.IsEditor || !Networking.IsHost || route == null ) return;
		if ( !Rider( player ) )
		{
			if ( riding && !route.Ending ) Respawn();
			player = Scene.GetAllComponents<PlayerController>().FirstOrDefault( Rider );
			if ( !player.IsValid() ) return;
			riding = true;
			var car = route.Live[route.Rider];
			player.Body.Velocity = car.Forward * (200 * Units * car.Speed);
		}
		// 422556 latches the ending. The player update then skips normal
		// control and fall handling (41F5BD, 4249EB) while Trai 17 advances.
		if ( !route.Ending )
		{
			int next = Nearest( player.WorldPosition / Units + Vector3.Up * .21f );
			if ( next != sector ) route.Enter( sector = next );
			if ( !route.Ending && Networking.IsActive )
				foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
					if ( pc != player && Rider( pc ) && Nearest( pc.WorldPosition / Units + Vector3.Up * .21f ) == 51 )
					{
						route.Enter( sector = 51 );
						break;
					}
		}
		if ( FogCheckpoint != route.Checkpoint ) FogCheckpoint = route.Checkpoint;
		if ( !route.Ending && player.GroundObject.IsValid() )
		{
			int car = System.Array.IndexOf( Cars, player.GroundObject );
			if ( car >= 0 ) route.Land( car );
			else if ( player.GroundObject == GameObject && player.GetComponent<IDamageable>() is { Health: > 0 } victim )
			{
				victim.OnDamage( new DamageInfo( 400000, GameObject, null ) { Position = player.WorldPosition } );
				return;
			}
		}
		route.Step( Time.Delta );
		PlaceCars();
		Deploy();
		if ( enemies != null )
			foreach ( var enemy in enemies )
				if ( enemy.IsValid() ) enemy.Step( player, Time.Delta );
		if ( motion.IsValid() ) motion.Publish( this );
		if ( !route.Finished ) return;
		finishTime += Time.Delta;
		if ( finishTime < 3 ) return;
		if ( CampaignTransfer.TryBegin( this, CampaignTransfer.TrainStart, player ) ) Enabled = false;
		else finishTime = 0;
	}
}
