namespace Source1.Portals;

/// <summary>Wall mounted camera knocked free by a detector's Ragdoll input.</summary>
[Hide]
public sealed class SecurityCamera : Component, IMapInput
{
	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) =>
		input.Equals( "Ragdoll", System.StringComparison.OrdinalIgnoreCase ) ? this.Call( nameof( Detach ) ) : null;

	public void Detach()
	{
		var body = GetComponent<Rigidbody>();
		if ( !body.IsValid() || body.MotionEnabled ) return;
		body.MotionEnabled = true;
		body.Velocity = WorldRotation.Forward * 30;
	}
}
