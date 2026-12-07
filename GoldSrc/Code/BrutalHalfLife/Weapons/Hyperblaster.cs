using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "Hyperblaster" ), Category( "Brutal Half-Life" )]
[WeaponPickup( "hyperblaster", "uranium", 250, WeaponBucket.Primary, 10, PickupModel = "w_weapon", SelectionBucket = 5, Weight = 20, Mount = "bhl" )]
public sealed class Hyperblaster : StudioWeapon
{
	const float BoltDamage = 17;
	const float BurstEndDelay = 0.65f;
	TimeUntil _nextBolt;
	TimeUntil _burstEnd;
	bool _firing;
	bool _deployedBefore;
	int _boltsInCycle;

	internal override string WorldModelPath => "models/w_weapon.mdl";
	internal override string DeploySequence => _deployedBefore ? "HYPERBLASTER_DEPLOY" : "HYPERBLASTER_FIRST_DEPLOY";
	internal override string ReloadSequence => "HYPERBLASTER_RELOAD";
	internal override float IdleAfterReloadStart => 1.7f;
	internal override (string Name, float? Delay) IdleAnimation => ("HYPERBLASTER_IDLE", null);
	internal override bool CanIdle => !_firing;

	internal override void Configure()
	{
		HoldType = WeaponHolds.Rifle;
		ClipMaxSize = 30;
		PrimaryDelay = 0.09f;
		PrimaryAutomatic = true;
		ReloadTime = 1.7f;
	}

	internal override void PosePickup( SkinnedModelRenderer renderer ) => renderer.SetBodyGroup( "weapon", 17 );
	internal override void SetupHeldModel( SkinnedModelRenderer renderer ) => PosePickup( renderer );

	protected override void OnEquipped()
	{
		DeployTime = _deployedBefore ? 0.83f : 2.5f;
		_boltsInCycle = 0;
		_nextBolt = 0;
		base.OnEquipped();
	}

	protected override void OnHolstered()
	{
		_deployedBefore = true;
		_firing = false;
		base.OnHolstered();
	}

	protected override void CreateViewModel()
	{
		base.CreateViewModel();
		if ( ViewModel?.GetComponent<SkinnedModelRenderer>() is not { } renderer ) return;
		renderer.SetBodyGroup( "arms", 1 );
		renderer.SetBodyGroup( "leg", 2 );
	}

	protected override bool WantsSecondaryAttack() => false;
	public override bool CanSecondaryAttack() => false;
	public override void PrimaryAttack() => FireBolt();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void FireBolt()
	{
		if ( !IsActive || !Owner.IsValid() || IsReloading || _nextBolt > 0 || !TakePrimaryAmmo() ) return;

		_nextBolt = PrimaryDelay;
		var offset = (_boltsInCycle + 1) * 0.5f + 2.5f;
		_boltsInCycle = (_boltsInCycle + 1) % 8;
		var launch = OffsetLaunchRay( new Vector3( 24, offset + 2, offset + 2 ) );
		var submerged = WaterBody.Find( Scene, Owner.EyePosition ).IsValid();
		NpcProjectile.Fire<HyperblasterBolt>( Owner.GameObject, HyperblasterBolt.ModelAsset, BoltDamage, null,
			launch.Position, launch.Forward, submerged ? 1000 : 2000 );

		var empty = Clip1 == 0;
		if ( empty ) _nextBolt = BurstEndDelay;
		ShowFire( empty );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowFire( bool empty )
	{
		PlaySample( "weapons/hyperblaster_fire.wav" );
		PostWeaponEvent( WeaponEvents.Attack );
		if ( !_firing )
			ViewModel?.GetComponent<StudioWeaponView>()?.Play( "HYPERBLASTER_FIRELOOP", idleAfter: float.PositiveInfinity );
		_firing = true;
		_burstEnd = 0.16f;
		if ( empty ) EndBurst();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( _firing && _burstEnd <= 0 ) EndBurst();
	}

	void EndBurst()
	{
		_firing = false;
		SetNextPrimaryFire( BurstEndDelay );
		if ( Networking.IsHost ) _nextBolt = BurstEndDelay;
		if ( !IsReloading )
			ViewModel?.GetComponent<StudioWeaponView>()?.Play( Game.Random.Int( 0, 1 ) == 0 ? "HYPERBLASTER_FIRE1" : "HYPERBLASTER_FIRE2" );
	}
}
