using GoldSrc.HalfLife;

namespace GoldSrc.CryOfFear;

[Hide]
public abstract class AutomaticWeapon : MagazineWeapon
{
	SoundHandle _fireLoop;
	TimeUntil _fireLoopUntil;

	string Sample( string action ) => $"weapons/{Definition.Model}/{Definition.Model}_shoot_{action}.wav";

	internal override bool HasGunMelee => true;
	internal override float DryFireDelay => 0.25f;
	internal override float? IdleAfterShot => 1;

	internal override void Configure()
	{
		base.Configure();
		HoldType = WeaponHolds.Rifle;
		Handedness = WeaponHandedness.Both;
		PrimaryAutomatic = true;
	}

	public override void PrimaryAttack()
	{
		if ( !FireRound() ) return;
		SetNextSecondaryFire( 1 );
		if ( Clip1 == 0 ) SetNextPrimaryFire( 1 );
	}

	internal override void PlayShotSound()
	{
		if ( Application.IsDedicatedServer ) return;
		_fireLoopUntil = PrimaryDelay * 2;
		if ( !_fireLoop.IsValid() ) _fireLoop = PlaySample( Sample( "loop" ) );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( _fireLoop.IsValid() )
		{
			if ( _fireLoopUntil <= 0 || IsReloading ) StopFireLoop( true );
			else _fireLoop.Position = GetMuzzleTransform().Position;
		}
	}

	protected override void Think()
	{
		base.Think();
		if ( Input.Released( "attack1" ) ) StopFireLoop( true );
	}

	protected override void OnHolstered()
	{
		StopFireLoop( true );
		base.OnHolstered();
	}

	protected override void OnDisabled()
	{
		StopFireLoop( false );
		base.OnDisabled();
	}

	void StopFireLoop( bool playEnd )
	{
		if ( !_fireLoop.IsValid() ) return;
		_fireLoop.Stop();
		_fireLoop = null;
		if ( playEnd ) PlaySample( Sample( "end" ) );
	}
}
