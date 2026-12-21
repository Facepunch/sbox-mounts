using Sandbox;
using System;

namespace SourceEngine2.Base;

// The host advances the path. Clients, including late joiners, receive the normal object transform.
[Hide]
sealed class PathMover : Component
{
	[Property] public Spline[] Routes { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public bool Orient { get; set; }
	[Property] public float StartDistance { get; set; }
	[Property] public Vector2 RepeatDelay { get; set; }
	[Property] public bool StartMoving { get; set; }

	int route = -1;
	float distance;
	TimeUntil start;

	protected override void OnStart()
	{
		if ( StartMoving ) Begin( 0 );
	}

	internal void Begin( float delay )
	{
		if ( IsProxy || route >= 0 ) return;
		start = delay;
		route = 0;
		distance = StartDistance;
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || route < 0 || start > 0 ) return;
		var path = Routes[route];
		distance += Speed * Time.Delta;
		if ( path.IsLoop ) distance %= path.Length;
		var sample = path.SampleAtDistance( Math.Min( distance, path.Length ) );
		LocalPosition = sample.Position;
		if ( Orient && sample.Tangent.LengthSquared > 0 ) LocalRotation = Rotation.LookAt( sample.Tangent );
		if ( distance < path.Length ) return;

		if ( RepeatDelay.y <= 0 )
		{
			route = -1;
			return;
		}
		start = Game.Random.Float( RepeatDelay.x, RepeatDelay.y );
		route = (route + 1) % Routes.Length;
		distance = 0;
	}
}
