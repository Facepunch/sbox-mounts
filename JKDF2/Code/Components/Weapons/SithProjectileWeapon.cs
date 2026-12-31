using System;

namespace SithEngine;

[Hide]
public abstract class SithProjectileWeapon : SithWeapon
{
	protected abstract string ProjectileModel3do { get; }
	protected abstract float ProjectileSpeedJku { get; }
	protected virtual float ProjectileDamage => 30f;
	protected virtual float ProjectileMinDamage => 10f;
	protected virtual float ProjectileDamageDecayRate => 10f;
	protected virtual float ProjectileLifetime => 4f;
	protected virtual Color ProjectileGlowColor => new( 1f, 0.28f, 0.08f );

	protected virtual string ImpactSpriteName => "bryx.spr";
	protected virtual float ImpactLifetime => 0.5f;
	protected virtual float ImpactBlastTime => 0.3f;
	protected virtual string HitSoundWav => "shothit02.wav";
	protected virtual string FleshHitSoundWav => "kbodyhit01.wav";
	protected virtual bool ProjectileDeflectableByMagSeal => false;
	protected virtual string ProjectileRicochetSoundWav => null;

	protected virtual float MuzzleFlashRadius => 140f;
	protected virtual float MuzzleFlashDuration => 0.1f;
	protected virtual bool IsHeavyThirdPersonFire => false;

	public override void PrimaryAttack()
	{
		if ( IsHeld && !ConsumeShotAmmo() )
			return;

		SetNextFire( WeaponPrimaryDelay );
		var ray = ComputeSpreadAimRay();

		// Apply immediate local feedback on the owning client before host RPC roundtrip.
		if ( !IsProxy )
		{
			NotifyFired();
			PlayOwnerSound( FireSoundWav );
			WeaponModel?.OnAttack();
			OwnerCharacter?.PlayGunFire( IsHeavyThirdPersonFire );
		}

		LaunchProjectile( ray );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	protected void LaunchProjectile( Ray ray )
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
		BroadcastFireEffects( flashPos );
	}

	protected SithProjectile SpawnProjectileOnHost(
		Ray ray,
		string model3do,
		float speedJku,
		float damage,
		float minDamage,
		float decayRate,
		Color glowColor,
		string impactSprite )
	{
		var mount = ContentMount;
		float scale = mount?.UnitScale ?? 400f;
		var ownerGo = Owner.IsValid() ? Owner.GameObject : GameObject;
		var dir = ray.Forward.Normal;

		var projGo = new GameObject( true, $"{WeaponDisplayName} Bolt" )
		{
			WorldPosition = ray.Position,
			WorldRotation = Rotation.LookAt( dir, Vector3.Up )
		};

		var proj = projGo.AddComponent<SithProjectile>();
		proj.Velocity = dir * (speedJku * scale);
		proj.Damage = damage;
		proj.MinDamage = minDamage;
		proj.DamageDecayRate = decayRate;
		proj.BoltColor = glowColor;
		proj.ProjectileModelUrl = mount?.FindModelUrl( model3do );
		proj.HitSoundUrl = mount?.FindSoundUrl( HitSoundWav );
		proj.FleshHitSoundUrl = mount?.FindSoundUrl( FleshHitSoundWav );
		proj.ImpactSpriteName = impactSprite;
		proj.ImpactLifetime = ImpactLifetime;
		proj.ImpactBlastTime = ImpactBlastTime;
		proj.OwnerObject = ownerGo;
		proj.Lifetime = ProjectileLifetime;
		proj.DeflectableByMagSeal = ProjectileDeflectableByMagSeal;
		if ( !string.IsNullOrWhiteSpace( ProjectileRicochetSoundWav ) )
			proj.RicochetSoundUrl = mount?.FindSoundUrl( ProjectileRicochetSoundWav );
		else if ( ProjectileDeflectableByMagSeal )
			proj.RicochetSoundUrl = mount?.FindSoundUrl( "ricochet01.wav" );

		projGo.NetworkSpawn( true, null );

		// Emit gunfire combat-danger awareness (Channel 1, 4.0 JKU) and incoming-bolt Dodge warning.
		SithAwarenessSystem.Emit( Scene, SithAwarenessChannel.CombatDanger, ray.Position, ownerGo, 4.0f, ownerGo, 1.5f, Sandbox.Npcs.StimulusKinds.Gunshot );
		SithAwarenessSystem.EmitTargetedBolt( Scene, ownerGo, projGo, ray.Position, proj.Velocity, SithNpc.GlobalDifficulty );

		return proj;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	protected void BroadcastFireEffects( Vector3 muzzlePos )
	{
		if ( Application.IsDedicatedServer )
			return;

		if ( IsProxy )
		{
			PlayOwnerSound( FireSoundWav );
			WeaponModel?.OnAttack();
		}

		SpawnMuzzleFlash( muzzlePos, ProjectileGlowColor, MuzzleFlashRadius, MuzzleFlashDuration );
	}
}
