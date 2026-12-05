using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "MP40" ), Category( "Brutal Half-Life" )]
[WeaponPickup( "mp40", "9mm", 250, WeaponBucket.Primary, 4, PickupModel = "w_weapon", PreviewModel = "v_mp40", SelectionBucket = 2, Weight = 15, Mount = "bhl" )]
public sealed class Mp40 : BrutalFirearm
{
	bool _deployedBefore;

	internal override string DeploySequence => _deployedBefore ? "MP40_DEPLOY" : "MP40_FIRST_DEPLOY";
	internal override string WorldModelPath => "models/p_weapon.mdl";
	internal override string ShotSequence => Game.Random.Int( 1, 2 ) == 1 ? "MP40_FIRE1" : "MP40_FIRE2";
	internal override string ShotSound => "weapons/mp40_fire.wav";
	internal override string ReloadSequence => Clip1 == 0 ? "MP40_RELOAD_EMPTY" : "MP40_RELOAD";
	internal override float IdleAfterReloadStart => Clip1 == 0 ? 2f : 1.67f;
	internal override (string Name, float? Delay) IdleAnimation => (Game.Random.Int( 0, 1 ) == 0 ? "MP40_IDLE1" : "MP40_IDLE2", Game.Random.Float( 10, 15 ));
	internal override int PlayerMuzzleFlash => 40;
	internal override Vector2 PelletSpread => Vector2.One * (Owner is { IsDucking: true } ? 0.05234f : 0.03490f);

	internal override void Configure()
	{
		HoldType = WeaponHolds.Smg;
		ClipMaxSize = 32;
		PrimaryDelay = 0.1f;
		PrimaryAutomatic = true;
		AttackDamageTags = ["bullet"];
		Ballistics = new() { Damage = 5, Range = 8192, Radius = 0 };
	}

	internal override void PosePickup( SkinnedModelRenderer renderer ) => renderer.SetBodyGroup( "weapon", 21 );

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
		renderer.SetBodyGroup( "leg", 2 );
	}

	public override void Reload()
	{
		ReloadTime = Clip1 == 0 ? 2f : 1.2f;
		base.Reload();
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( !shot.NoEvents ) EjectShells( 1, false, "models/shells.mdl" );
	}
}
