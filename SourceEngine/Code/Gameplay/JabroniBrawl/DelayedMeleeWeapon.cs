namespace Source1.JabroniBrawl;

/// <summary>Chooses a swing animation from the first trace, then checks for contact during the swing.</summary>
public abstract class DelayedMeleeWeapon : MeleeWeapon
{
	const float SwingImpulse = 100;
	TimeUntil? _contact;

	protected DelayedMeleeWeapon( float damage, float cycleTime )
	{
		Range = 48;
		Damage = damage;
		PrimaryDelay = SwingDelay = MissSwingDelay = cycleTime;
	}

	protected virtual float ContactDelay => 0.08f;
	protected bool HasPendingContact => _contact.HasValue;
	protected abstract string SwingClip( bool hit, bool alternate );

	public override void PrimaryAttack() => Swing( alternate: false );

	protected void Swing( bool alternate )
	{
		var aim = AimRay;
		var hit = TraceSwing( aim );
		MeleeSwingEffects( aim.Position, hit.EndPosition, alternate, playSound: true, clip: SwingClip( hit.Hit, alternate ), missSound: "single_shot" );
		OnSwingStarted( hit, alternate );
		_contact = ContactDelay;
	}

	protected virtual void OnSwingStarted( SceneTraceResult hit, bool alternate ) { }

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( _contact is not { } time || time > 0 ) return;
		_contact = null;
		if ( IsProxy || !IsActive ) return;

		var hit = TraceSwing( AimRay );
		var actorHit = hit.Hit && hit.GameObject?.GetComponentInParent<IDamageable>() is not (null or Prop);
		if ( hit.Hit ) MeleeHit( hit, Damage, SwingImpulse, actorHit ? "melee_hit" : "melee_hit_world" );
	}

	protected override void OnHolstered()
	{
		_contact = null;
		base.OnHolstered();
	}
}
