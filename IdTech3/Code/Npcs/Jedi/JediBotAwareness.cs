namespace IdTech3.jedi;

/// <summary>Host-local shot events for MP-style hearing. Lifetime belongs to the actor, not a global cache.</summary>
[Hide]
public sealed class JediBotAwareness : Component
{
	public TimeSince SinceShot { get; set; } = 10;
	public static void ReportShot( GameObject actor )
	{
		if ( !Networking.IsHost || !actor.IsValid() )
			return;
		actor.GetOrAddComponent<JediBotAwareness>().SinceShot = 0;
	}
	public static bool CanHear( GameObject actor, float distance )
	{
		if ( actor.GetComponent<JediBotAwareness>() is { } noise && noise.SinceShot < .5f && distance <= 512 )
			return true;
		// Sandbox has no JA footstep event ring: use grounded running as the step-event adapter.
		bool grounded = actor.GetComponent<PlayerController>()?.IsOnGround ?? actor.GetComponent<JediNpc>()?.IsOnGround ?? false;
		return grounded && JediNpc.TargetVelocity( actor ).WithZ( 0 ).Length > 80 && distance <= 256;
	}
}
