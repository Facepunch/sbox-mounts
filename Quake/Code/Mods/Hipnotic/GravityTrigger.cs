namespace Quake.Mods.Hipnotic;

[Hide]
public sealed class GravityTrigger : Component, Component.ITriggerListener
{
	[Property] public float Gravity { get; set; }

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !other.IsValid() ) return;
		var body = other.GetComponentInParent<PlayerController>()?.Body;
		if ( !body.IsValid() || body.IsProxy ) return;

		// Hipnotic encodes gravity as a percentage plus one; zero restores normal gravity.
		float scale = (Gravity - 1) / 100;
		body.GravityScale = Gravity == 0 || scale is -1 or 0 ? 1 : scale;
	}
}
