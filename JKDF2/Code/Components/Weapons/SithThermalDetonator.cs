using System;

namespace SithEngine;

[Title( "Thermal Detonator" )]
[Category( "Sith Engine" )]
[Icon( "local_fire_department" )]
[Library( "sith_weapon_thermdet" )]
public sealed class SithThermalDetonator : SithWeapon
{
	protected override string WeaponDisplayName => "Thermal Detonator";
	protected override int WeaponSlot => 4;
	protected override int WeaponSlotOrder => 0;
	protected override string WeaponHoldType => WeaponHolds.Throwable;
	protected override WeaponHandedness PreferredHandedness => WeaponHandedness.Right;
	protected override Vector3 WorldGripOffset => new( 0f, 0f, 1.5f );
	protected override Angles WorldGripAngles => Angles.Zero;

	protected override string ViewModel3do => "detv.3do";
	protected override string WorldModel3do => "detg.3do";
	protected override string PickupModel3do => "detp.3do";

	protected override string AmmoResourcePath => "mount://jkdf2/ammo/thermaldetonators.ammo";
	protected override int AmmoPerShot => 1;
	protected override bool AllowPartialLastShot => false;
	protected override int WeaponStartingAmmo => 3;

	protected override float WeaponPrimaryDelay => 0.8f;
	protected override float WeaponSecondaryDelay => 0.8f;
	protected override bool WeaponPrimaryAutomatic => false;
	protected override bool WeaponSecondaryAutomatic => false;
	protected override float WeaponDeployTime => 6f / 15f;

	protected override string MountSoundWav => null;
	protected override string DismountSoundWav => null;
	protected override string OutSoundWav => null;

	protected override bool IsSuppressingWaggle => _cocked;

	private bool _cocked;
	private bool _cockedSecondary;
	private bool _wasEmpty;
	private float _holdTime;
	private TimeUntil _throwVisualGrace;

	protected override bool WantsPrimaryAttack() => false;
	protected override bool WantsSecondaryAttack() => false;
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

		if ( !IsHeld || IsProxy || !IsActive )
		{
			_cocked = false;
			return;
		}

		bool downPri = Input.Down( "attack1" );
		bool downSec = Input.Down( "attack2" );

		if ( !_cocked )
		{
			if ( (downPri || downSec) && NextPrimaryFire <= 0f && NextSecondaryFire <= 0f && !IsReloading && HasPrimaryAmmo() )
			{
				_cocked = true;
				_cockedSecondary = downSec && !downPri;
				_holdTime = 0f;

				PlayOwnerSound( _cockedSecondary ? "thermclick02.wav" : "thermclick01.wav" );
				(ViewModel?.GetComponent<SithWeaponViewModel>())?.PlayClipAndHold( "prethrow", "prethrow_hold" );
				OwnerCharacter?.PlayThrowWindup();
			}
			return;
		}

		string activeInput = _cockedSecondary ? "attack2" : "attack1";
		if ( Input.Down( activeInput ) )
		{
			_holdTime += Time.Delta;
			if ( ViewModel.IsValid() && ViewModel.GetComponent<SithWeaponViewModel>() is { IsValid: true, IsHoldingPose: false } vm )
				vm.SnapToHold( "prethrow_hold" );
			return;
		}

		// Released throw button: scale throw power by hold duration (weap_thermdet.cog).
		_cocked = false;

		if ( !ConsumeShotAmmo() )
		{
			(ViewModel?.GetComponent<SithWeaponViewModel>())?.ReturnToIdle();
			return;
		}

		float powerScale = _cockedSecondary
			? Math.Clamp( _holdTime, 0.25f, 2.0f )
			: Math.Clamp( _holdTime, 0.7f, 2.0f );

		SetNextFire( WeaponPrimaryDelay );
		_throwVisualGrace = 8f / 15f;
		NotifyFired();
		(ViewModel?.GetComponent<SithWeaponViewModel>())?.PlayThrowAndRedraw( HasPrimaryAmmo() );
		OwnerCharacter?.PlayThrowToss();
		PostWeaponEvent( WeaponEvents.Attack );
		PlayOwnerSound( "thermalthrow01.wav" );

		var eye = Owner.IsValid() ? Owner.EyeTransform : WorldTransform;
		var ownerGo = Owner.IsValid() ? Owner.GameObject : GameObject;
		var desiredPos = eye.Position + eye.Forward * 20f + eye.Right * 4f - eye.Up * 4f;
		var clearTrace = Scene.Trace.Ray( eye.Position, desiredPos )
			.WithoutTags( "playercontroller" )
			.IgnoreGameObjectHierarchy( ownerGo )
			.Run();
		var spawnPos = clearTrace.Hit ? clearTrace.EndPosition - eye.Forward * 2f : desiredPos;
		var ownerVel = Owner.IsValid() ? Owner.Velocity : Vector3.Zero;

		ThrowDetonator( spawnPos, eye.Forward, ownerVel, powerScale, _cockedSecondary );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void ThrowDetonator( Vector3 origin, Vector3 dir, Vector3 ownerVel, float powerScale, bool timedBounce )
	{
		if ( !IsActive || !origin.IsFinite || !dir.IsFinite || dir.LengthSquared <= 1e-6f )
			return;

		if ( Owner.IsValid() && origin.Distance( Owner.EyePosition ) > 128f )
			return;

		float clampedScale = Math.Clamp( powerScale, 0.25f, 2.0f );
		var mount = ContentMount;
		float scale = mount?.UnitScale ?? 400f;
		var ownerGo = Owner.IsValid() ? Owner.GameObject : GameObject;
		var forward = dir.Normal;

		var go = new GameObject( true, "Thermal Detonator" )
		{
			WorldPosition = origin,
			WorldRotation = Rotation.LookAt( forward, Vector3.Up )
		};

		var throwBasis = Rotation.LookAt( forward, Vector3.Up );
		var throwUp = forward.z > 0.8f ? Vector3.Up : throwBasis.Up;

		var td = go.AddComponent<SithThrowable>();
		td.ModelUrl = mount?.FindModelUrl( "det0.3do" );
		td.Velocity = (forward * (2.0f * scale) + throwUp * (1.5f * scale)) * clampedScale + ownerVel * 0.4f;
		td.AngularVelocity = new Angles( 90f, 45f, 90f );
		td.Gravity = 4.0f * scale;
		td.AirDrag = 0.8f;
		td.SurfaceDrag = 1.0f;
		td.SlideFriction = 0.0f;
		td.BounceRestitution = 0.9f;
		td.ExplodeOnSurfaceHit = !timedBounce;
		td.ExplodeOnActorHit = true;
		td.StickToSurface = false;
		td.FuseSeconds = timedBounce ? 3.0f : 10.0f;
		td.SplashDamage = 75f;
		td.SplashRadius = 0.45f * scale;
		td.SplashForce = 220f;
		td.BounceSoundUrl = mount?.FindSoundUrl( "thermal1.wav" );
		td.ExplosionSoundUrl = mount?.FindSoundUrl( "expl_06.wav" );
		td.ImpactSpriteName = "detx.spr";
		td.ImpactLifetime = 0.8f;
		td.ImpactBlastTime = 0.7f;
		td.ImpactLightRadius = 320f;
		td.ExplosionColor = new Color( 1f, 0.55f, 0.15f );
		td.OwnerObject = ownerGo;

		go.NetworkSpawn( true, null );
	}

	private void UpdateInHandVisibility()
	{
		SithThrowable.UpdateInHandVisibility( this, WeaponDeployTime, _throwVisualGrace, ref _wasEmpty );
	}

	protected override void OnHolstered()
	{
		_cocked = false;
		base.OnHolstered();
	}
}
