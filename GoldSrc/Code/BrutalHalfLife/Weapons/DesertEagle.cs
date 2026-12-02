using System;
using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "Desert Eagle" ), Category( "Brutal Half-Life" )]
[WeaponPickup( "desert_eagle", "357", 250, WeaponBucket.Sidearm, 2, ClassName = "eagle", PickupModel = "w_weapon", SelectionBucket = 1, Weight = 15, Mount = "bhl" )]
public sealed class DesertEagle : EagleWeapon
{
	bool _deployedBefore;
	string _switchSequence;

	string EmptySuffix => Clip1 == 0 ? "_EMPTY" : "";
	internal override string DeploySequence => _switchSequence ??
		((_deployedBefore ? "SINGLE_DEPLOY" : "SINGLE_FIRST_DEPLOY") + EmptySuffix);
	internal override string ReloadSequence => "SINGLE_RELOAD" + EmptySuffix;
	internal override float IdleAfterReloadStart => 4;
	internal override float DryFireDelay => 0.15f;
	internal override string ShotSequence => Clip1 == 0 ? "SINGLE_FIRE_LAST" : "SINGLE_FIRE";
	internal override (string Name, float? Delay) IdleAnimation =>
		(Clip1 == 0 ? "SINGLE_IDLE_EMPTY" : $"SINGLE_IDLE{Game.Random.Int( 1, 5 )}", Game.Random.Float( 10, 15 ));

	internal override bool UsesViewSequence( string name ) =>
		name.StartsWith( "SINGLE_IDLE", StringComparison.Ordinal ) ||
		name.StartsWith( "SINGLE_FIRE", StringComparison.Ordinal ) ||
		name.StartsWith( "SINGLE_RELOAD", StringComparison.Ordinal ) ||
		name.StartsWith( "SINGLE_DEPLOY", StringComparison.Ordinal ) ||
		name.StartsWith( "SINGLE_FIRST_DEPLOY", StringComparison.Ordinal ) ||
		name == "DUAL_TO_SINGLE";

	internal override void PosePickup( SkinnedModelRenderer renderer ) => renderer.SetBodyGroup( "weapon", 15 );

	internal override void SwitchingFromPartner() => _switchSequence = "DUAL_TO_SINGLE";

	protected override void OnEquipped()
	{
		DeployTime = _switchSequence is not null ? 1f : _deployedBefore ? 0.78f : 2.75f;
		base.OnEquipped();
	}

	protected override void OnHolstered()
	{
		_switchSequence = null;
		_deployedBefore = true;
		base.OnHolstered();
	}

	protected override void CreateViewModel()
	{
		base.CreateViewModel();
		if ( ViewModel?.GetComponent<SkinnedModelRenderer>() is not { } renderer ) return;
		renderer.SetBodyGroup( "arms", 1 );
		renderer.SetBodyGroup( "leg", 2 );
		renderer.SetBodyGroup( "leftgun", _switchSequence is null ? 0 : 1 );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( _switchSequence is null || NextPrimaryFire > 0 || !IsActive ) return;
		_switchSequence = null;
		ViewModel?.GetComponent<SkinnedModelRenderer>()?.SetBodyGroup( "leftgun", 0 );
	}

	protected override void OnReloadStarted()
	{
		base.OnReloadStarted();
		SetNextFire( 1.7f );
	}

	internal override void PlayDryFireAnimation() =>
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( "SINGLE_FIRE_EMPTY" );

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( !shot.NoEvents ) EjectShells( 1, false, "models/shells.mdl" );
	}
}
