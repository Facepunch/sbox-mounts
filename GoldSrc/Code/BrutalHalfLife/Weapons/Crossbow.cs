using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "Crossbow" ), Category( "Brutal Half-Life" )]
[WeaponPickup( "crossbow", "bolts", 250, WeaponBucket.ShotgunOrPrecision, 2, PickupModel = "w_weapon", SelectionBucket = 2, Weight = 10, Mount = "bhl" )]
public sealed class Crossbow : ClassicCrossbow
{
	const string BoltModel = "mount://bhl/bhl_v3/models/bolt.mdl.vmdl";
	const string ZoomSound = "weapons/sniper_zoom.wav";
	bool _hasDrawn;
	string _draw = "CROSSBOW_FIRST_DEPLOY";

	internal override string DeploySequence => _draw;
	internal override string ScopedBoltModel => BoltModel;
	internal override string ShotSequence => Clip1 > 0 ? "CROSSBOW_FIRE" : Ammo1 > 0 ? "CROSSBOW_FIRE_LAST" : null;
	internal override float? IdleAfterShot => Clip1 > 0 ? 5 : 0.75f;
	internal override string ReloadSequence => Clip1 == 0 ? "CROSSBOW_RELOAD_EMPTY" : "CROSSBOW_RELOAD";
	internal override float IdleAfterReloadStart => Game.Random.Float( 5, 8 );
	internal override float ScopedDamage( GameObject target ) =>
		WeaponDamage.ForTarget( Owner?.GameObject, target, BoltDamage, 120 );

	public override Ray AimRay => Owner.IsValid()
		? OffsetLaunchRay( Zoomed ? new Vector3( 0, 0, -2 ) : new Vector3( 0, 2.5f, -4.5f ) )
		: base.AimRay;

	internal override void Configure()
	{
		base.Configure();
		PrimaryAutomatic = false;
		PrimaryDelay = 0.9f;
		ReloadTime = 1.1f;
	}

	internal override void PosePickup( SkinnedModelRenderer renderer ) => renderer.SetBodyGroup( "weapon", 4 );

	protected override void OnEquipped()
	{
		var first = !_hasDrawn && Clip1 != 0;
		_draw = first ? "CROSSBOW_FIRST_DEPLOY" : Clip1 == 0 ? "CROSSBOW_DEPLOY_EMPTY" : "CROSSBOW_DEPLOY";
		DeployTime = first ? 2.48f : 0.75f;
		base.OnEquipped();
		_hasDrawn = true;
	}

	protected override void CreateViewModel()
	{
		base.CreateViewModel();
		if ( ViewModel?.GetComponent<SkinnedModelRenderer>() is not { } renderer ) return;
		renderer.SetBodyGroup( "arms", Owner?.GetComponent<Maps.HevSuit>().IsValid() == true ? 1 : 0 );
	}

	internal override void PlayIdle( StudioWeaponView view )
	{
		var fidget = Game.Random.Float( 0, 1 ) > 0.75f;
		var name = Clip1 == 0 ? "CROSSBOW_IDLE1_EMPTY" : fidget ? "CROSSBOW_IDLE2" : "CROSSBOW_IDLE1";
		view.Play( name, idleAfter: fidget ? 9 : 10 );
	}

	public override bool CanSecondaryAttack() => (Zoomed || Owner is { IsOnGround: true }) && base.CanSecondaryAttack();

	public override void SecondaryAttack()
	{
		base.SecondaryAttack();
		ApplyScope();
		PlayZoomSound();
	}

	protected override void OnReloadStarted()
	{
		var wasZoomed = Zoomed;
		base.OnReloadStarted();
		ApplyScope();
		if ( wasZoomed ) PlayZoomSound();
		// The magazine fills before either trigger is ready again.
		var delay = Clip1 == 0 ? 3.2f : 2.5f;
		SetNextFire( delay );
		BlockProjectileLaunch( delay );
	}

	void ApplyScope()
	{
		if ( ViewModel?.GetComponent<SkinnedModelRenderer>() is { } renderer )
			renderer.RenderOptions.Overlay = !Zoomed;
	}

	void PlayZoomSound() =>
		PlaySample( ZoomSound, pitch: Game.Random.Int( 94, 106 ) * 0.01f, attenuation: 0.8f );

	internal override void PlayLaunchSound()
	{
		PlaySample( "weapons/xbow_fire1.wav", pitch: Game.Random.Int( 93, 108 ) * 0.01f );
		PlaySample( "weapons/xbow_reload1.wav", Game.Random.Float( 0.95f, 1 ), Game.Random.Int( 93, 108 ) * 0.01f );
	}

	internal override CrossbowBolt SpawnBolt( Ray ray, float speed ) =>
		NpcProjectile.Fire<BrutalCrossbowBolt>( Owner.GameObject, BoltModel, BoltDamage, null, ray.Position, ray.Forward,
			speed, bolt => bolt.UseTargetDamage = true );

	internal override void OnViewSequenceEvent( Mdl.Event animationEvent, SkinnedModelRenderer renderer )
	{
		if ( animationEvent.Index == 5004 ) PlaySample( animationEvent.Options );
	}
}
