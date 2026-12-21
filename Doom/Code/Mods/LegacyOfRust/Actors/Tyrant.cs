namespace Doom.LegacyOfRust;

public sealed class Tyrant : RocketBoss
{
	protected override void OnDamaging( IDamageable.DamageEvent e )
	{
		base.OnDamaging( e );
		if ( e.DamageInfo.Tags.Has( "explosion" ) && e.DamageInfo.Attacker.IsValid() && e.DamageInfo.Attacker.GetComponent<Tyrant>().IsValid() )
			e.Cancelled = true;
	}
}
