using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "Plasma Rifle" ), Category( "Brutal Half-Life" )]
[WeaponPickup( "plasmarifle", "uranium", 250, WeaponBucket.Primary, 11, PickupModel = "w_weapon", SelectionBucket = 5, Weight = 25, Mount = "bhl" )]
public sealed class PlasmaRifle : StudioWeapon
{
	const float BoltDamage = 8;
	const float BurstEndDelay = 0.65f;
	TimeUntil _nextBolt;
	TimeUntil _burstEnd;
	bool _firing;
	bool _deployedBefore;

	internal override string WorldModelPath => "models/w_weapon.mdl";
	internal override string DeploySequence => _deployedBefore ? "PLASMARIFLE_DEPLOY" : "PLASMARIFLE_FIRST_DEPLOY";
	internal override (string Name, float? Delay) IdleAnimation => ("PLASMARIFLE_IDLE", null);
	internal override bool CanIdle => !_firing;

	internal override void Configure()
	{
		HoldType = WeaponHolds.Rifle;
		UsesClips = false;
		StartingAmmo = 40;
		PrimaryDelay = 0.07f;
		PrimaryAutomatic = true;
	}

	internal override void PosePickup( SkinnedModelRenderer renderer ) => renderer.SetBodyGroup( "weapon", 18 );
	internal override void SetupHeldModel( SkinnedModelRenderer renderer ) => PosePickup( renderer );

	protected override void OnEquipped()
	{
		DeployTime = _deployedBefore ? 0.91f : 1.16f;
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
		if ( !IsActive || !Owner.IsValid() || _nextBolt > 0 || !TakePrimaryAmmo() ) return;

		_nextBolt = PrimaryDelay;
		var launch = OffsetLaunchRay( new Vector3( 8, 3.5f, 2.5f ) );
		var submerged = WaterBody.Find( Scene, Owner.EyePosition ).IsValid();
		NpcProjectile.Fire<PlasmaBolt>( Owner.GameObject, PlasmaBolt.SpriteAsset, BoltDamage, null,
			launch.Position, launch.Forward, submerged ? 1000 : 2000 );
		ShowFire( Game.Random.Int( 1, 2 ), !HasPrimaryAmmo() );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowFire( int variant, bool empty )
	{
		_firing = true;
		_burstEnd = 0.14f;
		PlaySample( "weapons/plasmarifle_fire.wav" );
		PostWeaponEvent( WeaponEvents.Attack );
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( $"PLASMARIFLE_FIRE{variant}" );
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
		ViewModel?.GetComponent<StudioWeaponView>()?.Play(
			Game.Random.Int( 0, 1 ) == 0 ? "PLASMARIFLE_FIRE_HEAT" : "PLASMARIFLE_FIRE_HEAT2" );
	}
}
