using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "BFG" ), Category( "Brutal Half-Life" )]
[WeaponPickup( "bfg", "uranium", 250, WeaponBucket.Explosive, 8, PickupModel = "w_weapon", PreviewModel = "v_bfg", SelectionBucket = 5, Weight = 35, Mount = "bhl" )]
public sealed class Bfg : StudioWeapon
{
	const int ShotCost = 40;
	const float ChargeDuration = 0.7f;

	TimeUntil _release;
	TimeUntil _ready;
	bool _charging;
	SoundHandle _chargeSound;

	internal override string DeploySequence => "BFG_DEPLOY";
	internal override (string Name, float? Delay) IdleAnimation => ("BFG_IDLE", null);
	internal override bool CanIdle => !_charging;

	internal override void Configure()
	{
		HoldType = WeaponHolds.Rifle;
		UsesClips = false;
		StartingAmmo = ShotCost;
		DeployTime = 0.4f;
		PrimaryDelay = 1.4f;
	}

	internal override void PosePickup( SkinnedModelRenderer renderer ) => renderer.SetBodyGroup( "weapon", 3 );
	public override bool HasPrimaryAmmo() => !IsHeld || Ammo1 >= ShotCost;
	public override bool CanPrimaryAttack() => !_charging && base.CanPrimaryAttack();
	public override void PrimaryAttack() => BeginCharge();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void BeginCharge()
	{
		if ( !IsActive || !Owner.IsValid() || !HasPrimaryAmmo() || _charging || _ready > 0 ) return;
		_charging = true;
		_release = ChargeDuration;
		_ready = PrimaryDelay;
		ShowCharge();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowCharge()
	{
		StopChargeSound();
		_chargeSound = PlaySample( "weapons/bfgcharg.wav", attenuation: 0.5f, pitch: Game.Random.Float( 0.95f, 1.05f ) );
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( "BFG_FIRE1", idleAfter: 2 );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( _chargeSound.IsValid() ) _chargeSound.Position = WorldPosition;
		if ( !Networking.IsHost || !_charging || _release > 0 ) return;

		_charging = false;
		if ( !IsActive || !Owner.IsValid() || !TakePrimaryAmmo( ShotCost ) )
		{
			CancelChargePresentation();
			return;
		}

		var launch = OffsetLaunchRay( new Vector3( 0, 2.5f, 3 ) );
		NpcProjectile.Fire<BfgBolt>( Owner.GameObject, BfgBolt.SpritePath, 100, null, launch.Position, launch.Forward, null );
		ShowFire( launch.Forward );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowFire( Vector3 direction )
	{
		StopChargeSound();
		PlaySample( "weapons/bfgfire.wav" );
		if ( Owner is { IsProxy: false, IsDucking: false } player && player.Body.IsValid() )
			player.Body.Velocity -= direction * 200;
		PostWeaponEvent( WeaponEvents.Attack );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void CancelChargePresentation()
	{
		StopChargeSound();
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( "BFG_IDLE" );
	}

	void StopChargeSound()
	{
		_chargeSound?.Stop();
		_chargeSound = null;
	}

	protected override void OnHolstered()
	{
		_charging = false;
		StopChargeSound();
		base.OnHolstered();
	}

	protected override void OnDisabled()
	{
		_charging = false;
		StopChargeSound();
		base.OnDisabled();
	}
}
