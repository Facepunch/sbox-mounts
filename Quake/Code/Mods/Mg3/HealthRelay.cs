namespace Quake.Mods.Mg3;

[Hide]
public sealed class HealthRelay : Component
{
	[Property] public float Fraction { get; set; }
	[Property] public Component TargetHost { get; set; }
	[Property] public Doo OnTriggered { get; set; }
	private bool consumed;

	public void Activate( GameObject user )
	{
		if ( Networking.IsHost && !consumed && TargetHost.IsValid() )
			TargetHost.RunDoo( OnTriggered, c => c.SetArgument( "user", user ) );
	}

	internal void Check( float health, float maximum, GameObject user )
	{
		if ( consumed || health >= maximum * Fraction ) return;
		consumed = true;
		if ( TargetHost.IsValid() ) TargetHost.RunDoo( OnTriggered, c => c.SetArgument( "user", user ) );
		GameObject.Destroy();
	}
}
