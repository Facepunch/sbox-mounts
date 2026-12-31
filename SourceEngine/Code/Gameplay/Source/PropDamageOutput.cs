namespace Source1;

/// <summary>Receives map damage events on solid models without a breakable Prop.</summary>
[Hide]
public sealed class PropDamageOutput : Component, Component.IDamageable, IMapOutputs
{
	[Property] public ActivatorFilter Filter { get; set; }
	[Property] public Doo OnTakeDamage { get; set; }

	void IMapOutputs.Wire( System.Func<string, bool, Doo> output ) => OnTakeDamage = output( "OnTakeDamage", true );

	public void OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || hit.Damage <= 0 || (Filter.IsValid() && !Filter.AcceptsDamage( hit )) ) return;
		var attacker = hit.Attacker;
		RunDoo( OnTakeDamage, c => c.SetArgument( "user", attacker ) );
	}
}
