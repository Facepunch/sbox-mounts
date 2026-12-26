using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed class SkyLevel( int number ) : LitScene
{
	protected override Texture GetThumbnail() => Host.MissionArt( number );

	internal const string Chase = "mount://sote/maps/station_chase_campaign.scene";
	internal const string Battle = "mount://sote/maps/skyhook_campaign.scene";
	public override string Title => number == 29 ? "12. Station Chase [Jedi campaign]" : "13. Skyhook Battle [Jedi campaign]";
	internal SkyCourse Course { get; private set; }
	List<Resource> resources;

	protected override void BuildScene()
	{
		using var input = Host.OpenData( $"DATA{number}.DLL" );
		using var exe = Host.OpenData( "Shadows.exe" );
		var level = LevelData.Read( input );
		var staged = new List<Resource>();
		var name = $"sote/sky{number}";
		var meshes = new PcMeshes( level, new PcPictures( exe ), name, staged );
		var world = new GameObject( true, Title ) { NetworkMode = NetworkMode.Never };
		var mission = world.AddComponent<SkyMission>();
		mission.Level = number;
		var stars = new GameObject( world, true, "PC starfield" );
		mission.Stars = stars.AddComponent<ModelRenderer>();
		mission.Stars.Model = meshes.BuildStars();
		mission.Source = Path;
		var start = level.SkyStart( number );
		mission.StartSpeed = start.Speed;
		var spawn = new GameObject( world, true, "Outrider start" );
		spawn.LocalPosition = start.Position;
		spawn.LocalRotation = start.Orientation;
		mission.StartPoint = spawn.AddComponent<SpawnPoint>();
		var light = new SurfaceLight.Builder( level, meshes.Units );
		level.BuildSkyWorld( number, meshes, world, name, staged, light );
		level.BuildSkyFighters( number, world, meshes );
		if ( number == 29 ) level.BuildChaseDestroyer( world, meshes );
		else level.BuildStarDestroyer( world, meshes );
		Course = number == 29 ? level.ReadSkyCourse() : null;
		InstallLight( world, light );
		resources = staged;
	}

	protected override void ReleaseScene()
	{
		Course = null;
		resources = null;
	}
}

public sealed class SkyMission : Component
{
	[Property] public int Level { get; set; }
	[Property] public string Source { get; set; }
	[Property] public SpawnPoint StartPoint { get; set; }
	[Property] public float StartSpeed { get; set; }
	internal SkyCourse Course { get; private set; }
	internal float ChaseSpeed => Course?.Speed ?? 0;
	internal int NextRandom()
	{
		random = unchecked( random * 1103515245 + 12345 );
		return random == int.MinValue ? int.MaxValue : Math.Abs( random );
	}
	internal float Roll() => NextRandom() / 2147483648f;
	int random;
	SkyCursor cursor;
	SkyWorld station;
	SkyFighters fighters;
	ChaseDestroyer fleet;
	StarDestroyer destroyer;
	Outrider ship;
	SoundHandle music;

	internal int RemoteNode;
	public int CourseNode => Networking.IsHost ? cursor.Node : RemoteNode;
	public bool Complete { get; private set; }

	// 4164DB..416577 selects a flight frustum independently of fog.
	// 49CC2E..49CC78 initializes the background RGB to zero via 414330.
	// Own only our local view, including on non-host clients.
	[Property] public ModelRenderer Stars { get; set; }
	uint starSeed;
	CameraComponent flightCamera;
	float previousFar, flightFar;
	Color previousBackground;

	protected override void OnPreRender()
	{
		if ( Scene.IsEditor ) return;
		var current = Scene.Camera;
		if ( flightCamera != current ) ReleaseView();
		if ( !current.IsValid() ) return;
		if ( Stars.IsValid() )
		{
			Stars.WorldPosition = current.WorldPosition;
			Stars.SceneObject?.Attributes.Set( "SoteStarSeed", new Vector4(
				starSeed & 65535, starSeed >> 16, (Level == 29 ? 10 : 20) * PcMeshes.Scale, 0 ) );
			// Advance the independent visual LCG by all 1342 points, before clipping.
			starSeed = unchecked( starSeed * 4114393817u + 944893682u );
		}
		if ( flightCamera.IsValid() ) return;
		flightCamera = current;
		previousFar = current.ZFar;
		previousBackground = current.BackgroundColor;
		flightFar = (Level == 29 ? 4000f : 18000f) * PcMeshes.Scale;
		current.ZFar = flightFar;
		current.BackgroundColor = Color.Black;
	}

	void ReleaseView()
	{
		if ( flightCamera.IsValid() )
		{
			if ( flightCamera.ZFar == flightFar ) flightCamera.ZFar = previousFar;
			if ( flightCamera.BackgroundColor == Color.Black ) flightCamera.BackgroundColor = previousBackground;
		}
		flightCamera = null;
	}

	protected override void OnDisabled() => ReleaseView();

	protected override void OnStart()
	{
		if ( Scene.IsEditor ) return;
		music = EchoEncounter.StartMusic( Level == 29 ? "05" : "14" );
		if ( !Networking.IsHost ) return;
		Course = (Sandbox.Mounting.Directory.Get( "sote" )?.GetByPath( Source ) as SkyLevel)?.Course;
		if ( Level == 29 && Course == null ) return;
		if ( Course != null ) cursor.Begin( Course );
		station = GetComponent<SkyWorld>();
		station.Fire = Launch;
		station.Roll = Roll;
		fighters = GetComponent<SkyFighters>();
		fleet = GameObject.GetComponentsInChildren<ChaseDestroyer>().FirstOrDefault();
		destroyer = GameObject.GetComponentsInChildren<StarDestroyer>().FirstOrDefault();
	}

	// One host slot per participant. Retain the lane through vehicle loss
	// and pawn replacement, releasing the slot when the connection leaves.
	sealed class Flight
	{
		internal Connection Owner;
		internal PlayerController Pilot;
		internal Outrider Craft;
		internal float Offset;

		internal void Retire()
		{
			if ( Craft.IsValid() ) Craft.GameObject.Destroy();
			Craft = null;
			Pilot = null;
		}
	}

	readonly List<Flight> flights = new();

	internal bool IsAssigned( Outrider craft, PlayerController pilot )
	{
		foreach ( var slot in flights )
			if ( slot != null && slot.Craft == craft ) return slot.Pilot == pilot;
		return false;
	}

	void UpdateFlights()
	{
		for ( int i = 0; i < flights.Count; ++i )
		{
			var slot = flights[i];
			if ( slot == null ) continue;
			if ( slot.Owner != null && !slot.Owner.IsActive )
			{
				slot.Retire();
				flights[i] = null;
				continue;
			}
			if ( !slot.Pilot.IsValid() || !SewerScripts.Living( slot.Pilot ) )
			{
				slot.Retire();
				if ( slot.Owner == null ) flights[i] = null;
			}
		}
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !SewerScripts.Living( player ) || player.GetComponentInParent<BaseChair>().IsValid() ) continue;
			var owner = player.Network.Owner;
			if ( owner != null && !owner.IsActive ) continue;
			int lane = -1, free = -1;
			for ( int i = 0; i < flights.Count; ++i )
			{
				var candidate = flights[i];
				if ( candidate == null ) { if ( free < 0 ) free = i; continue; }
				if ( candidate.Pilot == player || owner != null && candidate.Owner == owner ) { lane = i; break; }
			}
			if ( lane < 0 )
			{
				lane = free < 0 ? flights.Count : free;
				if ( lane == flights.Count ) flights.Add( null );
				flights[lane] = new Flight { Owner = owner };
			}
			var slot = flights[lane];
			if ( slot.Pilot.IsValid() && slot.Pilot != player ) continue;
			slot.Pilot = player;
			if ( !slot.Craft.IsValid() ) SpawnCraft( slot, lane );
			else if ( slot.Craft.Health > 0 && slot.Craft.Cockpit.IsValid() && !slot.Craft.Cockpit.IsOccupied )
				slot.Craft.Cockpit.Sit( player );
		}
		while ( flights.Count > 0 && flights[^1] == null ) flights.RemoveAt( flights.Count - 1 );
		ship = null;
		foreach ( var slot in flights )
		{
			if ( slot == null || !slot.Craft.IsValid() || slot.Craft.Health <= 0 || !slot.Craft.Cockpit.IsValid() ||
				slot.Craft.Cockpit.GetOccupant() != slot.Pilot ) continue;
			ship = slot.Craft;
			break;
		}
	}

	// A moved or freshly spawned collider may not yet be in the physics
	// broadphase. Check live ship bounds in the proposed hull's frame too.
	bool Occupied( Transform spawn, BBox bounds )
	{
		foreach ( var flight in flights )
		{
			if ( flight == null || !flight.Craft.IsValid() || flight.Craft.Health <= 0 ) continue;
			var relative = spawn.ToLocal( flight.Craft.WorldTransform );
			if ( bounds.Overlaps( bounds.Transform( relative ) ) ) return true;
		}
		return false;
	}

	void SpawnCraft( Flight slot, int lane )
	{
		var prefab = GameObject.GetPrefab( "vehicles/sote/outrider.prefab" );
		if ( !prefab.IsValid() ) return;
		var hull = prefab.GetComponent<BoxCollider>( true );
		if ( !hull.IsValid() ) return;
		var start = StartPoint.WorldTransform;
		// The first spawn keeps Stft's authored transform. A pilot joining
		// an existing Chase formation enters at the current Chor sample.
		if ( Course != null && (lane > 0 || flights.Count > 1) )
		{
			var pose = Course.Sample( cursor.Node, cursor.Fraction );
			start.Position = WorldTransform.PointToWorld( pose.Position );
			start.Rotation = WorldRotation * pose.Orientation;
		}
		// Adjacent parallel boxes have a tenth of a hull width between them.
		// In free flight a surviving ship can occupy a returning pilot's start.
		var bounds = BBox.FromPositionAndSize( hull.Center, hull.Scale );
		int attempts = Course == null ? flights.Count * 2 + 1 : 1;
		for ( int attempt = 0; attempt < attempts; ++attempt )
		{
			int index = lane + attempt;
			float offset = (index % 2 == 0 ? -index / 2 : (index + 1) / 2) * hull.Scale.y * 1.1f;
			var spawn = start;
			spawn.Position += spawn.Rotation * Vector3.Left * offset;
			if ( Occupied( spawn, bounds ) ) continue;
			var center = spawn.Position + spawn.Rotation * hull.Center;
			var hit = Scene.Trace.Box( hull.Scale, center, center ).Rotated( spawn.Rotation )
				.IgnoreGameObjectHierarchy( slot.Pilot.GameObject ).Run();
			if ( hit.Hit || hit.StartedSolid ) continue;
			var obj = prefab.Clone( spawn );
			var craft = obj.GetComponent<Outrider>();
			if ( !craft.IsValid() || !craft.Cockpit.IsValid() ) { obj.Destroy(); return; }
			craft.Mission = this;
			if ( Networking.IsActive && !obj.NetworkSpawn() ) { obj.Destroy(); return; }
			slot.Craft = craft;
			slot.Offset = offset;
			craft.Cockpit.Sit( slot.Pilot );
			return;
		}
	}

	float retry;
	protected override void OnFixedUpdate()
	{
		if ( Scene.IsEditor || !Networking.IsHost || !station.IsValid() ) return;
		UpdateFlights();
		if ( !ship.IsValid() )
		{
			fighters.Suspend();
			if ( destroyer.IsValid() ) destroyer.StepBattle( null, false, station.SequenceActive ? 0 : -1, Time.Delta );
			return;
		}
		if ( !Complete && Level == 29 && station.LevelComplete && (retry -= Time.Delta) <= 0 )
		{
			Complete = CampaignTransfer.FinishChase( this );
			if ( !Complete ) retry = 2;
		}
	}

	internal void Advance( Outrider caller, float dt )
	{
		// Only the lead drives the shared PC clocks, random stream and targeting.
		if ( caller != ship ) return;
		// An occupied Outrider may finish an update as the level unloads.
		if ( Complete || !Active || !ship.IsValid() || !station.IsValid() || !station.Active ||
			!fighters.IsValid() || !fighters.Active ) return;
		var local = WorldTransform.PointToLocal( ship.WorldPosition );
		bool finish = Course != null && fleet.IsValid() && fleet.StepChase( local / PcMeshes.Scale, cursor.Node );
		const int difficulty = 3;
		station.Advance( local, dt, difficulty, finish );
		if ( Level == 30 ) station.PublishHit( ship, difficulty );
		if ( Course != null )
		{
			cursor.Move( Course, ChaseSpeed, dt );
			var pose = Course.Sample( cursor.Node, cursor.Fraction );
			var position = WorldTransform.PointToWorld( pose.Position );
			var rotation = WorldRotation * pose.Orientation;
			foreach ( var slot in flights )
			{
				if ( slot == null || !slot.Craft.IsValid() || slot.Craft.Health <= 0 ) continue;
				slot.Craft.WorldPosition = position + rotation * Vector3.Left * slot.Offset;
				slot.Craft.WorldRotation = rotation;
			}
		}

		if ( destroyer.IsValid() )
			destroyer.StepBattle( ship.GameObject, !station.Interior, station.SequenceActive ? 0 : -1, dt );
		fighters.Step( ship, ship.WorldRotation.Forward * (ship.Speed * PcMeshes.Scale), Level == 30 && !station.SuppressFighters, cursor.Node, dt );
		if ( Level == 30 && station.LevelComplete ) Complete = true;
	}

	void Launch( int slot, Vector3 origin, Vector3 direction, float damage )
	{
		if ( ship.IsValid() ) ship.DefenseShot( WorldTransform.PointToWorld( origin ), WorldRotation * direction, damage );
	}

	internal void WorldHit( GameObject surface, Vector3 point )
	{
		if ( Level == 30 && station.IsValid() && surface.IsValid() && surface.Tags.Has( "world" ) &&
			surface.GetComponentInParent<SkyWorld>() == station ) station.WorldHit( point );
	}

	internal bool Impact( Vector3 from, Vector3 to, float limit, int type, float life, out Vector3 at )
	{
		at = from;
		if ( !station.IsValid() ) return false;
		var pos = WorldTransform.PointToLocal( from );
		if ( type == 2 && VehicleCombat.MissileLife - life > .25f )
		{
			if ( fighters.Proximity( from, 50 ) ) { fighters.Proximity( from, 75 ); return true; }
			if ( station.Proximity( pos, 50 ) ) { station.Proximity( pos, 75 ); return true; }
		}
		if ( Level != 30 || !station.Trace( pos, WorldTransform.PointToLocal( to ), out int slot, out float fraction ) || fraction >= limit ) return false;
		at = Vector3.Lerp( from, to, fraction );
		return type == 2 ? station.Proximity( WorldTransform.PointToLocal( at ), 50 ) : station.Shot( slot, type == 1 ? 10 : 2, 0x40 );
	}

	protected override void OnDestroy()
	{
		music?.Stop();
		music = null;
		if ( station.IsValid() ) { station.Fire = null; station.Roll = null; }
		foreach ( var slot in flights ) slot?.Retire();
		flights.Clear();
		ship = null;
		Course = null;
	}
}
