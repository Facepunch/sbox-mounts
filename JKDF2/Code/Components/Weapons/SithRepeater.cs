using System;

namespace SithEngine;

[Title( "Imperial Repeater" )]
[Category( "Sith Engine" )]
[Icon( "gps_fixed" )]
[Library( "sith_weapon_repeater" )]
public sealed class SithRepeater : SithProjectileWeapon
{
	protected override string WeaponDisplayName => "Imperial Repeater";
	protected override int WeaponSlot => 2;
	protected override int WeaponSlotOrder => 2;
	protected override string WeaponHoldType => WeaponHolds.Rifle;
	protected override WeaponHandedness PreferredHandedness => WeaponHandedness.Both;
	protected override string ViewModel3do => "rptv.3do";
	protected override string WorldModel3do => "rptg.3do";
	protected override string PickupModel3do => "rptp.3do";

	protected override string AmmoResourcePath => "mount://jkdf2/ammo/power.ammo";
	protected override int AmmoPerShot => 1;
	protected override bool AllowPartialLastShot => false;
	protected override int WeaponStartingAmmo => 24;

	protected override float WeaponPrimaryDelay => 0.1f;
	protected override bool WeaponPrimaryAutomatic => true;
	protected override float WeaponSecondaryDelay => 0.3f;
	protected override bool WeaponSecondaryAutomatic => true;
	protected override float WeaponDeployTime => 12f / 15f;

	protected override string MountSoundWav => "df_bry_ready.wav";
	protected override string DismountSoundWav => "putweaponaway01.wav";
	protected override string FireSoundWav => "repeat-1.wav";
	protected override string OutSoundWav => "trprout.wav";

	protected override Vector3 FireOffsetSith => new( 0.0186f, 0.0102f, 0f );
	protected override float SpreadPitchDegrees => 0f;
	protected override float SpreadYawDegrees => 0f;

	protected override string ProjectileModel3do => "rpt0.3do";
	protected override float ProjectileSpeedJku => 6f;
	protected override float ProjectileDamage => 20f;
	protected override float ProjectileMinDamage => 5f;
	protected override float ProjectileDamageDecayRate => 20f;
	protected override Color ProjectileGlowColor => new( 1f, 0.85f, 0.25f );
	protected override bool ProjectileDeflectableByMagSeal => true;

	protected override string ImpactSpriteName => "rptx.spr";
	protected override float ImpactLifetime => 0.5f;
	protected override float ImpactBlastTime => 0.3f;
	protected override string HitSoundWav => "shothit01.wav";
	protected override string FleshHitSoundWav => "kbodyhit01.wav";
	protected override float MuzzleFlashRadius => 130f;
	protected override float MuzzleFlashDuration => 0.08f;

	private bool _loopingPrimary;
	private SoundFile _loopSound;
	private SoundHandle _loopHandle;
	private SoundHandle _shotHandle;
	private int _primaryShotsInBurst;

	public override bool HasSecondaryAmmo() => !IsHeld || !UsesAmmo || PrimaryAmmoType is null || Ammo1 >= 3;

	protected override void Think()
	{
		base.Think();

		if ( !IsHeld || IsProxy || !IsActive )
		{
			SetPrimaryLoop( false );
			SithMount.StopSoundHandle( ref _shotHandle, 0.01f );
			_primaryShotsInBurst = 0;
			return;
		}

		bool holdingPrimary = Input.Down( "attack1" ) && !IsReloading;
		if ( !holdingPrimary )
		{
			if ( _loopingPrimary )
			{
				SetPrimaryLoop( false );
				PlayTrackedShotSound();
			}
			_primaryShotsInBurst = 0;
		}
		else if ( _loopingPrimary && !HasPrimaryAmmo() )
		{
			SetPrimaryLoop( false );
			PlayTrackedShotSound();
			_primaryShotsInBurst = 0;
		}
		else if ( _loopingPrimary )
		{
			MaintainPrimaryLoop();
		}
	}

	public override void PrimaryAttack()
	{
		if ( IsHeld && !ConsumeShotAmmo() )
			return;

		SetNextFire( WeaponPrimaryDelay );
		var ray = ComputeSpreadAimRay();

		if ( !IsProxy )
		{
			_primaryShotsInBurst++;
			if ( _primaryShotsInBurst == 1 )
			{
				SetPrimaryLoop( false );
				PlayTrackedShotSound();
			}
			else
			{
				SithMount.StopSoundHandle( ref _shotHandle, 0.015f );
				SetPrimaryLoop( true );
			}

			NotifyFired();
			WeaponModel?.OnAttack();
			OwnerCharacter?.PlayGunFire( heavy: false );
		}

		LaunchRepeaterSingle( ray );
	}

	public override void SecondaryAttack()
	{
		if ( IsHeld && UsesAmmo && PrimaryAmmoType is not null && !TakePrimaryAmmo( 3 ) )
			return;

		SetNextFire( WeaponSecondaryDelay );
		var ray = ComputeSpreadAimRay();

		if ( !IsProxy )
		{
			SetPrimaryLoop( false );
			_primaryShotsInBurst = 0;
			PlayTrackedShotSound();
			NotifyFired();
			WeaponModel?.OnAttack();
			OwnerCharacter?.PlayGunFire( heavy: true );
		}

		LaunchRepeaterBurst( ray );
	}


	[Rpc.Host( NetFlags.OwnerOnly )]
	private void LaunchRepeaterSingle( Ray ray )
	{
		if ( !IsActive || !ray.Position.IsFinite || !ray.Forward.IsFinite )
			return;

		if ( Owner.IsValid() && ray.Position.Distance( Owner.EyePosition ) > 128f )
			return;

		SpawnProjectileOnHost(
			ray,
			ProjectileModel3do,
			ProjectileSpeedJku,
			ProjectileDamage,
			ProjectileMinDamage,
			ProjectileDamageDecayRate,
			ProjectileGlowColor,
			ImpactSpriteName );

		var flashPos = WeaponModel is { IsValid: true } wm ? wm.GetMuzzleTransform().Position : ray.Position;
		BroadcastPrimaryRapidVisuals( flashPos );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void LaunchRepeaterBurst( Ray baseRay )
	{
		if ( !IsActive || !baseRay.Position.IsFinite || !baseRay.Forward.IsFinite )
			return;

		if ( Owner.IsValid() && baseRay.Position.Distance( Owner.EyePosition ) > 128f )
			return;

		var baseRot = Rotation.LookAt( baseRay.Forward.Normal, Vector3.Up );
		// Exact weap_repeater.cog 3-barrel triangle pattern: (4,0,0), (-2.5,2.5,0), (-2.5,-2.5,0) in Sith PYR.
		(float Pitch, float Yaw)[] pattern =
		[
			(-4.0f, 0.0f),
			(2.5f, 2.5f),
			(2.5f, -2.5f),
		];

		foreach ( var (pitch, yaw) in pattern )
		{
			var dir = (baseRot * Rotation.From( pitch, yaw, 0f )).Forward;
			SpawnProjectileOnHost(
				new Ray( baseRay.Position, dir ),
				ProjectileModel3do,
				ProjectileSpeedJku,
				ProjectileDamage,
				ProjectileMinDamage,
				ProjectileDamageDecayRate,
				ProjectileGlowColor,
				ImpactSpriteName );
		}

		var flashPos = WeaponModel is { IsValid: true } wm ? wm.GetMuzzleTransform().Position : baseRay.Position;
		BroadcastSecondaryVisuals( flashPos );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void BroadcastPrimaryRapidVisuals( Vector3 muzzlePos )
	{
		ShowProxyShotVisuals( muzzlePos, 0.65f );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void BroadcastSecondaryVisuals( Vector3 muzzlePos )
	{
		ShowProxyShotVisuals( muzzlePos, 1.0f );
	}

	private void ShowProxyShotVisuals( Vector3 muzzlePos, float proxyVolume )
	{
		if ( Application.IsDedicatedServer )
			return;

		SpawnMuzzleFlash( muzzlePos, ProjectileGlowColor, MuzzleFlashRadius, MuzzleFlashDuration );

		if ( IsProxy )
		{
			PlayOwnerSound( FireSoundWav, proxyVolume );
			WeaponModel?.OnAttack();
		}
	}

	private void PlayTrackedShotSound( float volume = 1f )
	{
		if ( Application.IsDedicatedServer )
			return;

		SithMount.StopSoundHandle( ref _shotHandle, 0.01f );
		_shotHandle = PlayOwnerSound( FireSoundWav, volume );
	}

	private void SetPrimaryLoop( bool active )
	{
		if ( active == _loopingPrimary )
			return;

		_loopingPrimary = active;
		if ( !active )
		{
			SithMount.StopSoundHandle( ref _loopHandle, 0.015f );
			return;
		}

		MaintainPrimaryLoop();
	}

	private void MaintainPrimaryLoop()
	{
		if ( Application.IsDedicatedServer || ContentMount is not { } mount )
			return;

		if ( _loopSound is null || !_loopSound.IsValid )
			_loopSound = mount.LoadLoopingSound( "rpeatrlp.wav" );

		if ( _loopSound is null || !_loopSound.IsValid )
			return;

		MaintainOwnerLoop( ref _loopHandle, _loopSound, 0.9f, 400f, 1600f );
	}

	protected override void OnHolstered()
	{
		SetPrimaryLoop( false );
		SithMount.StopSoundHandle( ref _shotHandle, 0.01f );
		_primaryShotsInBurst = 0;
		base.OnHolstered();
	}

	protected override void OnDestroy()
	{
		SetPrimaryLoop( false );
		SithMount.StopSoundHandle( ref _shotHandle, 0.01f );
		_primaryShotsInBurst = 0;
		base.OnDestroy();
	}
}
