using System;
using GoldSrc.HalfLife;

namespace GoldSrc.CryOfFear;

[Title( "Browning HP 9mm (Wheelchair)" ), Category( "Cry of Fear" )]
[WeaponPickup( "wheelchair_browning", "browningwheelchair", 130, WeaponBucket.Primary, 4, ClassName = "browning_wheelchair",
	SelectionBucket = 2, Weight = 5, ModelDirectory = "models/weapons/browning", PickupModel = "w_browning", Mount = "cof" )]
public sealed class WheelchairBrowning : BulletWeapon
{
	const float RecoveryInterval = 0.1f;
	const float RecoveryPerStep = 0.25f;
	const float ShotPenalty = 0.75f;
	const float DrawAfterReload = 1;

	[Property, Hide] public int PickupRounds { get; set; } = 13;

	float _accuracyPenalty;
	TimeUntil _recoverAt;
	bool _dryFired;

	internal override int FreshPickupRounds => PickupRounds;
	internal override int PlayerMuzzleFlash => 1;
	internal override string ShotSound => "weapons_new/browning/browning_fire.wav";
	internal override string WorldModelPath => "models/weapons/browning/w_browning.mdl";
	internal override string ReloadSequence => "holster";
	internal override float IdleAfterReloadStart => ReloadTime;
	internal override float? IdleAfterShot => 1;
	internal override (string Name, float? Delay) IdleAnimation => ("idle", null);
	bool Seated => Owner?.GetComponent<WheelchairDrive>()?.Riding == true;

	internal override Vector2 PelletSpread => Vector2.One * ((Seated ? 0.0349f : 0) + (_accuracyPenalty switch
	{
		< 1 => 0,
		< 2 => 0.00873f,
		< 3 => 0.02618f,
		< 4 => 0.05234f,
		_ => 0.08716f
	}));
	public override Ray AimRay => Owner.IsValid() ? Owner.EyeTransform.ForwardRay : base.AimRay;

	internal override void Configure()
	{
		HoldType = WeaponHolds.Pistol;
		Handedness = WeaponHandedness.Right;
		PrimaryAutomatic = false;
		ClipMaxSize = 13;
		DeployTime = 35f / 30;
		PrimaryDelay = 0.25f;
		ReloadTime = 3;
		Ballistics = new() { Damage = 10, Range = 8192, Radius = 0 };
	}

	internal void ApplyMapAmmo( int rounds )
	{
		if ( rounds == -2 )
		{
			Clip1 = 0;
			StartingAmmo = ClipMaxSize;
		}
		else if ( rounds > 0 )
		{
			PickupRounds = rounds;
			if ( rounds < ClipMaxSize ) Clip1 = rounds;
		}
	}

	public override bool CanSecondaryAttack() => false;
	public override bool CanReload() => IsActive && NextPrimaryFire <= 0 && base.CanReload();

	protected override void Think()
	{
		PrimaryAutomatic = Seated;
		base.Think();
	}

	public override void PrimaryAttack()
	{
		if ( Owner.IsValid() && WaterBody.Find( Scene, Owner.EyePosition ).IsValid() )
		{
			PlayDrySound();
			SetNextFire( PrimaryDelay );
			return;
		}
		if ( !HasPrimaryAmmo() ) return;

		if ( _recoverAt <= 0 )
		{
			var steps = 1 + MathF.Floor( -_recoverAt.Relative / RecoveryInterval );
			_accuracyPenalty = MathF.Max( 0, _accuracyPenalty - steps * RecoveryPerStep );
		}
		_accuracyPenalty += ShotPenalty;
		_recoverAt = RecoveryInterval;
		_dryFired = false;
		base.PrimaryAttack();
		if ( Clip1 == 0 ) SetNextPrimaryFire( 1 );
	}

	public override void DryFire()
	{
		if ( AutoReload && CanReload() )
		{
			Reload();
			return;
		}
		PlayDrySound();
		SetNextFire( RecoveryInterval );
	}

	void PlayDrySound()
	{
		var sample = _dryFired ? "weapon_fire_empty_noclick" : "weapon_fire_empty";
		_dryFired = true;
		PlaySample( $"weapons/{sample}.wav", volume: 0.8f, attenuation: 0.8f );
	}

	protected override void OnReloadStarted()
	{
		base.OnReloadStarted();
		if ( Networking.IsHost ) Clip1 = 0;
		PlaySample( "weapons/browning/browning_magout.wav", attenuation: 0.8f );
	}

	protected override void OnReloadFinished()
	{
		base.OnReloadFinished();
		if ( !IsActive || Clip1 <= 0 ) return;
		_dryFired = false;
		SetNextFire( DrawAfterReload );
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( DeploySequence );
		PlaySample( "weapons/browning/browning_magin.wav", attenuation: 0.8f );
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( Application.IsDedicatedServer || shot.NoEvents || !Owner.IsValid() ) return;

		var eye = Owner.EyeTransform;
		var shell = eye.Position + eye.Forward * 80 + eye.Right * 20;
		var velocity = eye.Forward * 40 + eye.Up * 200 + eye.Right * 220;
		ShellCasing.Eject( shell, eye.Rotation, false, velocity, ContentMount, "models/shell.mdl" );
		BrowningMuzzleSmoke.Emit( ContentMount, GetMuzzleTransform(), eye.Rotation );
		if ( !IsProxy && !Owner.ThirdPerson )
			MeleeViewPunch.Apply( Scene.Camera, new Angles( -3, Game.Random.Int( -2, 2 ), 0 ) );
	}
}
