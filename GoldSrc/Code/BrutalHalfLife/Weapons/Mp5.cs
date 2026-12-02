using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "MP5" ), Category( "Brutal Half-Life" )]
[WeaponPickup( "9mmar", "9mm", 250, WeaponBucket.Primary, 0, PickupModel = "w_weapon", SelectionBucket = 2, Weight = 15, Mount = "bhl" )]
public sealed class Mp5 : BrutalGrenadeRifle
{
	bool _deployedBefore;

	internal override string WorldModelPath => "models/p_weapon.mdl";
	internal override string DeploySequence => _deployedBefore ? "MP5_DEPLOY" : "MP5_FIRST_DEPLOY";
	internal override string LaunchSequence => "MP5_LAUNCH";
	internal override string ShotSequence => Game.Random.Int( 0, 1 ) == 0 ? "MP5_FIRE1" : "MP5_FIRE2";
	internal override string ShotSound => IsProxy || Owner is { ThirdPerson: true } ? "weapons/hks1_w.wav" : "weapons/hks1.wav";
	internal override string ReloadSequence => Clip1 == 0 ? "MP5_RELOAD_EMPTY" : "MP5_RELOAD";
	internal override float IdleAfterReloadStart => 4;
	internal override (string Name, float? Delay) IdleAnimation =>
		(Game.Random.Int( 0, 1 ) == 0 ? "MP5_IDLE1" : "MP5_IDLE2", null);
	internal override int PlayerMuzzleFlash => 11;
	internal override Vector2 PelletSpread => Vector2.One * (Owner is { IsDucking: true } ? 0.04362f : 0.05234f);

	internal override void Configure()
	{
		base.Configure();
		HoldType = WeaponHolds.Smg;
		ClipMaxSize = 30;
		PrimaryDelay = 0.078f;
		PrimaryAutomatic = true;
		ReloadTime = 0.6f;
		AttackDamageTags = ["bullet"];
		Ballistics = new() { Damage = 5, Range = 8192, Radius = 0 };
	}

	internal override void PosePickup( SkinnedModelRenderer renderer ) => renderer.SetBodyGroup( "weapon", 0 );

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
		renderer.SetBodyGroup( "leg", 1 );
	}

	protected override void OnReloadStarted()
	{
		base.OnReloadStarted();
		SetNextFire( Clip1 == 0 ? 1.8f : 1.4f );
	}

	public override void PrimaryAttack()
	{
		if ( IsSubmerged )
		{
			PlaySample( "weapons/357_cock1.wav", 0.8f );
			SetNextPrimaryFire( 0.15f );
			return;
		}

		base.PrimaryAttack();
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( !shot.NoEvents ) EjectShells( 1, false, "models/shells.mdl" );
	}
}
