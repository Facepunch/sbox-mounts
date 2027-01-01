using GoldSrc.HalfLife;

namespace GoldSrc.CryOfFear;

public abstract partial class IronSightWeapon
{
	const float MeleeDelay = 0.3f;
	const float MeleeRange = 32;
	const float MeleeDamage = 5;
	TimeUntil? _meleeAt;

	internal virtual bool HasGunMelee => false;
	internal virtual float MeleeRecovery => 1;

	protected override bool WantsSecondaryAttack() =>
		(!(HasGunMelee || HasRifleStock) || !Input.Down( "use" )) && base.WantsSecondaryAttack();

	protected override void Think()
	{
		base.Think();
		if ( HasRifleStock && WantsButtStrike() && ButtStrikeAllowed && NextPrimaryFire <= 0 && NextSecondaryFire <= 0 )
			BeginButtStrike();
		else if ( HasGunMelee && Input.Down( "use" ) && Input.Pressed( "attack2" ) ) BeginMelee();
	}

	void UpdateGunMelee()
	{
		if ( _meleeAt is not { } delay || delay > 0 ) return;
		_meleeAt = null;
		if ( IsProxy || !IsHeld || !IsActive || !Owner.IsValid() ) return;

		var aim = Owner.EyeTransform.ForwardRay;
		var hit = CrowbarWeapon.TraceMelee( aim, TraceLineOfFire( aim, MeleeRange, 0 ), out _ );
		if ( hit.Hit ) ShootBullet( hit, MeleeDamage, 0, new TagSet { "club", "nevergib" }, hitboxTags: false );
		PlayMeleeContact( hit.Hit );
	}

	void BeginMelee()
	{
		if ( !IsActive || !IsHeld || Zoomed || IsReloading || NextPrimaryFire > 0 || NextSecondaryFire > 0 ) return;
		_meleeAt = MeleeDelay;
		SetNextFire( MeleeRecovery );
		PostWeaponEvent( WeaponEvents.Attack );
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( "melee", idleAfter: MeleeRecovery );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void PlayMeleeContact( bool hit )
	{
		PlaySample( "weapons/mobile/punch_swing.wav" );
		if ( hit ) PlaySample( "weapons/mobile/punch_smack.wav" );
	}

	protected override void OnDisabled()
	{
		_meleeAt = null;
		base.OnDisabled();
	}
}
