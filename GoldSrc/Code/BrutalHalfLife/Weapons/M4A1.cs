using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "M4A1" ), Category( "Brutal Half-Life" )]
[WeaponPickup( "m4a1", "saw", 250, WeaponBucket.Primary, 7, PickupModel = "w_weapon", PreviewModel = "v_m4a1", SelectionBucket = 2, Weight = 20, Mount = "bhl" )]
public sealed class M4A1 : BrutalGrenadeRifle
{
	bool _deployedBefore;

	internal override string DeploySequence => _deployedBefore ? "M4A1_DEPLOY" : "M4A1_FIRST_DEPLOY";
	internal override string WorldModelPath => "models/p_weapon.mdl";
	internal override string ShotSequence => Game.Random.Int( 0, 1 ) == 0 ? "M4A1_shoot1" : "M4A1_shoot2";
	internal override string LaunchSequence => Game.Random.Int( 0, 1 ) == 0 ? "M4A1_launcher2" : "M4A1_launcher";
	internal override string ShotSound => "weapons/m4a1_fire.wav";
	internal override string ReloadSequence => Clip1 == 0 ? "M4A1_RELOAD_EMPTY" : "M4A1_RELOAD";
	internal override float IdleAfterReloadStart => ReloadTime;
	internal override (string Name, float? Delay) IdleAnimation =>
		(Game.Random.Int( 0, 1 ) == 0 ? "M4A1_IDLE1" : "M4A1_IDLE2", Game.Random.Float( 10, 15 ));
	internal override int PlayerMuzzleFlash => 40;
	internal override Vector2 PelletSpread => Vector2.One * (Owner is { IsDucking: true } ? 0.03490f : 0.05234f);

	internal override void Configure()
	{
		base.Configure();
		HoldType = WeaponHolds.Rifle;
		ClipMaxSize = 30;
		PrimaryDelay = 0.078f;
		PrimaryAutomatic = true;
		AttackDamageTags = ["bullet"];
		Ballistics = new() { Damage = 7, Range = 8192, Radius = 0 };
	}

	internal override void PosePickup( SkinnedModelRenderer renderer ) => renderer.SetBodyGroup( "weapon", 23 );

	protected override void OnEquipped()
	{
		DeployTime = _deployedBefore ? 0.4f : 1.3f;
		base.OnEquipped();
	}

	protected override void OnHolstered()
	{
		_deployedBefore = true;
		base.OnHolstered();
	}

	protected override void CreateViewModel()
	{
		base.CreateViewModel();
		if ( ViewModel?.GetComponent<SkinnedModelRenderer>() is not { } renderer ) return;
		renderer.SetBodyGroup( "arms", 1 );
		renderer.SetBodyGroup( "legs", 2 );
	}

	public override void Reload()
	{
		ReloadTime = Clip1 == 0 ? 2.6f : 1.85f;
		base.Reload();
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( !shot.NoEvents ) EjectShells( 1, false, "models/shells.mdl", bodyGroup: 2 );
	}
}
