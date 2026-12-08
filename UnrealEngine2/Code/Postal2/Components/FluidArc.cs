using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class FluidArc( int count, Vector3 origin )
{
	readonly (Vector3 Position, Vector3 Velocity)[] samples = CreateSamples( count, origin );
	int newest;
	float elapsed;

	static (Vector3 Position, Vector3 Velocity)[] CreateSamples( int count, Vector3 origin )
	{
		var points = new (Vector3 Position, Vector3 Velocity)[count];
		for ( int i = 0; i < points.Length; i++ ) points[i].Position = origin;
		return points;
	}

	public SceneTraceResult Trace( SceneTrace trace, Vector3 start, Vector3 velocity, Vector3 acceleration, float interval, float dt )
	{
		elapsed += dt;
		while ( elapsed > interval )
		{
			newest = (newest + samples.Length - 1) % samples.Length;
			samples[newest] = (start, velocity);
			elapsed -= interval;
		}
		SceneTraceResult hit = default;
		for ( int i = 0; i < samples.Length; i++ )
		{
			ref var point = ref samples[(newest + i) % samples.Length];
			point.Velocity += acceleration * dt;
			point.Position += point.Velocity * dt;
			if ( !hit.Hit && start != point.Position )
				hit = trace.Ray( start, point.Position ).Run();
			start = point.Position;
		}
		return hit;
	}
}
