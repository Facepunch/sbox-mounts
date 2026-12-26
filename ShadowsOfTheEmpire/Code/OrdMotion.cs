using Sandbox;
using System.Linq;
using System;

namespace ShadowsOfTheEmpire;

// DATA08 and DATA10 roots are local to each peer. Publish just the host's
// evaluated poses. Never run the route, boss decisions or combat on a guest.
public sealed class OrdMotion : Component
{
	[Sync( SyncFlags.FromHost )] Guid MapId { get; set; }
	[Sync( SyncFlags.FromHost )] int Segment { get; set; }
	[Sync( SyncFlags.FromHost )] NetDictionary<int, Transform> Cars { get; set; } = new();
	[Sync( SyncFlags.FromHost )] Transform Pose { get; set; }
	[Sync( SyncFlags.FromHost )] int Checkpoint { get; set; }
	[Sync( SyncFlags.FromHost )] int ResetSerial { get; set; }
	[Sync( SyncFlags.FromHost )] bool Spraying { get; set; }
	[Sync( SyncFlags.FromHost )] int Motor { get; set; }
	[Sync( SyncFlags.FromHost )] int Clip { get; set; }
	[Sync( SyncFlags.FromHost )] float Frame { get; set; }
	[Sync( SyncFlags.FromHost )] float Health { get; set; }
	[Sync( SyncFlags.FromHost )] bool Complete { get; set; }
	[Sync( SyncFlags.FromHost )] NetDictionary<int, Transform> EnemyRoots { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<int, Vector4> EnemyStates { get; set; } = new();
	TrainRun train;
	JunkHunter boss;
	int lastReset = -1;

	internal static OrdMotion Create( Component owner )
	{
		var map = owner.GetComponentInParent<MapInstance>();
		if ( !map.IsValid() ) return null;
		var root = new GameObject( false, "Ord Mantell poses" ) { NetworkMode = NetworkMode.Object };
		var state = root.AddComponent<OrdMotion>();
		state.MapId = map.Id;
		state.Segment = owner is TrainRun ? 8 : 10;
		if ( owner is TrainRun run ) state.Publish( run );
		else ((JunkHunter)owner).Publish( state );
		if ( root.NetworkSpawn( new NetworkSpawnOptions { StartEnabled = true, AlwaysTransmit = true, OwnerTransfer = OwnerTransfer.Fixed } ) )
			return state;
		root.Destroy();
		Log.Warning( "Could not publish Ord Mantell poses" );
		return null;
	}

	internal void Publish( TrainRun run, bool reset = false )
	{
		for ( int i = 0; i < run.Cars.Length; i++ )
		{
			if ( !run.Cars[i].IsValid() ) continue;
			var current = run.Cars[i].WorldTransform;
			if ( !Cars.TryGetValue( i, out var prior ) || !current.Equals( prior ) ) Cars[i] = current;
		}
		Pose = run.StartPoint.WorldTransform;
		Checkpoint = run.FogCheckpoint;
		run.PublishEnemies( EnemyRoots, EnemyStates );
		if ( reset ) ResetSerial++;
	}

	internal void Silence()
	{
		Motor = 0;
		Spraying = false;
	}

	internal void Publish( JunkHunter actor, int clip, float frame )
	{
		Pose = actor.WorldTransform;
		Motor = actor.Motor;
		Spraying = actor.Spraying;
		Clip = clip;
		Frame = frame;
		Health = actor.Health;
		Complete = actor.Complete;
	}

	// A delayed one-shot effect belongs to this exact run, even if the
	// same MapInstance has since been reused for a different level.
	static TrainRun Receiver( Guid id )
	{
		if ( Networking.IsHost || Game.ActiveScene?.Directory.FindComponentByGuid( id ) is not OrdMotion motion ||
			!motion.IsValid() || !motion.Active || !motion.train.IsValid() ) return null;
		var map = motion.train.GetComponentInParent<MapInstance>();
		return map.IsValid() && map.Id == motion.MapId && map.MapName == CampaignTransfer.TrainStart ? motion.train : null;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void Flash( Guid id, Vector3 point, Vector3 normal, float size ) =>
		Receiver( id )?.Flash( point, normal, size );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void Bolt( Guid id, int slot, Vector3 start, Vector3 direction, float speed, float length ) =>
		Receiver( id )?.Bolt( slot, start, direction, speed, length );

	protected override void OnDisabled()
	{
		if ( boss.IsValid() ) boss.Drive( 0, false );
	}

	protected override void OnFixedUpdate()
	{
		if ( Networking.IsHost || Segment == 0 ) return;
		if ( Segment == 8 )
		{
			if ( !train.IsValid() )
			{
				if ( Scene.Directory.FindComponentByGuid( MapId ) is not MapInstance map ) return;
				train = map.GameObject.GetComponentsInChildren<TrainRun>().FirstOrDefault();
				lastReset = -1;
			}
			if ( !train.IsValid() || train.Cars == null || !train.StartPoint.IsValid() ) return;
			for ( int i = 0; i < train.Cars.Length; ++i )
				if ( train.Cars[i].IsValid() && !Cars.ContainsKey( i ) ) return;
			train.RestorePose( Cars, Pose, Checkpoint, ResetSerial != lastReset );
			train.RestoreEnemies( EnemyRoots, EnemyStates, ResetSerial != lastReset );
			lastReset = ResetSerial;
		}
		else if ( Segment == 10 )
		{
			if ( !boss.IsValid() )
			{
				if ( Scene.Directory.FindComponentByGuid( MapId ) is not MapInstance map ) return;
				boss = map.GameObject.GetComponentsInChildren<JunkHunter>().FirstOrDefault();
			}
			if ( boss.IsValid() && !boss.Complete )
			{
				boss.RestorePose( Pose, Clip, Frame, Health, Complete );
				boss.Drive( Complete ? 0 : Motor, !Complete && Spraying );
			}
		}
	}
}
