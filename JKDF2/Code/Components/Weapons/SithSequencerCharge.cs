using System;

namespace SithEngine;

[Title( "Sequencer Charge" )]
[Category( "Sith Engine" )]
[Icon( "sensors" )]
[Library( "sith_weapon_seqcharge" )]
public sealed class SithSequencerCharge : SithWeapon
{
	protected override string WeaponDisplayName => "Sequencer Charge";
	protected override int WeaponSlot => 4;
	protected override int WeaponSlotOrder => 1;
	protected override string WeaponHoldType => WeaponHolds.Throwable;
	protected override WeaponHandedness PreferredHandedness => WeaponHandedness.Right;
	protected override Vector3 WorldGripOffset => new( 0f, 0f, 1.5f );
	protected override Angles WorldGripAngles => Angles.Zero;

	protected override string ViewModel3do => "seqv.3do";
	protected override string WorldModel3do => "seqg.3do";
	protected override string PickupModel3do => "seqp.3do";

	protected override string AmmoResourcePath => "mount://jkdf2/ammo/sequencercharges.ammo";
	protected override int AmmoPerShot => 1;
	protected override bool AllowPartialLastShot => false;
	protected override int WeaponStartingAmmo => 5;

	protected override float WeaponPrimaryDelay => 0.8f;
	protected override float WeaponSecondaryDelay => 0.8f;
	protected override bool WeaponPrimaryAutomatic => false;
	protected override bool WeaponSecondaryAutomatic => false;
	protected override float WeaponDeployTime => 7f / 15f;

	protected override string MountSoundWav => null;
	protected override string DismountSoundWav => null;
	protected override string OutSoundWav => null;

	private bool _wasEmpty;
	private TimeUntil _throwVisualGrace;

	public override bool HasSecondaryAmmo() => HasPrimaryAmmo();

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_wasEmpty = !HasPrimaryAmmo();
		if ( _wasEmpty && ViewModel.IsValid() && ViewModel.GetComponent<SithWeaponViewModel>() is { IsValid: true } vm )
			vm.Hidden = true;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		SithThrowable.UpdateInHandVisibility( this, WeaponDeployTime, _throwVisualGrace, ref _wasEmpty );
	}

	protected override void Think()
	{
		base.Think();
		UpdateInHandVisibility();
	}

	public override void PrimaryAttack() => PlaceFromTrigger( proximity: false );
	public override void SecondaryAttack() => PlaceFromTrigger( proximity: true );

	private void PlaceFromTrigger( bool proximity )
	{
		if ( IsHeld && !ConsumeShotAmmo() )
			return;

		SetNextFire( WeaponPrimaryDelay );
		_throwVisualGrace = 6f / 15f;

		if ( !IsProxy )
		{
			WeaponModel?.OnAttack();
			OwnerCharacter?.PlayChargePlace();
		}

		var eye = Owner.IsValid() ? Owner.EyeTransform : WorldTransform;
		PlaceCharge( eye.Position, eye.Forward, proximity );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void PlaceCharge( Vector3 eyePos, Vector3 eyeDir, bool proximity )
	{
		if ( !IsActive || !eyePos.IsFinite || !eyeDir.IsFinite || eyeDir.LengthSquared <= 1e-6f )
			return;

		if ( Owner.IsValid() && eyePos.Distance( Owner.EyePosition ) > 128f )
			return;

		var mount = ContentMount;
		float scale = mount?.UnitScale ?? 400f;
		var ownerGo = Owner.IsValid() ? Owner.GameObject : GameObject;
		var forward = eyeDir.Normal;

		var trace = Scene.Trace.Ray( eyePos, eyePos + forward * 72f )
			.WithoutTags( "playercontroller" )
			.IgnoreGameObjectHierarchy( ownerGo )
			.Run();

		Vector3 spawnPos;
		Vector3 initialVel;
		Rotation spawnRot;
		if ( trace.Hit )
		{
			var normal = trace.Normal.LengthSquared > 1e-4f ? trace.Normal.Normal : -forward;
			spawnPos = trace.EndPosition + normal * 3f;
			spawnRot = SithThrowable.AlignUpToNormal( normal );
			initialVel = -normal * 600f;
		}
		else
		{
			spawnPos = eyePos + forward * 24f;
			spawnRot = Rotation.LookAt( forward, Vector3.Up );
			initialVel = forward * 150f;
		}

		var go = new GameObject( true, "Sequencer Charge" )
		{
			WorldPosition = spawnPos,
			WorldRotation = spawnRot
		};

		var charge = go.AddComponent<SithThrowable>();
		charge.ModelUrl = mount?.FindModelUrl( "seq0.3do" );
		charge.Velocity = initialVel;
		charge.AngularVelocity = Angles.Zero;
		charge.ExplodeOnSurfaceHit = false;
		charge.ExplodeOnActorHit = false;
		charge.StickToSurface = true;
		charge.OnlyDetonateFromAoeDamage = true;
		charge.FuseSeconds = proximity ? 60f : 1.0f;
		charge.ProximityMode = proximity;
		charge.ProximityArmDelay = 2.0f;
		charge.ProximityRadius = 0.3f * scale;
		charge.CountdownLeadTime = 0.55f;
		charge.EnableStatusLight = true;
		charge.SplashDamage = 100f;
		charge.SplashRadius = 0.6f * scale;
		charge.SplashForce = 320f;
		charge.StickSoundUrl = mount?.FindSoundUrl( "schargeplace01.wav" );
		charge.ActivateSoundUrl = proximity ? mount?.FindSoundUrl( "schargecountdown02.wav" ) : null;
		charge.ExplosionSoundUrl = mount?.FindSoundUrl( "expl_07.wav" );
		charge.ImpactSpriteName = "seqx2.spr";
		charge.ImpactLifetime = 0.8f;
		charge.ImpactBlastTime = 0.7f;
		charge.ImpactLightRadius = 340f;
		charge.ExplosionColor = new Color( 1f, 0.55f, 0.15f );
		charge.OwnerObject = ownerGo;

		go.NetworkSpawn( true, null );
	}

	private void UpdateInHandVisibility()
	{
		SithThrowable.UpdateInHandVisibility( this, WeaponDeployTime, _throwVisualGrace, ref _wasEmpty );
	}
}
