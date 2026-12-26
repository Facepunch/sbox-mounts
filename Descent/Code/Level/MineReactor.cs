using System;

namespace Descent;

public sealed partial class DescentLevel
{
	public bool ReactorDestroyed => _materials?.Critical == true;
	public int SecondsLeft { get; private set; }
	public event Action MineExploded;
	int _elapsed, _flashAngle, _duration;

	void BuildReactor()
	{
		RetailMine.Placement reactor = null;
		foreach ( var obj in Mine.Objects.Span )
		{
			if ( obj.Type == 9 ) reactor ??= obj;
			if ( TryRobotStart( obj.Index, out var start ) && _pig.Robots[start.RobotType].BossFlag != 0 ) return;
		}
		if ( reactor == null ) return;
		var go = Child( "Control center" );
		go.LocalPosition = reactor.Position.Position;
		go.LocalRotation = Rotation.LookAt( reactor.Forward.Direction, reactor.Up.Direction );
		int model = _pig.ReactorModel();
		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = Model.Load( $"mount://descent/models/model_{model:00}.vmdl" );
		var collider = go.AddComponent<SphereCollider>();
		collider.Radius = reactor.Size / 65536f * PolyModelLoader.UnitScale;
		var core = go.AddComponent<DescentReactor>();
		_core = core;
		core.Initialize( this, _pig.DeadModel( model ), collider.Radius );
		core.PrepareGuns( reactor, _pig );
	}

	// CNTRLCEN.C also calls this with no reactor on boss death.
	public void DestroyControlCenter( Vector3 position ) => BeginDestruction( true );

	internal void BeginDestruction( bool reactorHit, GameObject attacker = null )
	{
		if ( !Networking.IsHost || Mine == null || ReactorDestroyed ) return;
		foreach ( var link in Mine.Reactor.Span ) Walls.Toggle( WallIndex( link.Segment, link.Side ) );
		_materials.Critical = true;
		// COLLIDE.C awards CONTROL_CEN_SCORE for reactor damage. AI.C invokes
		// the wall/countdown sequence directly when the boss finishes dying.
		if ( reactorHit ) Award( 5000, PlayerShip( attacker ) ?? _levelShip );
		_elapsed = _flashAngle = 0;
		_duration = SecondsLeft = 30 + (4 - Math.Clamp( DescentRobot.GlobalDifficulty, 0, 4 )) * 5;
	}

	// FUELCEN.C uses RealFrameTime for the timer. GAME.C clamps FrameTime for the lighting cycle.
	void Countdown( int delta, int frame )
	{
		if ( !ReactorDestroyed || _elapsed < 0 || Result.HasValue ) return;
		int old = _elapsed;
		int end = _duration * 65536;
		if ( Networking.IsHost )
		{
			int x = Random15() - 16384, z = Random15() - 16384;
			_rock = PyroGX.Rock( old == 0 ? 0 : SecondsLeft, x, z );
			if ( _network.IsValid() ) _network.Shake = (ushort)x | (z << 16);
			foreach ( var ship in Scene.GetAllComponents<PyroGX>() )
				if ( ship.GetOccupant().IsValid() && FindSegment( ship.WorldPosition ) >= 0 )
					ship.ReactorShake( old == 0 ? 0 : SecondsLeft, x, z );
		}
		_elapsed += delta;
		int white = Math.Max( 0, (_elapsed - end) / 4096 );
		if ( white <= 10 ) _flashAngle = (_flashAngle + frame) & 65535;
		_materials.Flash( MineLighting.Flash( _flashAngle ), Math.Min( 63, white ) );
		SecondsLeft = _duration - (_elapsed >> 16);
		void Sound( int sound ) => LocalSample( sound, 3 );
		if ( old < end - 835584 && _elapsed >= end - 835584 ) Sound( 113 );
		if ( (old >> 16) != (_elapsed >> 16) )
		{
			if ( SecondsLeft is >= 0 and < 10 ) Sound( 100 + SecondsLeft );
			if ( (_elapsed >> 16) == 1 ) Sound( 114 );
		}
		if ( _elapsed < end )
		{
			if ( _elapsed > 5 * 65536 && old / 42598 != _elapsed / 42598 ) Sound( 32 );
		}
		else
		{
			if ( old < end ) Sound( 33 );
			if ( white > 64 )
			{
				_elapsed = -1;
				if ( Networking.IsHost && RoundMode )
				{
					PlayerExit( _levelShip, false, true );
					if ( _guests != null ) foreach ( var guest in _guests ) PlayerExit( guest, false, true );
					MineExploded?.Invoke();
					return;
				}
				ResolveExit( _levelShip, false, true );
				MineExploded?.Invoke();
				if ( Result is { } result ) FinishLevel( result );
			}
		}
	}

	void WallFireball( int index, int number )
	{
		var wall = Mine.Walls.Span[index];
		RetailMine.Point Vertex( int i ) => Mine.Points.Span[Mine.Corner( wall.Segment, wall.Side, i )];
		var origin = Vertex( 1 );
		var point = origin + (Vertex( 0 ) - origin).Scale( Random15() * 2 )
			+ (Vertex( 2 ) - origin).Scale( Random15() * 2 );
		int radius = 0x48000 + 0x90000 * number / 32;
		point += Mine.GetSide( wall.Segment, wall.Side ).Planes.First.Scale( radius * (32 - number) / 32 );
		var world = WorldTransform.PointToWorld( point.Position );
		DescentEffects.PlayClip( 2, world, radius / 65536f * PolyModelLoader.UnitScale );
		if ( (number & 3) == 0 && Networking.IsHost ) WallBlast( wall.Segment, world );
	}

	public event Action<int, Vector3> WallBlastTriggered;

	// FIREBALL.C object_create_badass_explosion with no parent. The reactor
	// rejects unowned damage. Robot handling belongs to the NPC subscriber.
	void WallBlast( int segment, Vector3 origin )
	{
		WallBlastTriggered?.Invoke( segment, origin );
		foreach ( var ship in Scene.GetAllComponents<PyroGX>() )
		{
			if ( !ship.GetOccupant().IsValid() ) continue;
			var delta = LocalPoint( ship.WorldPosition ) - LocalPoint( origin );
			int distance = delta.QuickLength();
			if ( distance >= 20 * 65536 ) continue;
			var hit = TraceMine( origin, ship.WorldPosition, 16 * PolyModelLoader.UnitScale / 65536, TraceMode.Sight, segment );
			if ( hit.Blocked || hit.Segment < 0 ) continue;
			int damage = 4 * 65536 - distance * 4 / 20;
			int strength = 50 * 65536 - distance * 50 / 20;
			ship.WallShock( this, delta.QuickUnit().Scale( strength ), damage );
		}
	}
}

public sealed partial class PyroGX
{
	internal int CountdownSeconds => _mineLevel.IsValid() && _mineLevel.ReactorDestroyed && !_mineLevel.Result.HasValue ? _mineLevel.SecondsLeft : -1;
	internal void ReactorShake( int seconds, int x, int z )
	{
		_spin += Rock( seconds, x, z );
	}

	internal static Vector3 Rock( int seconds, int x, int z )
	{
		int strength = 3 * One / 16 + (16 - Math.Min( seconds, 16 )) * One / 32;
		return new( Mul( x, strength ) / (float)One, 0, -Mul( z, strength ) / (float)One );
	}

	internal void WallShock( DescentLevel level, RetailMine.Point force, int damage )
	{
		_velocity += level.WorldRotation * force.Scale( Div( One, Fixed( Data.Ship.Mass ) ) ).Position;
		TurnFromForce( level.WorldRotation * force.Ratio( 1, 2 ).Direction );
		DamageShip( damage / (float)One );
	}
}

public sealed partial class DescentReactor : Component, Component.IDamageable
{
	DescentLevel _level;
	public DescentLevel Level => _level;
	int _dead;
	float _radius;
	public float Shields { get; private set; }
	internal void Initialize( DescentLevel level, int dead, float radius )
	{
		_level = level;
		_dead = dead;
		_radius = radius;
		Shields = 200 + (level.LevelNumber > 0 ? 50 : -100) * level.LevelNumber;
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || !_level.IsValid() || _level.Mine == null || _level.ReactorDestroyed || !hit.Attacker.IsValid() ) return;
		if ( !hit.Tags.Has( "explosion" ) ) DescentEffects.PlayClip( 2, hit.Position, _radius / 4 );
		if ( !hit.Attacker.GetComponentInParent<PlayerController>().IsValid() && !hit.Attacker.GetComponentInParent<PyroGX>().IsValid() ) return;
		Alert( hit.Attacker );
		DescentEffects.PlayGameSound( 30, hit.Position );
		Shields -= hit.Damage;
		if ( Shields >= 0 ) return;
		_level.BeginDestruction( true, hit.Attacker );
		DescentEffects.PlayGameSound( 31, WorldPosition );
		DescentEffects.PlayClip( 2, WorldPosition, _radius * 2.5f );
		ShowDestroyed();
	}

	internal void ShowDestroyed()
	{
		if ( _dead >= 0 ) GetComponent<ModelRenderer>().Model = Model.Load( $"mount://descent/models/model_{_dead:00}.vmdl" );
		else GameObject.Destroy();
	}

	internal void SimulateEffects( int frame )
	{
		if ( !Networking.IsHost || !_level.IsValid() || !_level.ReactorDestroyed || _level.SecondsLeft <= 0 ) return;
		_level.SmallFireball( WorldPosition, _radius, 3, frame );
	}
}
