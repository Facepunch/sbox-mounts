using System;

namespace SithEngine;

[Title( "Wookiee Bowcaster" )]
[Category( "Sith Engine" )]
[Icon( "gps_fixed" )]
[Library( "sith_weapon_bowcaster" )]
public sealed class SithBowcaster : SithProjectileWeapon
{
	protected override string WeaponDisplayName => "Wookiee Bowcaster";
	protected override int WeaponSlot => 2;
	protected override int WeaponSlotOrder => 1;
	protected override string WeaponHoldType => WeaponHolds.Rifle;
	protected override WeaponHandedness PreferredHandedness => WeaponHandedness.Both;
	protected override string ViewModel3do => "bowv.3do";
	protected override string WorldModel3do => "bowg.3do";
	protected override string PickupModel3do => "bowp.3do";

	protected override string AmmoResourcePath => "mount://jkdf2/ammo/power.ammo";
	protected override int AmmoPerShot => 2;
	protected override bool AllowPartialLastShot => false;
	protected override int WeaponStartingAmmo => 16;

	protected override float WeaponPrimaryDelay => 0.6f;
	protected override bool WeaponPrimaryAutomatic => false;
	protected override float WeaponSecondaryDelay => 0.6f;
	protected override bool WeaponSecondaryAutomatic => true;
	protected override float WeaponDeployTime => 14f / 15f;

	protected override string MountSoundWav => "df_bry_ready.wav";
	protected override string DismountSoundWav => "putweaponaway01.wav";
	protected override string FireSoundWav => "bcfire02.wav";
	protected override string OutSoundWav => "trprout.wav";

	protected override Vector3 FireOffsetSith => new( 0.0207f, 0.0888f, 0f );
	protected override float SpreadPitchDegrees => 0f;
	protected override float SpreadYawDegrees => 0f;

	protected override string ProjectileModel3do => "bow0.3do";
	protected override float ProjectileSpeedJku => 5f;
	protected override float ProjectileDamage => 60f;
	protected override float ProjectileMinDamage => 20f;
	protected override float ProjectileDamageDecayRate => 10f;
	protected override Color ProjectileGlowColor => new( 0.2f, 1f, 0.25f );
	protected override bool ProjectileDeflectableByMagSeal => true;

	protected override string ImpactSpriteName => "bowx2.spr";
	protected override float ImpactLifetime => 0.5f;
	protected override float ImpactBlastTime => 0.3f;
	protected override string HitSoundWav => "shothit01.wav";
	protected override string FleshHitSoundWav => "kbodyhit01.wav";
	protected override float MuzzleFlashRadius => 180f;
	protected override float MuzzleFlashDuration => 0.2f;

	private bool _charging;
	private float _chargeTime;
	private SoundFile _chargeSound;
	private SoundHandle _chargeHandle;

	protected override bool WantsPrimaryAttack() => false;

	public override bool HasSecondaryAmmo() => HasPrimaryAmmo();

	protected override void Think()
	{
		base.Think();

		if ( !IsHeld || IsProxy || !IsActive )
		{
			StopChargeSound();
			_charging = false;
			return;
		}

		bool holdingPrimary = Input.Down( "attack1" );

		if ( !_charging )
		{
			if ( holdingPrimary && NextPrimaryFire <= 0f && !IsReloading )
			{
				if ( !HasPrimaryAmmo() )
				{
					DryFire();
					return;
				}

				_charging = true;
				_chargeTime = 0f;
				StartChargeSound();
			}
			return;
		}

		if ( holdingPrimary )
		{
			_chargeTime += Time.Delta;
			UpdateChargeSound();
			return;
		}

		// Released primary fire: fire 1, 3, or 5 bolts based on charge duration (>0.6s, >1.2s).
		StopChargeSound();
		_charging = false;

		if ( !ConsumeShotAmmo() )
			return;

		int extraPairs = 0;
		if ( _chargeTime > 0.6f && (!UsesAmmo || PrimaryAmmoType is null || TakePrimaryAmmo( 2 )) )
		{
			extraPairs = 1;
			if ( _chargeTime > 1.2f && (!UsesAmmo || PrimaryAmmoType is null || TakePrimaryAmmo( 2 )) )
				extraPairs = 2;
		}

		SetNextFire( WeaponPrimaryDelay );
		var ray = ComputeSpreadAimRay();
		NotifyFired();
		PlayOwnerSound( FireSoundWav );
		WeaponModel?.OnAttack();
		OwnerCharacter?.PlayGunFire( heavy: extraPairs > 0 );
		LaunchBowcasterVolley( ray, extraPairs );
	}

	public override void SecondaryAttack()
	{
		if ( IsHeld && !ConsumeShotAmmo() )
			return;

		SetNextFire( WeaponSecondaryDelay );
		var ray = ComputeSpreadAimRay();

		if ( !IsProxy )
		{
			NotifyFired();
			PlayOwnerSound( FireSoundWav );
			WeaponModel?.OnAttack();
			OwnerCharacter?.PlayGunFire( heavy: false );
		}

		LaunchRicochetBolt( ray );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void LaunchBowcasterVolley( Ray baseRay, int extraPairs )
	{
		if ( !IsActive || !baseRay.Position.IsFinite || !baseRay.Forward.IsFinite )
			return;

		if ( Owner.IsValid() && baseRay.Position.Distance( Owner.EyePosition ) > 128f )
			return;

		var center = SpawnProjectileOnHost(
			baseRay,
			ProjectileModel3do,
			ProjectileSpeedJku,
			ProjectileDamage,
			ProjectileMinDamage,
			ProjectileDamageDecayRate,
			ProjectileGlowColor,
			ImpactSpriteName );
		center.SpinDegreesPerSecond = 120f;

		var baseRot = Rotation.LookAt( baseRay.Forward.Normal, Vector3.Up );
		float[] yawOffsets = extraPairs switch
		{
			1 => [6f, -6f],
			>= 2 => [6f, -6f, 12f, -12f],
			_ => []
		};

		foreach ( float yaw in yawOffsets )
		{
			var sideDir = (baseRot * Rotation.From( 0f, yaw, 0f )).Forward;
			var sideRay = new Ray( baseRay.Position, sideDir );
			var side = SpawnProjectileOnHost(
				sideRay,
				"bow1.3do",
				ProjectileSpeedJku,
				damage: 40f,
				minDamage: 20f,
				decayRate: 10f,
				ProjectileGlowColor,
				impactSprite: "bowx.spr" );
			side.SpinDegreesPerSecond = 120f;
		}

		var flashPos = WeaponModel is { IsValid: true } wm ? wm.GetMuzzleTransform().Position : baseRay.Position;
		BroadcastFireEffects( flashPos );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void LaunchRicochetBolt( Ray ray )
	{
		if ( !IsActive || !ray.Position.IsFinite || !ray.Forward.IsFinite )
			return;

		if ( Owner.IsValid() && ray.Position.Distance( Owner.EyePosition ) > 128f )
			return;

		var mount = ContentMount;
		var bolt = SpawnProjectileOnHost(
			ray,
			ProjectileModel3do,
			ProjectileSpeedJku,
			ProjectileDamage,
			ProjectileMinDamage,
			ProjectileDamageDecayRate,
			ProjectileGlowColor,
			ImpactSpriteName );
		bolt.SpinDegreesPerSecond = 120f;
		bolt.MaxRicochets = 2;
		bolt.RicochetSoundUrl = mount?.FindSoundUrl( "ricochet02.wav" );

		var flashPos = WeaponModel is { IsValid: true } wm ? wm.GetMuzzleTransform().Position : ray.Position;
		BroadcastFireEffects( flashPos );
	}

	private void StartChargeSound()
	{
		if ( Application.IsDedicatedServer || ContentMount is not { } mount )
			return;

		if ( _chargeSound is null || !_chargeSound.IsValid )
			_chargeSound = mount.LoadLoopingSound( "bcchargeup.wav" );

		if ( _chargeSound is null || !_chargeSound.IsValid )
			return;

		StopChargeSound();
		MaintainOwnerLoop( ref _chargeHandle, _chargeSound, 0.1f, 200f, 1000f );
		if ( _chargeHandle is { IsValid: true } )
			_chargeHandle.Pitch = 0.3f;
	}

	private void UpdateChargeSound()
	{
		if ( Application.IsDedicatedServer || _chargeSound is null || !_chargeSound.IsValid )
			return;

		float vol = Math.Clamp( 0.1f + (_chargeTime / 0.6f) * 0.9f, 0.1f, 1f );
		float pitch = Math.Clamp( 0.3f + (_chargeTime / 1.2f) * 0.7f, 0.3f, 1f );

		MaintainOwnerLoop( ref _chargeHandle, _chargeSound, vol, 200f, 1000f );
		if ( _chargeHandle is { IsValid: true } )
			_chargeHandle.Pitch = pitch;
	}

	private void StopChargeSound()
	{
		SithMount.StopSoundHandle( ref _chargeHandle, 0.01f );
	}

	protected override void OnHolstered()
	{
		StopChargeSound();
		_charging = false;
		base.OnHolstered();
	}

	protected override void OnDestroy()
	{
		StopChargeSound();
		base.OnDestroy();
	}
}
