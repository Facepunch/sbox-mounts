using Sandbox;

namespace SourceEngine2.CounterStrike2;

public sealed partial class Projectile
{
	// CS2 sweeps an axis-aligned hull twice per 64 Hz tick. The model tumbles
	// independently so its rotation can't change the contact point or trajectory.
	const float Step = 1f / 128;
	const float SmokeDelay = 78f / 64;
	const float SeparationSpeed = 1f / 32;
	internal static readonly Vector3 Hull = Vector3.One * 4;

	Vector3 velocity;
	Vector3 spin;
	float remainder;
	int steps, flightLimit;
	bool bounced, atRest;
	byte smokeOffset;

	internal void Launch( Vector3 speed )
	{
		velocity = speed;
		var axis = WorldRotation.Right;
		WorldRotation *= Rotation.FromRoll( -20 );
		spin = WorldRotation.Inverse * axis * 1500;
	}

	bool AdvanceFlight()
	{
		remainder += Time.Delta;
		var trace = Scene.Trace.Size( Hull ).WithoutTags( "trigger", "playerclip", "projectile" );
		var position = WorldPosition;
		while ( remainder >= Step && !atRest && steps < flightLimit )
		{
			remainder -= Step;
			var fall = Vector3.Down * (320 * Step);
			var end = position + (velocity + fall * 0.5f) * Step;
			velocity += fall;
			var start = position;
			var sweep = trace.FromTo( position, end );
			if ( !bounced && Attacker.IsValid() ) sweep = sweep.IgnoreGameObjectHierarchy( Attacker );
			var hit = sweep.Run();
			position = hit.EndPosition;
			if ( hit.StartedSolid )
			{
				atRest = true;
				velocity = default;
				break;
			}
			if ( hit.Hit )
			{
				if ( Incendiary && hit.Normal.z >= Inferno.FloorNormal )
				{
					Ignite( position );
					return false;
				}
				Rebound( hit );
				if ( !atRest )
					position = trace.FromTo( position, position + velocity * (Step * (1 - hit.Fraction)) ).Run().EndPosition;
			}
			steps++;
			// Smoke checks speed once per server tick and blooms on the next one.
			// At the apex of a vertical throw it can trigger without touching the ground.
			if ( Kind == "smokegrenade" && flightLimit == int.MaxValue
				&& (atRest || (steps % 2 == 0 && steps * Step >= SmokeDelay && velocity.LengthSquared <= 0.1f * 0.1f)) )
			{
				smokeOffset = SmokeGrid.SourceOffset( position - start );
				flightLimit = steps + steps % 2 + 2;
				fuse = System.Math.Max( fuse, flightLimit * Step - fuse.Passed );
			}
			if ( steps % 2 != 0 || atRest ) continue;
			if ( spin.LengthSquared > 0 )
			{
				if ( !bounced && spin.Normal.Dot( Vector3.Right ) < 0.995f )
					spin = Vector3.Lerp( spin.Normal, Vector3.Right, 0.03f ).Normal * spin.Length;
				spin *= 0.995f;
				WorldRotation *= Rotation.FromAxis( spin.Normal, spin.Length / 64 );
			}
		}
		WorldPosition = position;
		return true;
	}

	void Rebound( in SceneTraceResult hit )
	{
		bounced = true;
		var normal = hit.Normal;
		var actor = hit.GameObject?.GetComponentInParent<PlayerController>()?.GameObject
			?? hit.GameObject?.GetComponentInParent<Sandbox.Npcs.BaseNpc>()?.GameObject;
		if ( actor?.GetComponent<IDamageable>() is { } victim )
		{
			var info = new DamageInfo( 2, Attacker.IsValid() ? Attacker : GameObject, GameObject ) { Origin = WorldPosition, Position = hit.HitPosition };
			ApplyDamage( victim, info );
		}
		if ( velocity.LengthSquared >= 50 * 50 ) Bounce( hit.HitPosition );
		// Repeated throws randomize the spin rate, around the axis across the impact plane.
		var axis = normal.Cross( velocity.Normal );
		spin = WorldRotation.Inverse * axis * (-normal.Dot( velocity ) * Game.Random.Float( 8, 16 ));
		velocity = (Vector3.Reflect( velocity, normal ) + normal * SeparationSpeed) * (actor.IsValid() ? 0.3f : 0.45f);
		if ( normal.z > 0.7f )
		{
			if ( velocity.LengthSquared < 20 * 20 )
			{
				atRest = true;
				velocity = default;
				return;
			}
			// Fast, steep impacts lose additional energy along the floor.
			if ( velocity.LengthSquared > 96000 )
				velocity *= 1 - (velocity.Normal.Dot( normal ) - 0.5f).Clamp( 0, 0.5f );
		}
	}
}
