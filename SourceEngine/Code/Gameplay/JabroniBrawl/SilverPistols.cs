namespace Source1.JabroniBrawl;

public sealed class SilverPistols : BulletWeapon
{
	bool _pairWithSecondary;
	bool _rightShot;
	bool _showBoth;

	public SilverPistols()
	{
		SecondaryClipSize = 15;
		SecondaryAutomatic = true;
		PunchPitch = new( -4.8f, -3 );
		PunchYaw = new( -1.3f, 1.3f );
	}

	internal override string WorldMuzzleAttachment => _rightShot ? "muzzle" : "muzzle1";
	protected override bool UseSpreadDisk => true;
	public override Vector2 CurrentSpread => SpreadDegrees( 0.001f );

	public override bool CanSecondaryAttack() => !IsDeploying && !IsReloading && NextSecondaryFire <= 0 && HasSecondaryAmmo();

	protected override void OnControl()
	{
		_pairWithSecondary = WantsSecondaryAttack();
		try { base.OnControl(); }
		finally { _pairWithSecondary = false; }
	}

	public override void PrimaryAttack()
	{
		if ( IsHeld && !TakePrimaryAmmo() ) return;
		var left = FireVolley( Ballistics.Pellets );
		DoRecoil();

		if ( _pairWithSecondary && CanSecondaryAttack() && TakeSecondaryAmmo() )
		{
			SetNextSecondaryFire( SecondaryDelay );
			var right = FireVolley( Ballistics.Pellets );
			DoRecoil();
			PlayShots( left, right );
		}
		else PlayShots( left, [] );
	}

	public override void SecondaryAttack()
	{
		if ( !TakeSecondaryAmmo() ) return;
		PlayShots( [], FireVolley( Ballistics.Pellets ) );
		DoRecoil();
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void PlayShots( ShotEffect[] left, ShotEffect[] right )
	{
		_showBoth = left.Length > 0 && right.Length > 0;
		try
		{
			foreach ( var shot in left ) base.OnShootEffects( shot );
			_rightShot = true;
			var oneViewAnimation = _showBoth && WeaponModel is SourceViewModel;
			foreach ( var shot in right )
				base.OnShootEffects( oneViewAnimation ? shot with { NoEvents = true } : shot );
			if ( oneViewAnimation ) PlayAttackSound();
		}
		finally
		{
			_rightShot = _showBoth = false;
		}
	}

	internal override string SelectAttackClip( WeaponClips clips ) =>
		_showBoth ? "shoot_both" : _rightShot ? clips.SecondaryFire : clips.Fire;

	protected override bool WantsReload() => NextPrimaryFire <= 0 && NextSecondaryFire <= 0
		&& (Input.Down( "reload" ) || (AutoReload && Clip1 == 0 && Clip2 == 0
			&& !Input.Down( "attack1" ) && !Input.Down( "attack2" )));

	internal override string SelectReloadClip()
	{
		if ( Clip1 == PrimaryClipSize ) return "reload_only_right";
		return Clip2 == SecondaryClipSize ? "reload_only_left" : "reload";
	}

	protected override void OnReloadStarted()
	{
		var duration = WeaponClips.Duration( Setup.ViewModel, SelectReloadClip() );
		ReloadTime = duration > 0 ? duration : (Clip1 == PrimaryClipSize || Clip2 == SecondaryClipSize ? 70f : 95f) / 30f;
		base.OnReloadStarted();
	}
}
