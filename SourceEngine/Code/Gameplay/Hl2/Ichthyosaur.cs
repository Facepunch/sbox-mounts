namespace Source1.Hl2;

public sealed class IchthyosaurNpc : CreatureNpc
{
	private protected override bool SweepMelee( Vector3 from, Vector3 end, Vector3 center, string hitEvent )
	{
		// The bite finds one victim before applying damage. Props along the sweep can be passed over for prey.
		var (victim, _, prop) = TraceMelee( from, end, center, 0 );
		if ( victim.IsValid() )
		{
			var damage = AttackDamage;
			if ( victim.GetComponent<PlayerController>().IsValid() && Npcs.HealthOf( victim ) is { } health
				&& health.Health >= health.MaxHealth * 0.5f && SourceWaterMap.IsUnderwater( Scene, victim.WorldPosition + Vector3.Up ) )
				damage *= 3;
			Damage( victim, WorldPosition, victim.WorldPosition, "club", damage, impulse: GetVelocity( GameObject ).Normal * DamageForce.FromDamage( damage ) );
			return true;
		}

		if ( !prop.IsValid() ) return false;
		var impulse = GetVelocity( GameObject ).Normal * DamageForce.FromDamage( AttackDamage );
		HitMeleeProp( prop.GameObject, prop.WorldPosition, impulse, AttackDamage, "club" );
		return true;
	}
}
