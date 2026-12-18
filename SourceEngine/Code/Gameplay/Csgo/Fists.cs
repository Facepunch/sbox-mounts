namespace Source1.Csgo;

public sealed class Fists : MeleeWeapon
{
	bool _left;
	TimeUntil _nextPunch;

	public override bool CanSecondaryAttack() => !IsDeploying && NextPrimaryFire <= 0 && NextSecondaryFire <= 0;
	public override void PrimaryAttack() => Punch( false );
	public override void SecondaryAttack() => Punch( true );

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Punch( bool heavy )
	{
		if ( _nextPunch > 0 || !Inventory.IsValid() || Inventory.ActiveItem != this || IsDeploying ) return;
		var clip = heavy ? "punch_hard" : _left ? "punch_left" : "punch_right";
		if ( !heavy ) _left = !_left;
		var duration = Setup.ViewModel.IsValid() ? WeaponClips.Duration( Setup.ViewModel, clip ) : 0;
		_nextPunch = duration > 0 ? duration : SwingDelay;
		PunchEffects( clip, _left );

		var aim = AimRay;
		var hit = TraceSwing( aim );
		if ( !hit.Hit || !hit.GameObject.IsValid() ) return;
		var damage = heavy ? 20f : 10f;
		if ( hit.GameObject.GetComponentInParent<PlayerController>().IsValid() ) damage *= 1.5f;
		hit.Direction = aim.Forward;
		ShootBullet( hit, damage, damage * DamageForce.ImpulsePerDamage, hitboxTags: false );

		if ( heavy && hit.GameObject.IsValid() && hit.GameObject.GetComponentInParent<BaseInventoryComponent>() is { ActiveItem: BaseCombatWeapon item } inventory && item != this && item is not Fists )
			inventory.Drop( item );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PunchEffects( string clip, bool right )
	{
		if ( WeaponModel is SourceViewModel view ) view.OnThrow( clip );
		PlayBodyAttack( right ? 0 : 1 );
	}
}
