using System.Runtime.CompilerServices;
using GoldSrc.HalfLife;
using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

[Title( "Branch" ), Category( "Cry of Fear" )]
[WeaponPickup( "branch", null, 0, WeaponBucket.Melee, 1, SelectionBucket = 2, Weight = 1, ModelDirectory = "models/weapons/branch", Mount = "cof" )]
public sealed class Branch : MeleeWeapon
{
	static readonly ConditionalWeakTable<PlayerController, object> DrawnPlayers = new();
	const float FirstDrawTime = 74f / 30;
	const float ShoveTime = 1;
	bool _firstDraw;

	internal override float StrikeDelay => 0.37f;
	internal override Angles StrikePunch => default;
	internal override bool SwingSoundAtImpact => false;
	internal override float ImpactPitch => Game.Random.Int( 90, 110 ) / 100f;
	internal override string WorldModelPath => "police/models/weapons/branch/p_branch.mdl";
	internal override string DeploySequence => _firstDraw ? "draw_first" : "draw";
	internal override (string Name, float? Delay) IdleAnimation => ("idle", null);
	internal override string ImpactSample( bool flesh ) => "weapons/branch/branch_hit.wav";

	internal override void Configure()
	{
		base.Configure();
		HoldType = WeaponHolds.Melee;
		PrimaryDelay = 35f / 38;
		SecondaryDelay = ShoveTime;
		Ballistics = new() { Damage = 10, Range = 40, Radius = 0 };
	}

	protected override void OnEquipped()
	{
		_firstDraw = Owner.IsValid() && MapState.SoloCampaign && !DrawnPlayers.TryGetValue( Owner, out _ );
		if ( _firstDraw ) DrawnPlayers.GetOrCreateValue( Owner );
		DeployTime = _firstDraw ? FirstDrawTime : 29f / 30;
		base.OnEquipped();
		if ( _firstDraw ) PlaySample( "weapons/branch/branch_first_get.wav" );
	}

	public override void PrimaryAttack() => BeginSwing( $"attack{Game.Random.Int( 1, 2 )}", Ballistics.Damage, PrimaryDelay );

	public override bool CanSecondaryAttack() => CanPrimaryAttack() && base.CanSecondaryAttack();

	public override void SecondaryAttack()
	{
		BeginSwing( "shove", 5, ShoveTime, 0.3f, 32, PlayShoveContact );
		SetNextFire( ShoveTime );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void PlayShoveContact( bool hit )
	{
		PlaySample( "weapons/mobile/punch_swing.wav" );
		if ( hit ) PlaySample( "weapons/mobile/punch_smack.wav" );
	}
}
