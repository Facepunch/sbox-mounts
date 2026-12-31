using System;
using Point = Descent.RetailMine.Point;

namespace Descent;

public sealed partial class PyroGX
{
	float _lastScrape;

	// PHYSICS.C do_physics_sim. Mine planes own wall contacts. Keep the engine
	// sweep for actors and other Sandbox solids, stopping it at the first mine hit.
	void SlideMine( int frame )
	{
		var level = _mineLevel;
		var mine = level.Mine;
		Point LocalVelocity( Vector3 v )
		{
			var d = level.WorldRotation.Inverse * v / Scale;
			return Point.FromWorldAxes( d * One );
		}
		var start = level.LocalPoint( WorldPosition );
		var position = start;
		var velocity = LocalVelocity( _velocity );
		int time = frame, initial = _segment, radius = Fixed( Radius / Scale );
		Span<int> path = stackalloc int[100];
		Span<int> segments = stackalloc int[100];
		int count = 1;
		segments[0] = initial;
		if ( velocity == default && _driver.IsValid() ) CollectAlong( WorldPosition, WorldPosition );
		for ( int attempt = 0; attempt < 8 && time > 0; attempt++ )
		{
			var delta = velocity.Scale( time );
			if ( delta == default ) break;
			var trace = mine.Sweep( level.Walls, _segment, position, position + delta, radius, path );
			if ( trace.Segment < 0 ) break;
			var end = trace.Position;
			bool backwards = trace.Blocked && (end - position).Dot( delta ) < 0;
			if ( backwards ) end = position;
			var worldEnd = level.WorldTransform.PointToWorld( end.Position );
			var other = Scene.Trace.Sphere( Radius, WorldPosition, worldEnd ).IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "trigger", "pyro_mine", "descent_surface" ).Run();
			if ( other.GameObject.IsValid() && other.GameObject.GetComponent<DescentReactor>() is { } core )
				core.Alert( GameObject );
			if ( other.StartedSolid ) break;
			if ( other.Hit )
			{
				worldEnd = other.EndPosition;
				end = level.LocalPoint( worldEnd );
			}
			int target = backwards ? _segment : other.Hit ? mine.FindSegment( end, _segment ) : trace.Segment;
			if ( target < 0 ) break;
			if ( _driver.IsValid() ) CollectAlong( WorldPosition, worldEnd );
			if ( target != _segment )
			{
				for ( int i = 1; i < trace.Count && count < 99; i++ )
				{
					segments[count++] = path[i];
					if ( path[i] == target ) break;
				}
				level.RelinkGenerator( GameObject, _segment, target );
				_segment = target;
			}
			var moved = end - position;
			position = end;
			WorldPosition = worldEnd;
			if ( !other.Hit && !trace.Blocked ) break;
			int attempted = delta.Length;
			int left = (int)((long)time * (attempted - moved.Length) / attempted);
			if ( left < 0 || left > time ) left = time;
			int elapsed = time - left;
			time = left;
			var normal = other.Hit ? LocalVelocity( other.Normal * Scale ) : trace.Normal;
			if ( !other.Hit && _driver.IsValid() )
			{
				int speed = elapsed > 0 ? -Div( moved.Dot( normal ), elapsed ) : 0;
				MineContact( trace, speed, frame, ref velocity );
				if ( GameObject.IsDestroyed ) return;
			}
			velocity += normal.Scale( -normal.Dot( velocity ) );
		}
		_velocity = level.WorldRotation * (position - start).Scale( Div( One, frame ) ).Position;
		// OBJECT.C processes crossings after all retries, only if the segment changed.
		if ( !_driver.IsValid() || initial == _segment ) return;
		for ( int i = 1; i < count && level.IsValid() && level.Mine == mine; i++ )
			for ( int side = 0; side < 6; side++ )
			{
				var s = mine.GetSide( segments[i - 1], side );
				if ( s.Child != segments[i] ) continue;
				level.Cross( s.Wall, this, _segment, position - start );
				break;
			}
	}

	// COLLIDE.C collide_player_and_wall and scrape_object_on_wall.
	void MineContact( RetailMine.TraceResult hit, int speed, int frame, ref Point velocity )
	{
		var level = _mineLevel;
		var side = level.Mine.GetSide( hit.WallSegment, hit.Side );
		int damage = Fixed( Data.ContactDamage( level.Textures( side ).Primary ) );
		if ( speed > 0 )
		{
			if ( damage > 0 ) return;
			if ( side.Wall >= 0 ) level.PlayerContact( side.Wall, _driver, WorldRotation.Forward.Dot( _velocity ) > 0 );
			int impact = speed / 128;
			if ( impact < One / 3 ) return;
			if ( speed > 128 * (One / 3) ) DescentEffects.PlayGameSound( 70, WorldPosition );
			if ( Shields > 10 ) DamageShip( impact / (float)One );
			return;
		}
		if ( damage <= 0 ) return;
		DamageShip( Mul( damage, frame ) / (float)One );
		if ( GameObject.IsDestroyed ) return;
		if ( FlightTime > _lastScrape + 0.25f || FlightTime < _lastScrape )
		{
			_lastScrape = FlightTime;
			DescentEffects.PlayGameSound( 151, WorldPosition );
		}
		int RandomFix() => level.Random15() - 16384;
		var noise = new Point( RandomFix() | 1, RandomFix(), RandomFix() ).QuickUnit();
		var direction = (side.Planes.First + noise.Scale( One / 8 )).QuickUnit();
		velocity += direction.Scale( 8 * One ).Scale( Div( One, Fixed( Data.Ship.Mass ) ) );
		_spin.x = (RandomFix() / 2) / (float)One;
		_spin.z = -(RandomFix() / 2) / (float)One;
	}
}
