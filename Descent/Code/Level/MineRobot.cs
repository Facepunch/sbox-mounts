namespace Descent;

// FUELCEN.C matcen_creator refers to the fuel station, not the robot mask index.
[Hide]
public sealed class MineGeneratedRobot : Component
{
	internal int LightSegment = -1;
	[Sync( SyncFlags.FromHost )] public DescentLevel Level { get; internal set; }
	[Sync( SyncFlags.FromHost )] public int Segment { get; internal set; }
	[Sync( SyncFlags.FromHost )] public int Station { get; internal set; }
	public int Creator => Station | 0x80;
}

// Only authored OBJ_ROBOT entries carry this component. The replicated identity
// refers back to the level's immutable object table, even after the robot moves.
[Hide]
public sealed class MineRobot : Component
{
	internal int LightSegment = -1;
	[Sync( SyncFlags.FromHost )] public DescentLevel Level { get; internal set; }
	[Sync( SyncFlags.FromHost )] public int ObjectIndex { get; internal set; } = -1;

	public bool TryGetStart( out DescentLevel.RobotStart start )
	{
		start = default;
		return Level.IsValid() && Level.TryRobotStart( ObjectIndex, out start );
	}

	public DescentLevel.RobotStart Start => TryGetStart( out var start ) ? start : default;

	public void SpawnPickup( int kind, Vector3 position, Vector3 velocity )
	{
		if ( Networking.IsHost && TryGetStart( out var start ) )
			Level.SpawnRobotPickup( kind, position, velocity, start.Segment );
	}

	// AI.C do_boss_dying_frame, never inferred from object removal or unload.
	public void BossDestroyed()
	{
		if ( Networking.IsHost && TryGetStart( out var start ) )
			Level.BossDestroyed( this, start );
	}
}

public sealed partial class DescentLevel
{
	// The authored count occurs on both sides of the FUELCEN.C limit.
	// Only newly created robots and recorded kills change the difference.
	int _extraRobots;

	public void RobotKilled( DescentRobot robot, GameObject attacker = null )
	{
		if ( !Networking.IsHost || Mine == null || !robot.IsValid() || !_actors.Contains( robot.GameObject ) ) return;
		// COLLIDE.C returns through multi_explode_robot_sub before the solo kill increment.
		if ( !GeneratorMultiplayer ) _extraRobots--;
		// COLLIDE.C and FIREBALL.C award the victim's retail score only on a
		// player kill. Boss destruction is a separate, delayed exit event.
		if ( !TotalChaos && attacker.IsValid() && (attacker.GetComponentInParent<PlayerController>().IsValid() ||
			attacker.GetComponentInParent<PyroGX>().IsValid()) )
			Award( _pig.Robots[robot.RobotIndex].ScoreValue, PlayerShip( attacker ) );
	}

	public void RobotGated( DescentRobot robot )
	{
		if ( !Networking.IsHost || Mine == null || !robot.IsValid() || robot.Scene != Scene ) return;
		RegisterRobotChild( robot.GameObject );
		_extraRobots++;
	}

	// GAMESAVE.C read_object/verify_object, GAMESEQ.C StartNewLevelSub.
	// FUELCEN.C creates new objects on activation. A matcen isn't a start.
	void SpawnAuthoredRobots()
	{
		if ( !Networking.IsHost ) return;
		for ( int index = 0; index < ObjectCount; index++ )
		{
			if ( !TryRobotStart( index, out var start ) ) continue;
			var actor = CreateMineRobot( start.RobotType, new Transform( start.Position, start.Orientation ) );
			var marker = actor.AddComponent<MineRobot>();
			marker.Level = this;
			marker.ObjectIndex = index;
			marker.LightSegment = start.Segment;
			RelinkGenerator( actor, -1, start.Segment );
			ActivateMineRobot( actor );
		}
	}

	GameObject CreateMineRobot( int type, Transform pose )
	{
		var path = $"mount://descent/npc/robot_{type:00}.prefab";
		var prefab = PrefabFile.Load( path ) ?? throw new InvalidDataException( path );
		var actor = GameObject.Clone( prefab, new CloneConfig { StartEnabled = false, Transform = pose } );
		var robot = actor.GetComponent<DescentRobot>( true );
		if ( !robot.IsValid() || robot.RobotIndex != type )
		{
			actor.Destroy();
			throw new InvalidDataException( path );
		}
		_actors.Add( actor );
		return actor;
	}

	void ActivateMineRobot( GameObject actor )
	{
		if ( !Networking.IsActive ) actor.Enabled = true;
		else if ( !actor.NetworkSpawn( new NetworkSpawnOptions { StartEnabled = true, OwnerTransfer = OwnerTransfer.Fixed } ) )
		{
			actor.Destroy();
			throw new System.InvalidOperationException( $"Failed to network robot in level {LevelNumber}" );
		}
	}

	public void RegisterRobotChild( GameObject child )
	{
		if ( !Networking.IsHost || Mine == null || !child.IsValid() || child.Scene != Scene ) return;
		if ( _actors.Contains( child ) ) return;
		_actors.Add( child );
		if ( _makers != null ) RelinkGenerator( child, -1, FindSegment( child.WorldPosition ) );
	}

	internal void BossDestroyed( MineRobot robot, RobotStart start )
	{
		if ( robot.Level != this || !_actors.Contains( robot.GameObject ) ||
			_pig.Robots[start.RobotType].BossFlag == 0 ) return;
		BeginDestruction( false );
	}
}
