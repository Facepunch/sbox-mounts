using GoldSrc.HalfLife;
using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

[Title( "Book Laser" ), Category( "Cry of Fear" )]
[WeaponPickup( "booklazer", null, 0, WeaponBucket.Equipment, 6, ClassName = "booklaser", SelectionBucket = 2, Weight = 1,
	ModelDirectory = "models/weapons/booklaser", PickupModel = "w_booklaser", Mount = "cof" )]
public sealed class BookLaser : BulletWeapon
{
	const float PulseInterval = 0.1f;
	const float AttackTimeout = 0.3f;
	const float BurnSoundDuration = 2;
	const float SprayInterval = 1f / 20;
	const string BurnSound = "weapons/booklaser/flamethrower_burn.wav";

	TimeUntil _continueUntil, _nextPulse, _restartAt;
	TimeUntil _nextBurnSound, _nextSpray;
	bool _firing, _playing;
	SoundHandle _burn;

	internal override Vector2 PelletSpread => Vector2.One * 0.04362f;
	internal override int PlayerMuzzleFlash => -1;
	internal override string WorldModelPath => "models/weapons/booklaser/w_booklaser.mdl";
	internal override (string Name, float? Delay) IdleAnimation => ("idle", null);
	internal override bool CanIdle => !_playing;
	public override Ray AimRay => Owner.IsValid() ? Owner.EyeTransform.ForwardRay : base.AimRay;

	internal override void Configure()
	{
		UsesAmmo = UsesClips = false;
		DeployTime = 40f / 30;
		PrimaryAutomatic = true;
		PrimaryDelay = PulseInterval;
		HoldType = WeaponHolds.Melee;
		Handedness = WeaponHandedness.Right;
		Ballistics = new() { Damage = 5, Pellets = 6, Range = 400, Radius = 0, Force = 0 };
		AttackDamageTags = ["burn", "bullet", "nevergib"];
	}

	public override bool CanSecondaryAttack() => false;
	public override void PrimaryAttack() => ContinueFire();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void ContinueFire()
	{
		if ( _restartAt > 0 || !IsActive || !Owner.IsValid() || MapState.PlayerVitals( Owner ) is not { Health: > 0 } ) return;
		_continueUntil = AttackTimeout;
		if ( _firing ) return;

		_firing = true;
		_nextPulse = PulseInterval;
		ScreenEffects.Shake( Scene, Owner.EyePosition, 5, 0.5f, 0.2f, 25 );
		ShowStream( true );
	}

	protected override void Think()
	{
		base.Think();
		if ( Input.Released( "attack1" ) ) ReleaseTrigger();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void ReleaseTrigger() => StopFire();

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Networking.IsHost && _firing )
		{
			if ( _continueUntil <= 0 || !IsActive || !Owner.IsValid() || MapState.PlayerVitals( Owner ) is not { Health: > 0 } )
				StopFire();
			else if ( _nextPulse <= 0 )
			{
				_nextPulse = PulseInterval;
				var ray = AimRay;
				for ( var i = 0; i < Ballistics.Pellets; ++i )
				{
					var hit = BulletTrace( ray, Ballistics.Range, 0 ).Run();
					if ( hit.Hit ) ShootBullet( hit, Ballistics.Damage, 0 );
				}
			}
		}
		UpdateStream();
	}

	void StopFire()
	{
		if ( !_firing ) return;
		_firing = false;
		_restartAt = PulseInterval;
		ShowStream( false );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowStream( bool firing )
	{
		if ( firing ) PostWeaponEvent( WeaponEvents.Attack );
		if ( Application.IsDedicatedServer ) return;

		StopSound();
		_playing = firing;
		if ( !firing )
		{
			SetNextFire( PulseInterval );
			ViewModel?.GetComponent<StudioWeaponView>()?.Play( ShotSequence );
			PlaySample( "weapons/booklaser/flamethrower_end.wav", attenuation: 0.8f );
			return;
		}

		_nextSpray = _nextBurnSound = 0;
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( ShotSequence, holdLastFrame: true );
		PlaySample( "weapons/booklaser/flamethrower_ignite.wav", attenuation: 0.8f );
		if ( !IsProxy && Scene.Camera is { IsValid: true } camera )
			camera.GameObject.GetOrAddComponent<ScreenFadeDisplay>().Start( new Color32( 255, 0, 0, 64 ), 0.2f, 0, true );
	}

	void UpdateStream()
	{
		if ( !_playing || !Owner.IsValid() ) return;
		var origin = GetMuzzleTransform().Position;
		if ( _nextBurnSound <= 0 )
		{
			StopSound();
			_burn = PlaySample( BurnSound, attenuation: 0.8f );
			_nextBurnSound = BurnSoundDuration;
		}
		if ( _burn.IsValid() ) _burn.Position = origin;

		if ( _nextSpray > 0 ) return;
		_nextSpray += SprayInterval;
		BookLaserPuff.Emit( ContentMount, origin, Owner.EyeTransform.Forward );
	}

	protected override void OnHolstered()
	{
		if ( Networking.IsHost ) StopFire();
		_playing = false;
		StopSound();
		base.OnHolstered();
	}

	protected override void OnDisabled()
	{
		_firing = _playing = false;
		StopSound();
		base.OnDisabled();
	}

	void StopSound()
	{
		_burn?.Stop();
		_burn = null;
	}
}
