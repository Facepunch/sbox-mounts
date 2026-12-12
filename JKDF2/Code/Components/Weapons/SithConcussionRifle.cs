using System;

namespace SithEngine;

[Title( "Concussion Rifle" )]
[Category( "Sith Engine" )]
[Icon( "flash_on" )]
[Library( "sith_weapon_concrifle" )]
public sealed class SithConcussionRifle : SithProjectileWeapon
{
	protected override string WeaponDisplayName => "Concussion Rifle";
	protected override int WeaponSlot => 3;
	protected override int WeaponSlotOrder => 1;
	protected override string WeaponHoldType => WeaponHolds.Rifle;
	protected override WeaponHandedness PreferredHandedness => WeaponHandedness.Both;
	protected override string ViewModel3do => "conv.3do";
	protected override string WorldModel3do => "cong.3do";
	protected override string PickupModel3do => "conp.3do";

	protected override string AmmoResourcePath => "mount://jkdf2/ammo/power.ammo";
	protected override int AmmoPerShot => 8;
	protected override bool AllowPartialLastShot => false;
	protected override int WeaponStartingAmmo => 32;

	protected override float WeaponPrimaryDelay => 1.2f;
	protected override bool WeaponPrimaryAutomatic => true;
	protected override float WeaponSecondaryDelay => 1.2f;
	protected override bool WeaponSecondaryAutomatic => true;
	protected override float WeaponDeployTime => 14f / 15f;

	protected override string MountSoundWav => "df_rif_ready.wav";
	protected override string DismountSoundWav => "putweaponaway01.wav";
	protected override string FireSoundWav => "concuss5.wav";
	protected override string OutSoundWav => "concuss1.wav";

	protected override Vector3 FireOffsetSith => new( 0.02f, 0.15f, 0f );
	protected override float SpreadPitchDegrees => 0f;
	protected override float SpreadYawDegrees => 0f;

	protected override string ProjectileModel3do => "con0.3do";
	protected override float ProjectileSpeedJku => 7f;
	protected override float ProjectileDamage => 20f;
	protected override float ProjectileMinDamage => 20f;
	protected override float ProjectileDamageDecayRate => 0f;
	protected override float ProjectileLifetime => 10f;
	protected override Color ProjectileGlowColor => new( 0.25f, 0.65f, 1f );

	protected override string ImpactSpriteName => "conx.spr";
	protected override float ImpactLifetime => 1.0f;
	protected override float ImpactBlastTime => 1.0f;
	protected override string HitSoundWav => "expl_09.wav";
	protected override string FleshHitSoundWav => "expl_09.wav";
	protected override float MuzzleFlashRadius => 240f;
	protected override float MuzzleFlashDuration => 0.2f;
	protected override bool IsHeavyThirdPersonFire => true;

	public override bool HasSecondaryAmmo() => !IsHeld || !UsesAmmo || PrimaryAmmoType is null || Ammo1 >= 4;

	public override void PrimaryAttack()
	{
		if ( IsHeld && !ConsumeShotAmmo() )
			return;

		SetNextFire( WeaponPrimaryDelay );
		var ray = ComputeSpreadAimRay();
		ApplyLocalShotFeedback( ray.Forward );
		LaunchConcussionBolt( ray );
	}

	public override void SecondaryAttack()
	{
		if ( IsHeld && UsesAmmo && PrimaryAmmoType is not null && !TakePrimaryAmmo( 4 ) )
			return;

		SetNextFire( WeaponSecondaryDelay );
		var ray = ComputeSpreadAimRay();
		ApplyLocalShotFeedback( ray.Forward );
		FireShockwaveBeam( ray );
	}

	private void ApplyLocalShotFeedback( Vector3 dir )
	{
		if ( IsProxy )
			return;

		NotifyFired();
		PlayOwnerSound( FireSoundWav );
		WeaponModel?.OnAttack();
		OwnerCharacter?.PlayGunFire( heavy: true );

		// Match weap_concrifle.cog: ApplyForce(player, VectorScale(GetThingLVec(player), -80))
		if ( Owner.IsValid() && Owner.Body.IsValid() )
			Owner.Body.Velocity -= dir.Normal * 200f;
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void LaunchConcussionBolt( Ray ray )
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
			ProjectileDamage,
			ProjectileMinDamage,
			decayRate: 0f,
			ProjectileGlowColor,
			ImpactSpriteName );

		proj.SplashDamage = 80f;
		proj.SplashRadius = 0.8f * scale;
		proj.SplashForce = 200f;
		proj.ExplosionSoundUrl = mount?.FindSoundUrl( "expl_09.wav" );
		proj.ImpactLightRadius = 320f;
		proj.SmokeTrailInterval = 0.05f;
		proj.SmokeMaterialUrl = mount?.FindMaterialUrl( "00gsmoke.mat" );
		proj.SmokeTint = new Color( 0.35f, 0.75f, 1f );

		var flashPos = WeaponModel is { IsValid: true } wm ? wm.GetMuzzleTransform().Position : ray.Position;
		BroadcastFireEffects( flashPos );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void FireShockwaveBeam( Ray ray )
	{
		if ( !IsActive || !ray.Position.IsFinite || !ray.Forward.IsFinite )
			return;

		if ( Owner.IsValid() && ray.Position.Distance( Owner.EyePosition ) > 128f )
			return;

		float scale = ContentMount?.UnitScale ?? 400f;
		float range = 5.0f * scale;
		var ownerGo = Owner.IsValid() ? Owner.GameObject : GameObject;

		var hit = Scene.Trace.Ray( ray.Position, ray.Position + ray.Forward.Normal * range )
			.WithCollisionRules( "bullet" )
			.WithoutTags( "playercontroller" )
			.IgnoreGameObjectHierarchy( ownerGo )
			.Run();

		if ( hit.Hit && hit.GameObject.IsValid() )
		{
			float distJku = hit.Distance / MathF.Max( 1f, scale );
			float dmg = MathF.Max( 20f, 80f - distJku );

			foreach ( var target in hit.GameObject.Components.GetAll<Component.IDamageable>( FindMode.EverythingInSelfAndAncestors ) )
			{
				var info = new DamageInfo( dmg, ownerGo, GameObject )
				{
					Position = hit.EndPosition
				};
				info.Tags.Add( "concussion" );
				target.OnDamage( info );
			}

			if ( hit.GameObject.Components.GetInAncestorsOrSelf<PlayerController>() is { IsValid: true } pc && pc.Body.IsValid() )
				pc.Body.Velocity += (ray.Forward.Normal + Vector3.Up * 0.25f).Normal * 180f;
			else if ( hit.GameObject.Components.GetInAncestorsOrSelf<Rigidbody>() is { IsValid: true, MotionEnabled: true } rb )
				rb.Velocity += (ray.Forward.Normal + Vector3.Up * 0.25f).Normal * 180f;
		}

		var flashPos = WeaponModel is { IsValid: true } wm ? wm.GetMuzzleTransform().Position : ray.Position;
		BroadcastBeamEffects( flashPos, hit.EndPosition, hit.Hit, hit.Normal );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void BroadcastBeamEffects( Vector3 start, Vector3 end, bool hit, Vector3 normal )
	{
		if ( Application.IsDedicatedServer )
			return;

		if ( IsProxy )
			PlayOwnerSound( FireSoundWav );
		SpawnMuzzleFlash( start, ProjectileGlowColor, MuzzleFlashRadius, MuzzleFlashDuration );

		if ( IsProxy )
			WeaponModel?.OnAttack();

		if ( Scene is not null )
		{
			var beamGo = new GameObject( true, "ConcBlastRings" ) { WorldPosition = start };
			var beamFx = beamGo.AddComponent<SithConcussionBeamEffect>();
			beamFx.Start = start;
			beamFx.End = end;
			beamFx.HasHit = hit;
			beamFx.HitNormal = normal;
			beamFx.UnitScale = ContentMount?.UnitScale ?? 400f;
		}

		if ( hit )
		{
			var hitPos = end + (normal.LengthSquared > 1e-4f ? normal.Normal * 4f : Vector3.Zero);
			SpawnMuzzleFlash( hitPos, new Color( 0.4f, 0.85f, 1f ), 180f, 0.25f );
		}
	}
}
