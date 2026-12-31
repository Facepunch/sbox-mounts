using System;

namespace Descent;

public sealed partial class DescentRobot
{
	// Only host-authored OBJ_ROBOTs have placement metadata. Children inherit
	// level lifetime and geometry, never their parent's contents or home.
	MineRobot _placement;
	bool _generated, _leavingGenerator;
	DescentLevel _mine;
	int _segment = -1, _home = -1;
	int _behavior = Normal;
	const int Still = 0x80, Normal = 0x81, RunFrom = 0x83, Station = 0x85;

	// FUELCEN.C constructs the path immediately after the type roll. OnStart
	// can be deferred past other stations, so prepare before activation.
	internal void PrepareGeneratorRoute( MineGeneratedRobot generated )
	{
		if ( _generated || !Networking.IsHost ) return;
		_mine = generated.Level;
		_segment = generated.Segment;
		_generated = _leavingGenerator = true;
		_runFrom = RobotIndex == 10;
		_behavior = _runFrom ? RunFrom : Normal;
		if ( (uint)_segment < _mine.SegmentCount ) PlanRoute( -2, 6, -1 );
	}

	// FIREBALL.C consumes X, Y, Z in mine space before the pickup life roll.
	Vector3 MineScatter()
	{
		int Axis() => (_mine.Random15() - 16384) * 2;
		var offset = new RetailMine.Point( Axis(), Axis(), Axis() );
		return _mine.WorldRotation * offset.Direction;
	}

	void InitMineRobot()
	{
		// FUELCEN.C create_morph_robot. The generator owns placement,
		// facing and station identity. Retain only the live navigation state.
		if ( GetComponent<MineGeneratedRobot>() is { } generated && generated.Level.IsValid() )
		{
			PrepareGeneratorRoute( generated );
			SetCloak( Info.CloakType == 1 );
			return;
		}
		_placement = GetComponent<MineRobot>();
		if ( !_placement.IsValid() || !_placement.TryGetStart( out var start ) ) return;
		_mine = _placement.Level;
		_segment = start.Segment;
		// AI.C init_ai_object resets state, goal, awareness and velocity.
		// CURRENT_GUN remains the last fired gun. The pose code uses one-based guns.
		_behavior = start.Behavior == 0 ? Normal : start.Behavior;
		_home = start.HideSegment;
		_runFrom = _behavior == RunFrom;
		_nextGunIndex = start.AiFlags.IsEmpty ? 0 : start.AiFlags.Span[0];
		SetCloak( Info.CloakType == 1 );
	}

	// COLLIDE.C collide_robot_and_materialization_center. The caller
	// supplies the scaled impulse and owns the contact clip and sound.
	public void GeneratorContact( Vector3 force )
	{
		if ( !Networking.IsHost || IsProxy || Dead || Health <= 0 || GameMount.Current?.Pig == null ) return;
		var delta = force / Info.Mass;
		if ( _morphEnd.HasValue && _morphStarted ) _spawnVelocity += delta;
		else Velocity += delta;
		var hit = new DamageInfo( 1, null, null ) { Position = WorldPosition, Origin = WorldPosition };
		hit.Tags.Add( "descent_generator" );
		((IDamageable)this).OnDamage( hit );
	}

	void DropContents()
	{
		var info = Info;
		int kind = info.ContainsType, id = info.ContainsId, count;
		bool authored = false;
		// FIREBALL.C: explicit contents bypass both the probability roll and
		// the optional Sandbox random-drop switch.
		if ( _placement.IsValid() && _placement.TryGetStart( out var start ) && start.ContainsCount > 0 )
		{
			authored = true;
			kind = start.ContainsType;
			id = start.ContainsId;
			count = start.ContainsCount;
		}
		else
		{
			if ( kind != 2 && !(kind == 7 && DescentDrop.Drops && DescentDrop.Supported( id )) ) return;
			if ( info.ContainsCount <= 0 || Game.Random.Int( 0, 15 ) >= info.ContainsProbability ) return;
			count = Game.Random.Int( 1, info.ContainsCount );
		}
		// descent_spawn.lua timer.Simple(0). Explicit mine contents and
		// map-managed pickups follow FIREBALL.C instead.
		if ( !authored && (kind == 2 || !_placement.IsValid()) )
		{
			Shared.QueueRelease( CaptureRelease( kind, id, count ) );
			return;
		}
		if ( kind == 2 )
		{
			var spawn = CaptureRelease( kind, id, count );
			for ( int i = 0; i < count; i++ ) SpawnChild( Scene, spawn, this, false );
			return;
		}
		if ( kind != 7 ) return;

		bool multi = Connection.All.Count > 1;
		if ( multi && id == 0 ) id = 25;
		if ( !multi && !SelectMinePowerup( ref id, ref count ) ) return;
		float scale = QuickMagnitude( Velocity ) + 32 * MovementScale;
		for ( int i = 0; i < count; i++ )
		{
			var velocity = Velocity + MineScatter() * scale;
			if ( multi && id is >= 4 and <= 6 ) velocity = Vector3.Zero;
			_placement.SpawnPickup( id, WorldPosition, velocity );
		}
	}

	// FIREBALL.C maybe_replace_powerup_with_energy, weapon_nearby depth 3.
	bool SelectMinePowerup( ref int id, ref int count )
	{
		if ( id is not (12 or 13 or 14 or 15 or 16 or 22 or 23) ) return true;
		var pilot = Scene.GetAllComponents<PyroGX>().FirstOrDefault( p => p.GetOccupant().IsValid() );
		if ( (id is 13 or 22) && pilot.IsValid() && pilot.Vulcan >= 784 ) return false;
		if ( id == 22 ) return true;
		bool duplicate = pilot.IsValid() && pilot.OwnsMinePickup( id );
		int here = _mine.FindSegment( WorldPosition, _segment );
		if ( !duplicate && here >= 0 )
		{
			foreach ( var item in Scene.GetAllComponents<PyroPickup>() )
			{
				if ( item.Taken || item.Kind != id || item.Level != _mine ) continue;
				int there = _mine.FindSegment( item.WorldPosition, here );
				if ( there >= 0 && Nearby( here, there, 3 ) ) { duplicate = true; break; }
			}
		}
		if ( !duplicate ) return true;
		if ( id == 23 || _mine.Random15() <= 16384 ) return false;
		count = 1;
		id = id == 13 ? 22 : 1;
		return true;
	}

	bool Nearby( int from, int to, int depth )
	{
		if ( from == to ) return true;
		if ( depth <= 1 ) return false;
		for ( int side = 0; side < 6; side++ )
		{
			int next = _mine.Neighbor( from, side );
			if ( next >= 0 && Nearby( next, to, depth - 1 ) ) return true;
		}
		return false;
	}
}

public sealed partial class PyroGX
{
	internal bool OwnsMinePickup( int id ) => id == 12 ? Quad : id is >= 13 and <= 16 && (_owned & (1 << (id - 12))) != 0;
}
