namespace Source1.L4d;

public sealed class Claw : MeleeWeapon
{
	const float SwingWindow = 0.2f;
	TimeUntil? _swingEnds;
	[Property] public float DownwardReach { get; set; }
	[Property] public bool SwingOnSecondary { get; set; }

	protected override bool WantsPrimaryAttack() => base.WantsPrimaryAttack() || (SwingOnSecondary && Input.Down( "attack2" ));
	internal override bool ShouldPlayIdle => SwingOnSecondary || base.ShouldPlayIdle;
	internal override bool UseDefaultMuzzleFlash => false;

	internal void ConfigureSwing( bool tank )
	{
		WorldModelPrefab = null;
		PrimaryAutomatic = true;
		Range = tank ? 56 : 52;
		DownwardReach = tank ? 0 : 70;
		if ( !tank ) AttackDamageTags = [DamageTags.Melee, "slash"];
		SwingDelay = tank ? 1.5f : 1;
		MissSwingDelay = tank ? 1 : 0.5f;
	}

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
