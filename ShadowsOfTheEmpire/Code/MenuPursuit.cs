using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

// Host scratch per actor. Forget the identity immediately on invalidation.
// Unseen actors supply no live position, only the last direct observation.
internal struct MenuPursuit
{
	internal Component Enemy;
	internal Vector3 Last;
	internal bool Seen;
	float scan, expires, detourUntil;
	internal void Hear( Component actor, Vector3 at )
	{
		if ( Seen ) return;
		Enemy = actor;
		Last = at;
		expires = Time.Now + 4;
	}
	Vector3 detour, destination;
	Vector3[] corners;
	int first, count, hand;
	float retry, nextPlan;

	void ResetRoute()
	{
		first = count = hand = 0;
		detourUntil = retry = 0;
	}

	// The scene shares the existing path budget with menu infantry.
	// Query only on obstruction. Physics still decides every actual stride.
	void Plan( Scene scene, EchoEncounter encounter, Vector3 start, Vector3 goal )
	{
		if ( Time.Now < nextPlan || !encounter.IsValid() ) return;
		var mesh = scene.NavMesh;
		if ( !mesh.IsEnabled || mesh.IsGenerating ) { nextPlan = Time.Now + 1.5f; return; }
		if ( !encounter.ReserveInfantryPath() ) return;
		nextPlan = Time.Now + 1.5f;
		var path = mesh.CalculatePath( new() { Start = start, Target = goal.WithZ( start.z ) } );
		if ( !path.IsValid || path.Points.Count < 2 ) return;
		corners ??= new Vector3[12];
		first = count = 0;
		destination = goal;
		for ( int i = 0; i < path.Points.Count && count < corners.Length; ++i )
			corners[count++] = path.Points[i].Position;
	}

	Vector3 RouteStep( Vector3 start, float length )
	{
		while ( first < count )
		{
			var delta = (corners[first] - start).WithZ( 0 );
			if ( delta.Length > Math.Max( 2, length ) ) return delta.Normal * length;
			first++;
		}
		return default;
	}

	internal void Update( Component owner, Vector3 eye, Component priority = null, float verticalLimit = float.MaxValue )
	{
		if ( Enemy != null && !ImperialTargets.Hostile( Enemy, owner ) )
		{
			Enemy = null;
			Seen = false;
			scan = expires = 0;
			ResetRoute();
		}
		if ( Time.Now < scan ) return;
		if ( !ImperialTargets.Hostile( priority, owner ) ||
			Math.Abs( ImperialTargets.Center( priority ).z - eye.z ) > verticalLimit ||
			!EchoPursuit.Clear( owner, eye, priority, ImperialTargets.Center( priority ) ) )
			priority = ImperialTargets.Nearest( owner, eye, Vector3.Zero, -1, 16000f * 16000, true, verticalLimit: verticalLimit );
		Seen = priority.IsValid();
		if ( Seen )
		{
			if ( Enemy != priority ) ResetRoute();
			Enemy = priority;
			Last = ImperialTargets.Center( priority );
			expires = Time.Now + 4;
		}
		else if ( Time.Now >= expires ) Enemy = null;
		scan = Time.Now + (Enemy.IsValid() ? .2f : .6f) + Game.Random.Float( 0, .15f );
	}

	// Sweep the actual step and reject unsupported ground. A blocked step
	// alone triggers a bounded fan search, then hold the detour briefly.
	internal bool Advance( Component actor, Vector3 step, float radius, float height, ref float floor, EchoEncounter encounter, Vector3 goal )
	{
		var start = actor.WorldPosition.WithZ( floor );
		var size = new Vector3( 2*radius, 2*radius, height );
		var lift = Vector3.Up * (height*.5f + 8);
		float length = step.Length;
		if ( length <= 0 || Time.Now < retry ) return false;
		Vector3 wall = default;
		bool Supported( Vector3 delta, out Vector3 landing )
		{
			landing = default;
			var at = start + delta;
			var down = actor.Scene.Trace.Ray( at + Vector3.Up * 18, at - Vector3.Up * 36 )
				.IgnoreGameObjectHierarchy( actor.GameObject ).WithoutTags( "trigger", "npc", "player" ).Run();
			if ( !down.Hit || down.StartedSolid || down.Normal.z < .6f ) return false;
			landing = down.EndPosition;
			var result = actor.Scene.Trace.Box( size, start + lift, landing + lift )
				.IgnoreGameObjectHierarchy( actor.GameObject ).WithoutTags( "trigger" ).Run();
			if ( result.Hit && !result.StartedSolid ) wall = result.Normal.WithZ( 0 );
			return !result.Hit && !result.StartedSolid;
		}

		// A one-time transformation offset must not reuse a pursuit route.
		bool moving = encounter.IsValid();
		if ( !moving || first < count && (destination - goal).LengthSquared > 128*128 ) ResetRoute();
		bool held = Time.Now < detourUntil;
		var route = RouteStep( start, length );
		var stride = held ? detour * length : route.LengthSquared > 0 ? route : step;
		if ( !Supported( stride, out var landing ) )
		{
			if ( !moving ) return false;
			first = count = 0;
			Plan( actor.Scene, encounter, start, goal );
			var next = RouteStep( start, length );
			if ( next.LengthSquared > 0 && Supported( next, out landing ) ) detourUntil = 0;
			else
			{
				first = count = 0;
				// Use the surface tangent, not the target bearing, which changes
				// as we move and otherwise reverses the detour halfway along.
				var tangent = wall.LengthSquared > .25f ? Vector3.Cross( Vector3.Up, wall ).Normal :
					Vector3.Cross( Vector3.Up, step.Normal );
				if ( hand == 0 ) hand = tangent.Dot( goal - start ) >= 0 ? 1 : -1;
				if ( held && tangent.Dot( detour ) < 0 ) hand = -1;
				else if ( held && tangent.Dot( detour ) > 0 ) hand = 1;
				detour = default;
				// Stay on one side of a wall until a forward stride clears.
				// Probe ahead and recheck the exact step, including its floor.
				for ( int i = 1; i <= 6; ++i )
				{
					float angle = i <= 2 ? 0 : i <= 4 ? 45 : -45;
					var direction = Rotation.FromYaw( angle * hand ) * tangent * (i%2 == 0 ? -hand : hand);
					if ( !Supported( direction * Math.Max( radius, length ), out _ ) ||
						!Supported( direction * length, out landing ) ) continue;
					if ( i%2 == 0 ) hand = -hand;
					detour = direction;
					break;
				}
				if ( detour.LengthSquared == 0 )
				{
					retry = Time.Now + .45f;
					detourUntil = 0;
					return false;
				}
				detourUntil = Time.Now + .45f;
			}
		}
		floor = landing.z;
		actor.WorldPosition = landing;
		return true;
	}
}
