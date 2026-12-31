using System;

namespace SithEngine;

[Title( "Rail Detonator" )]
[Category( "Sith Engine" )]
[Icon( "rocket_launch" )]
[Library( "sith_weapon_raildet" )]
public sealed class SithRailDetonator : SithProjectileWeapon
{
	protected override string WeaponDisplayName => "Rail Detonator";
	protected override int WeaponSlot => 3;
	protected override int WeaponSlotOrder => 0;
	protected override string WeaponHoldType => WeaponHolds.Rifle;
	protected override WeaponHandedness PreferredHandedness => WeaponHandedness.Both;
	protected override string ViewModel3do => "rldv.3do";
	protected override string WorldModel3do => "rldg.3do";
	protected override string PickupModel3do => "rldp.3do";

	protected override string AmmoResourcePath => "mount://jkdf2/ammo/railcharges.ammo";
	protected override int AmmoPerShot => 1;
	protected override bool AllowPartialLastShot => false;
	protected override int WeaponStartingAmmo => 6;

	protected override float WeaponPrimaryDelay => 1.0f;
	protected override bool WeaponPrimaryAutomatic => true;
	protected override float WeaponSecondaryDelay => 1.0f;
	protected override bool WeaponSecondaryAutomatic => true;
	protected override float WeaponDeployTime => 13f / 15f;

	protected override string MountSoundWav => "railchargearm01.wav";
	protected override string DismountSoundWav => "putweaponaway01.wav";
	protected override string FireSoundWav => "railchargefire01.wav";
	protected override string OutSoundWav => "railchargeempty01.wav";

	protected override Vector3 FireOffsetSith => new( 0.0214f, 0.15f, 0f );
	protected override float SpreadPitchDegrees => 0f;
	protected override float SpreadYawDegrees => 0f;

	protected override string ProjectileModel3do => "rld0.3do";
	protected override float ProjectileSpeedJku => 2.5f;
	protected override float ProjectileDamage => 20f;
	protected override float ProjectileMinDamage => 20f;
	protected override float ProjectileDamageDecayRate => 0f;
	protected override float ProjectileLifetime => 10f;
	protected override Color ProjectileGlowColor => new( 1f, 0.45f, 0.12f );

	protected override string ImpactSpriteName => "rldx.spr";
	protected override float ImpactLifetime => 0.5f;
	protected override float ImpactBlastTime => 0.7f;
	protected override string HitSoundWav => "expl_07.wav";
	protected override string FleshHitSoundWav => "expl_07.wav";
	protected override float MuzzleFlashRadius => 220f;
	protected override float MuzzleFlashDuration => 0.2f;
	protected override bool IsHeavyThirdPersonFire => true;

	public override bool HasSecondaryAmmo() => HasPrimaryAmmo();

	public override void PrimaryAttack() => FireRailCharge( sticky: false );

	public override void SecondaryAttack() => FireRailCharge( sticky: true );

	private void FireRailCharge( bool sticky )
	{
		if ( IsHeld && !ConsumeShotAmmo() )
			return;

		SetNextFire( WeaponPrimaryDelay );
		var ray = ComputeSpreadAimRay();

		if ( !IsProxy )
		{
			NotifyFired();
			PlayOwnerSound( FireSoundWav );
			WeaponModel?.OnAttack();
			OwnerCharacter?.PlayGunFire( heavy: true );

			// Match weap_raildet.cog: ApplyForce(player, VectorScale(GetThingLVec(player), -40))
			if ( Owner.IsValid() && Owner.Body.IsValid() )
				Owner.Body.Velocity -= ray.Forward.Normal * 110f;
		}

		LaunchRailCharge( ray, sticky );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void LaunchRailCharge( Ray ray, bool sticky )
	{
		if ( !IsActive || !ray.Position.IsFinite || !ray.Forward.IsFinite )
			return;

		if ( Owner.IsValid() && ray.Position.Distance( Owner.EyePosition ) > 128f )
			return;

		var mount = ContentMount;
		float scale = mount?.UnitScale ?? 400f;
		var proj = SpawnProjectileOnHost(
			ray,
			ProjectileModel3do,
			ProjectileSpeedJku,
			damage: sticky ? 5f : ProjectileDamage,
			minDamage: sticky ? 5f : ProjectileMinDamage,
			decayRate: 0f,
			ProjectileGlowColor,
			ImpactSpriteName );

		proj.Lifetime = 10f;
		proj.StuckFuseSeconds = sticky ? 2.5f : 0f;
		proj.StickyOnHit = sticky;
		proj.DetonateOnExpire = true;
		proj.SplashDamage = 110f;
		proj.SplashRadius = 0.5f * scale;
		proj.SplashForce = 300f;
		proj.SpinDegreesPerSecond = 90f;
		proj.FlightSoundUrl = mount?.FindSoundUrl( "railchargefly01.wav" );
		proj.AttachSoundUrl = mount?.FindSoundUrl( "railchargeattach.wav" );
		proj.ExplosionSoundUrl = mount?.FindSoundUrl( "expl_07.wav" );
		proj.ImpactLightRadius = 280f;
		proj.ProjectileAnimationName = sticky ? "clamps" : null;
		proj.SmokeTrailInterval = 0.05f;
		proj.SmokeMaterialUrl = mount?.FindMaterialUrl( "00gsmoke.mat" );

		var flashPos = WeaponModel is { IsValid: true } wm ? wm.GetMuzzleTransform().Position : ray.Position;
		BroadcastFireEffects( flashPos );
	}
}
