namespace Source1.L4d;

public sealed class Claw : MeleeWeapon
{
	const float SwingWindow = 0.2f;
	TimeUntil? _swingEnds;
	[Property] public float DownwardReach { get; set; }
	internal override bool UseDefaultMuzzleFlash => false;

	SceneTraceResult Contact( Ray aim ) =>
		TraceSwing( this, aim, DownwardReach > 0 && aim.Forward.z < -0.95f ? DownwardReach : Range );

	public override void PrimaryAttack()
	{
		var aim = AimRay;
		var hit = Contact( aim );
		MeleeSwingEffects( aim.Position, hit.EndPosition, alternate: false, playSound: !hit.Hit );
		SetNextPrimaryFire( hit.Hit ? SwingDelay : MissSwingDelay );
		_swingEnds = hit.Hit ? null : (TimeUntil)SwingWindow;
		if ( hit.Hit ) Strike( hit );
	}

	protected override void Think()
	{
		base.Think();
		if ( _swingEnds is not { } remaining ) return;
		if ( remaining <= 0 ) { _swingEnds = null; return; }
		var hit = Contact( AimRay );
		if ( !hit.Hit ) return;
		_swingEnds = null;
		SetNextPrimaryFire( SwingDelay - (SwingWindow - remaining) );
		Strike( hit );
	}

	void Strike( SceneTraceResult hit ) =>
		MeleeHit( hit, Damage, Damage * DamageForce.ImpulsePerDamage, "melee_hit", AttackDamageTags );

	protected override void OnHolstered()
	{
		_swingEnds = null;
		base.OnHolstered();
	}
}
