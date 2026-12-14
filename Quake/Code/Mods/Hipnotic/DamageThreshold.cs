namespace Quake.Mods.Hipnotic;

[Hide]
public sealed class DamageThreshold : Component, Component.IDamageable
{
	[Property] public float Minimum { get; set; } = 60;
	[Property] public bool Reusable { get; set; }
	[Property] public Component TargetHost { get; set; }
	[Property] public Doo OnTriggered { get; set; }
	private bool firing;

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || firing || GameObject.IsDestroyed || hit.Damage <= 0 ) return;
		var attacker = hit.Attacker;
		if ( DamageRules.FromAttacker( hit.Damage, attacker ) < Minimum ) return;
		firing = true;
		if ( TargetHost.IsValid() ) TargetHost.RunDoo( OnTriggered, c => c.SetArgument( "user", attacker ) );
		if ( Reusable ) firing = false;
		else if ( this.IsValid() ) GameObject.Destroy();
	}
}
