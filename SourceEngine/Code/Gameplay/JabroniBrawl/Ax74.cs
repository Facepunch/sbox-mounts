namespace Source1.JabroniBrawl;

public sealed class Ax74 : BulletWeapon
{
	const float AxeReach = 48;
	const float AxeDamage = 45;
	const float AxeImpulse = 100;

	public Ax74()
	{
		SecondaryDelay = 0.6f;
	}

	public override bool CanSecondaryAttack() => !IsDeploying && !IsReloading && NextSecondaryFire <= 0;

	public override void SecondaryAttack()
	{
		var aim = AimRay;
		var hit = MeleeWeapon.TraceSwing( this, aim, AxeReach );
		SetNextFire( SecondaryDelay );
		MeleeSwingEffects( aim.Position, hit.EndPosition, alternate: true, playSound: !hit.Hit,
			clip: hit.Hit ? "melee_hit" : "melee", missSound: "special1" );
		if ( !hit.Hit ) return;

		var victim = hit.GameObject?.GetComponentInParent<Component.IDamageable>();
		MeleeHit( hit, AxeDamage, AxeImpulse, victim is null or Prop ? "melee_hit_world" : "melee_hit" );
	}
}
