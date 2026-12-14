namespace Source1.JabroniBrawl;

public sealed class DoubleBarrel : BulletWeapon
{
	const float SpreadCone = 0.1f;
	const float RecoilSpeed = 500;
	const float RecoilUngroundTime = 0.5f;
	const float MeleeReach = 48;
	const float MeleeDamage = 30;
	const float MeleeForward = 125;
	const float MeleeLift = 500;
	const float RareReloadChance = 0.1f;

	bool _extraShell;
	TimeUntil _nextMeleePush;

	protected override bool UseSpreadDisk => true;
	public override Vector2 CurrentSpread => SpreadDegrees( SpreadCone ) * SpreadScale;

	string ShellState => Clip1 switch
	{
		0 => "empty",
		1 => "half",
		_ => "full"
	};

	internal override string SelectDrawClip() => $"draw_{ShellState}";
	internal override string SelectIdleClip( WeaponClips clips ) => $"idle_{ShellState}";

	// FireBullets has spent the shell by the time it presents the shot.
	internal override string SelectAttackClip( WeaponClips clips ) => Clip1 == 0 ? "fire_half" : "fire_full";

	internal override string SelectReloadClip()
	{
		var previousExtra = _extraShell;
		_extraShell = !previousExtra && Game.Random.Float( 0, 1 ) < RareReloadChance;
		var prefix = _extraShell ? "reloadextra" : previousExtra ? "reloadnoshell" : "reload";
		return $"{prefix}_{ShellState}";
	}

	protected override void OnEquipped()
	{
		var model = Setup.ViewModel;
		if ( model.IsValid() && WeaponClips.Duration( model, SelectDrawClip() ) is > 0 and var duration )
			DeployTime = duration;
		base.OnEquipped();
	}

	public override void PrimaryAttack()
	{
		var direction = AimRay.Forward;
		base.PrimaryAttack();

		if ( Owner is not { IsProxy: false, Body: { IsValid: true } body } player ) return;
		player.PreventGrounding( RecoilUngroundTime );
		body.Velocity -= direction * RecoilSpeed;
	}

	public override bool HasSecondaryAmmo() => true;
	public override bool CanSecondaryAttack() => !IsDeploying && !IsReloading && NextPrimaryFire <= 0 && NextSecondaryFire <= 0;

	public override void SecondaryAttack()
	{
		var aim = AimRay;
		var hit = MeleeWeapon.TraceSwing( this, aim, MeleeReach );
		var clip = $"melee_{(hit.Hit ? "hit" : "miss")}_{ShellState}";
		var model = Setup.ViewModel;
		var duration = model.IsValid() ? WeaponClips.Duration( model, clip ) : 0;
		SetNextFire( duration > 0 ? duration : 1 );
		MeleeSwingEffects( aim.Position, hit.EndPosition, alternate: true, playSound: !hit.Hit, clip: clip, missSound: "special1" );
		if ( !hit.Hit ) return;

		MeleeHit( hit, MeleeDamage, 0, "melee_hit" );
		PushMeleeVictim();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void PushMeleeVictim()
	{
		if ( !IsActive || _nextMeleePush > 0 || Owner is not { IsValid: true } player ) return;
		var aim = player.EyeTransform.ForwardRay;
		var hit = MeleeWeapon.TraceSwing( this, aim, MeleeReach );
		if ( !hit.Hit ) return;

		var controller = hit.GameObject?.GetComponentInParent<PlayerController>();
		var npc = hit.GameObject?.GetComponentInParent<Sandbox.Npcs.BaseNpc>();
		var victim = controller.IsValid() ? controller.GameObject : npc?.GameObject;
		if ( !victim.IsValid() ) return;

		_nextMeleePush = 0.85f;
		Npcs.Knockback( victim, aim.Forward * MeleeForward + Vector3.Up * MeleeLift );
	}
}
