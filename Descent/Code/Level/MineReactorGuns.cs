using System;
using Point = Descent.RetailMine.Point;

namespace Descent;

// CNTRLCEN.C keeps one firing clock per local player. The host runs each
// pilot's clock against the same four immutable gun transforms.
public sealed partial class PyroGX
{
	internal bool CoreAlert;
	internal int CoreDelay;
}

public sealed partial class DescentReactor
{
	readonly record struct Gun( Point Origin, Point Direction );
	Gun[] _guns;
	Point _center;
	int _segment;

	internal void PrepareGuns( RetailMine.Placement obj, PigFile pig )
	{
		if ( !Networking.IsHost ) return;
		_segment = obj.Segment;
		_center = obj.Position;
		bool connected = false;
		for ( int i = 0; i < 6; i++ ) if ( Level.Neighbor( _segment, i ) != -1 ) connected = true;
		if ( !connected ) return;
		if ( pig.ReactorGunCount is < 1 or > 4 ) throw new InvalidDataException( "Invalid reactor gun table" );
		_guns = new Gun[pig.ReactorGunCount];
		Point Rotate( Point v ) => obj.Right.Scale( v.X ) + obj.Up.Scale( v.Y ) + obj.Forward.Scale( v.Z );
		for ( int i = 0; i < _guns.Length; i++ )
			_guns[i] = new( _center + Rotate( pig.ReactorGun( i, false ) ), Rotate( pig.ReactorGun( i, true ) ) );
	}

	internal void Alert( GameObject attacker )
	{
		var ship = attacker.GetComponentInParent<PyroGX>();
		var player = attacker.GetComponentInParent<PlayerController>();
		if ( !ship.IsValid() && player.IsValid() )
			foreach ( var candidate in Scene.GetAllComponents<PyroGX>() )
				if ( candidate.SimulationOwner == Level && candidate.GetOccupant() == player ) { ship = candidate; break; }
		if ( !ship.IsValid() || ship.SimulationOwner != Level ) return;
		ship.CoreAlert = true;
		if ( ship.GetOccupant() is { } pilot && pilot.IsValid() ) DescentCloak.RefreshBelief( pilot.GameObject );
	}

	// AI.C and LASER.C both use FQ_TRANSWALL with object checks.
	bool Clear( Vector3 end, float radius, PyroGX target )
	{
		var wall = Level.TraceMine( WorldPosition, end, radius, DescentLevel.TraceMode.Sight, _segment );
		if ( wall.Blocked || wall.Segment < 0 ) return false;
		var trace = Scene.Trace.Ray( WorldPosition, end ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "descent_surface" ).WithoutTriggers();
		if ( radius > 0 ) trace = trace.Radius( radius );
		var hit = trace.Run();
		return (!hit.Hit && !hit.StartedSolid) || (target.IsValid() && hit.GameObject.IsValid() &&
			(hit.GameObject.GetComponentInParent<PyroGX>() == target ||
			 hit.GameObject.GetComponentInParent<PlayerController>() == target.GetOccupant()));
	}

	int BestGun( Point target )
	{
		int best = -1, score = -1;
		for ( int i = 0; i < _guns.Length; i++ )
		{
			int dot = _guns[i].Direction.Dot( (target - _guns[i].Origin).QuickUnit() );
			if ( dot > score ) { best = i; score = dot; }
		}
		return best;
	}

	internal void TrackPilot( PyroGX ship, bool multi )
	{
		if ( _guns == null || !ship.IsValid() || !ship.Active || ship.PilotExploded || ship.FinishState != 0 ) return;
		var pilot = ship.GetOccupant();
		if ( !pilot.IsValid() ) return;
		if ( !ship.CoreAlert )
		{
			if ( (Level.SimulationTicks & 7) != 0 || (Level.LocalPoint( ship.WorldPosition ) - _center).QuickLength() >= 200 * 65536 ) return;
			ship.CoreAlert = Clear( ship.WorldPosition, PolyModelLoader.UnitScale / 4, ship );
			ship.CoreDelay = 0;
			return;
		}
		if ( ship.CoreDelay >= 0 ) { ship.CoreDelay -= MineClock.Frame; return; }
		var target = Level.LocalPoint( DescentCloak.ReactorBelief( pilot.GameObject ) ?? ship.WorldPosition );
		int best = BestGun( target );
		if ( best < 0 ) return;
		var gun = _guns[best];
		var delta = target - gun.Origin;
		int distance = delta.QuickLength();
		if ( distance > 300 * 65536 ) { ship.CoreAlert = false; return; }
		var muzzle = Level.WorldTransform.PointToWorld( gun.Origin.Position );
		int skill = Math.Clamp( DescentRobot.GlobalDifficulty, 0, 4 );
		void Fire( Point direction )
		{
			if ( Clear( muzzle, 0, null ) ) DescentShot.ReactorFire( this, muzzle, Level.WorldRotation * direction.Direction, skill );
		}
		var aim = delta.Unit( distance );
		Fire( aim );
		if ( Level.Random15() < 32767 / 4 )
		{
			int Axis() => Level.Random15() - 16384;
			var noise = new Point( Axis() | 1, Axis(), Axis() ).QuickUnit();
			Fire( (aim + noise.Scale( 16384 )).QuickUnit() );
		}
		ship.CoreDelay = (5 - skill) * (multi ? 32768 : 16384);
	}
}
