using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "Quake Rocket Launcher" ), Category( "Brutal Half-Life" )]
[WeaponPickup( "qrocket", "rockets", 50, WeaponBucket.Explosive, 7, PickupModel = "w_weapon", SelectionBucket = 3, Weight = 30, Mount = "bhl" )]
public sealed class QuakeRocketLauncher : ProjectileWeapon
{
	internal override string WorldModelPath => "models/w_weapon.mdl";
	internal override string DeploySequence => "QROCKET_DEPLOY";
	internal override string ShotSequence => "QROCKET_FIRE";
	internal override float? IdleAfterShot => 1.5f;
	internal override (string Name, float? Delay) IdleAnimation => ("QROCKET_IDLE2", Game.Random.Float( 4, 12 ));
	internal override bool CanIdle => HasPrimaryAmmo();
	internal override string ShotSound => "weapons/qrocket_fire.wav";

	internal override void Configure()
	{
		HoldType = WeaponHolds.Shoulder;
		UsesClips = false;
		StartingAmmo = 5;
		DeployTime = 0.56f;
		PrimaryDelay = 0.7f;
		PrimaryAutomatic = true;
	}

	internal override void PosePickup( SkinnedModelRenderer renderer ) => renderer.SetBodyGroup( "weapon", 19 );
	internal override void SetupHeldModel( SkinnedModelRenderer renderer ) => PosePickup( renderer );

	protected override void CreateViewModel()
	{
		base.CreateViewModel();
		if ( ViewModel?.GetComponent<SkinnedModelRenderer>() is not { } renderer ) return;
		renderer.SetBodyGroup( "leftarm", 1 );
		renderer.SetBodyGroup( "leg", 1 );
	}

	public override Ray AimRay => Owner.IsValid() ? OffsetLaunchRay( new Vector3( 25, 16, 8 ) ) : base.AimRay;
	protected override bool WantsSecondaryAttack() => false;
	public override bool CanSecondaryAttack() => false;

	internal override bool Release( Ray ray )
	{
		const float campaignDamage = 100;
		var blastDamage = WeaponDamage.Deathmatch ? 120 : campaignDamage;
		if ( Owner is { IsDucking: false } player && player.Body.IsValid() )
			player.Body.Velocity -= ray.Forward * (player.IsOnGround ? 200 : 100);
		return NpcProjectile.Fire<QuakeRocket>( Owner.GameObject, QuakeRocket.ModelAsset, blastDamage, null, ray.Position,
			ray.Forward, 250, rocket =>
			{
				rocket.NormalDamage = campaignDamage;
				rocket.WideDrift = !Owner.IsDucking;
			} ).IsValid();
	}
}
