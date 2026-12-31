using Sandbox;
using System;
using System.Linq;

namespace ShadowsOfTheEmpire;

// The map is peer-local. Transport the host's evaluated state and bind
// it to the receiver's own geometry without replaying simulation or cues.
public sealed class SkyMotion : Component
{
	[Sync( SyncFlags.FromHost )] Guid MapId { get; set; }
	[Sync( SyncFlags.FromHost )] int Level { get; set; }
	[Sync( SyncFlags.FromHost )] float Warning { get; set; }
	[Sync( SyncFlags.FromHost )] int Kills { get; set; }
	[Sync( SyncFlags.FromHost )] NetDictionary<int, Transform> Poses { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<int, Vector3> States { get; set; } = new();
	[Sync( SyncFlags.FromHost )] int Node { get; set; }
	[Sync( SyncFlags.FromHost )] Vector4 Approach { get; set; }
	[Sync( SyncFlags.FromHost )] int Hidden { get; set; }
	[Sync( SyncFlags.FromHost )] Vector4 Objectives { get; set; }
	[Sync( SyncFlags.FromHost )] NetDictionary<int, Transform> Guns { get; set; } = new();
	SkyFighters fleet;
	SkyMission mission;
	SkyWorld world;
	ChaseDestroyer chase;
	StarDestroyer battery;

	void Bind( SkyFighters source )
	{
		fleet = source;
		mission = source.GetComponent<SkyMission>();
		world = source.GetComponent<SkyWorld>();
		chase = source.GetComponent<ChaseDestroyer>();
		battery = source.GameObject.GetComponentInChildren<StarDestroyer>();
		if ( battery.IsValid() ) battery.Presentation = this;
	}

	void SyncWorld()
	{
		if ( !world.IsValid() || !mission.IsValid() ) return;
		if ( Level == 29 && chase.IsValid() )
		{
			if ( Networking.IsHost )
			{
				Node = mission.CourseNode;
				Approach = chase.Sample;
			}
			else
			{
				mission.RemoteNode = Node;
				chase.Restore( Approach );
			}
		}
		if ( Level != 30 ) return;
		if ( Networking.IsHost )
		{
			Hidden = world.PublishStation( Guns );
			Objectives = new Vector4( world.Turrets, world.Cores, world.SequenceActive ? 2 : 1, world.Interior ? 1 : 0 );
		}
		else if ( Guns.Count == 4 && Objectives.z != 0 )
		{
			world.RestoreStation( Guns, Hidden, Objectives );
			if ( battery.IsValid() ) battery.SetVisible( !world.SequenceActive );
		}
	}

	protected override void OnDestroy()
	{
		if ( battery.IsValid() && battery.Presentation == this ) battery.Presentation = null;
		fleet = null;
		mission = null;
		world = null;
		chase = null;
		battery = null;
	}

	internal static SkyMotion Create( SkyFighters source )
	{
		var map = source.GetComponentInParent<MapInstance>();
		if ( !map.IsValid() ) return null;
		var obj = new GameObject( false, "Flight presentation" ) { NetworkMode = NetworkMode.Object };
		var state = obj.AddComponent<SkyMotion>();
		state.MapId = map.Id;
		state.Level = source.Level;
		state.Bind( source );
		if ( obj.NetworkSpawn( new NetworkSpawnOptions { StartEnabled = true, AlwaysTransmit = true, OwnerTransfer = OwnerTransfer.Fixed } ) )
			return state;
		obj.Destroy();
		Log.Warning( "Could not publish fighter positions" );
		return null;
	}

	protected override void OnFixedUpdate()
	{
		if ( Networking.IsHost )
		{
			if ( !fleet.IsValid() ) return;
			SyncWorld();
			fleet.Publish( Poses, States );
			Warning = fleet.BombWarning;
			Kills = fleet.Kills;
			return;
		}
		if ( !fleet.IsValid() )
		{
			if ( Level == 0 || Scene.Directory.FindComponentByGuid( MapId ) is not MapInstance map ) return;
			var local = map.GameObject.GetComponentsInChildren<SkyFighters>().FirstOrDefault( f => f.Level == Level );
			if ( !local.IsValid() ) return;
			Bind( local );
		}
		SyncWorld();
		fleet.Restore( Poses, States, Warning, Kills );
	}

	static SkyFighters Receiver( Guid id )
	{
		if ( Networking.IsHost || Game.ActiveScene?.Directory.FindComponentByGuid( id ) is not SkyMotion motion ||
			!motion.IsValid() || !motion.Active || !motion.fleet.IsValid() || !motion.fleet.Active ) return null;
		return motion.fleet;
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	internal static void BatteryFire( Guid id, int slot, Vector3 at, Vector3 direction, float pitch )
	{
		if ( Networking.IsHost || Game.ActiveScene?.Directory.FindComponentByGuid( id ) is not SkyMotion state ) return;
		if ( state.IsValid() && state.Active && state.fleet.IsValid() && state.battery.IsValid() )
			state.battery.ShowShot( slot, at, direction, 0, pitch );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	internal static void Fire( Guid id, int bolt, Vector3 at, Vector3 dir, int slot, bool escort ) =>
		Receiver( id )?.Launch( bolt, at, dir, slot, 0, escort );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void SoundCue( Guid id, int cue, Vector3 at, float rate, float gain ) =>
		Receiver( id )?.Audio( cue, at, rate, gain );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void Blast( Guid id, Vector3 at, float size ) => Receiver( id )?.Burst( at, size );
}
