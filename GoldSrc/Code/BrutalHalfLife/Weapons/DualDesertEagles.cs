using System;
using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "Dual Desert Eagles" ), Category( "Brutal Half-Life" )]
[WeaponPickup( "desert_eagle", "357", 250, WeaponBucket.Sidearm, 5, ClassName = "eagledual", PickupModel = "w_weapon", SelectionBucket = 1, Weight = 9, Mount = "bhl" )]
public sealed class DualDesertEagles : EagleWeapon
{
	internal override bool IsPaired => true;

	bool _switchingFromSingle;
	string _shotSequence = "DUAL_FIRE_RIGHT";

	string EmptySuffix => (Clip1 <= 0, Clip2 <= 0) switch
	{
		(true, true) => "_BOTHEMPTY",
		(true, false) => "_RIGHTEMPTY",
		(false, true) => "_LEFTEMPTY",
		_ => ""
	};

	internal override string DeploySequence => _switchingFromSingle ? "SINGLE_TO_DUAL" : "DUAL_DEPLOY";
	internal override string ShotSequence => _shotSequence;
	internal override string ReloadSequence => Clip1 <= 1 ? "DUAL_RELOAD_BOTHEMPTY" : "DUAL_RELOAD";
	internal override float IdleAfterReloadStart => 3;
	internal override float DryFireDelay => 0.13f;
	internal override (string Name, float? Delay) IdleAnimation => ("DUAL_IDLE" + EmptySuffix, 5.667f);

	internal override bool UsesViewSequence( string name ) =>
		name.StartsWith( "DUAL_", StringComparison.Ordinal ) || name == "SINGLE_TO_DUAL";

	internal override void Configure()
	{
		base.Configure();
		SecondaryClipSize = ClipMaxSize;
		PrimaryDelay = 0.18f;
	}

	internal override void PosePickup( SkinnedModelRenderer renderer ) => renderer.SetBodyGroup( "weapon", 16 );
	internal override void SwitchingFromPartner() => _switchingFromSingle = true;

	protected override void OnEquipped()
	{
		DeployTime = _switchingFromSingle ? 61f / 70f : 1f;
		base.OnEquipped();
	}

	protected override void OnHolstered()
	{
		_switchingFromSingle = false;
		base.OnHolstered();
	}

	protected override void CreateViewModel()
	{
		base.CreateViewModel();
		ViewModel?.GetComponent<SkinnedModelRenderer>()?.SetBodyGroup( "leftgun", 1 );
	}

	protected override void OnReloadStarted()
	{
		base.OnReloadStarted();
		SetNextFire( 2.1f );
	}

	public override void PrimaryAttack()
	{
		var rightEmpty = Clip1 <= 0;
		var leftEmpty = Clip2 <= 0;
		if ( !TrySpendPairedRound( out var left ) ) return;

		var otherEmpty = left ? rightEmpty : leftEmpty;
		var last = IsHeld && (left ? Clip2 : Clip1) == 0;
		var hand = left ? "LEFT" : "RIGHT";
		var suffix = otherEmpty ? (left ? "_RIGHTEMPTY" : "_LEFTEMPTY") : "";
		_shotSequence = $"DUAL_FIRE{(last ? "_LAST" : "")}_{hand}{suffix}";

		FirePairedShot( left, 0.3f );
		EjectCase( left );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void EjectCase( bool left ) =>
		EjectShells( 1, false, "models/shells.mdl", localOffset: new Vector3( 20, left ? 4 : -4, -12 ) );
}
