using System;
using Point = Descent.RetailMine.Point;

namespace Descent;

public sealed partial class DescentLevel
{
	// FIREBALL.C object_create_egg. NPC code selects contents and launch
	// velocity. The mine owns movement, lifetime and normal Pyro collection.
	sealed class RobotPickup
	{
		internal GameObject Actor;
		internal Point Velocity;
		internal int Segment, Radius, Life;
	}
	readonly List<RobotPickup> _robotPickups = [];

	internal void SpawnRobotPickup( int kind, Vector3 position, Vector3 velocity, int hint )
	{
		if ( !Networking.IsHost || Mine == null ) return;
		int segment = FindSegment( position, hint );
		var info = _pig.Pickup( kind );
		if ( segment < 0 || info.Size <= 0 || info.Clip < 0 ) return;
		bool multi = Networking.IsActive && Connection.All.Count > 1;
		int life = 0;
		if ( kind is 1 or 2 or 10 or 11 )
			life = (Random15() + 3 * 65536) * (multi ? 32 : 64);
		if ( multi && kind is 4 or 5 or 6 ) velocity = default;
		var go = new GameObject( false, $"Robot powerup {kind}" )
		{
			WorldPosition = position,
			NetworkMode = NetworkMode.Object
		};
		go.Tags.Add( "trigger" );
		var item = go.AddComponent<PyroPickup>();
		item.Level = this;
		item.LightSegment = segment;
		item.Kind = kind;
		_robotPickups.Add( new()
		{
			Actor = go,
			Segment = segment,
			Radius = (int)(info.Size * 65536),
			Life = life,
			Velocity = Point.FromWorldAxes( WorldRotation.Inverse * velocity * (65536f / PolyModelLoader.UnitScale) )
		} );
		go.Enabled = true;
		if ( Networking.IsActive ) go.NetworkSpawn();
	}

	void TickRobotPickups()
	{
		if ( _robotPickups.Count == 0 ) return;
		Span<int> path = stackalloc int[100];
		for ( int i = _robotPickups.Count - 1; i >= 0; i-- )
		{
			var drop = _robotPickups[i];
			if ( !drop.Actor.IsValid() ) { _robotPickups.RemoveAt( i ); continue; }
			if ( drop.Life > 0 && (drop.Life -= MineClock.Frame) <= 0 )
			{
				var p = drop.Actor.WorldPosition;
				DescentEffects.PlayClip( 62, p, 3.5f * PolyModelLoader.UnitScale );
				int sound = _pig.ClipSound( 62 );
				if ( sound >= 0 ) DescentEffects.PlayGameSound( sound, p );
				drop.Actor.Destroy();
				_robotPickups.RemoveAt( i );
				continue;
			}
			if ( drop.Velocity == default ) continue;
			// PHYSICS.C PF_BOUNCE, drag 512, three attempts for non-player objects.
			var origin = LocalPoint( drop.Actor.WorldPosition );
			var pos = origin;
			var velocity = drop.Velocity.Scale( 65536 - 512 );
			int time = MineClock.Frame;
			for ( int attempt = 0; attempt < 3 && time > 0; attempt++ )
			{
				var delta = velocity.Scale( time );
				if ( delta == default ) break;
				var hit = Mine.Sweep( Walls, drop.Segment, pos, pos + delta, drop.Radius, path );
				if ( hit.Segment < 0 ) break;
				var moved = hit.Position - pos;
				if ( moved.Dot( delta ) >= 0 ) { pos = hit.Position; drop.Segment = hit.Segment; }
				if ( !hit.Blocked ) break;
				int distance = delta.Length;
				int left = (int)((long)time * (distance - moved.Length) / distance);
				if ( left >= 0 && left <= time ) time = left;
				velocity += hit.Normal.Scale( -2 * hit.Normal.Dot( velocity ) );
			}
			drop.Velocity = (pos - origin).Scale( 65536 * MineClock.Hz );
			drop.Actor.WorldPosition = WorldTransform.PointToWorld( pos.Position );
		}
	}
}
