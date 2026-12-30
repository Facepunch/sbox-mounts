using GoldSrc.HalfLife;

namespace GoldSrc.CryOfFear;

[Title( "M16 Assault Rifle" ), Category( "Cry of Fear" )]
[WeaponPickup( "m16", "m16", 200, WeaponBucket.Primary, 3, SelectionBucket = 4, Weight = 5, ModelDirectory = "models/weapons/m16", Mount = "cof" )]
public sealed class M16 : MagazineWeapon
{
	protected override bool HasRifleStock => true;

	const float BurstInterval = 0.05f;
	const float SelectorTime = 19f / 30;
	TimeUntil _nextSelection;

	[Sync( SyncFlags.FromHost )] public bool BurstMode { get; private set; } = true;

	string ModeSuffix => BurstMode ? "burst" : "single";
	internal override float TacticalReloadTime => 3;
	internal override float EmptyReloadTime => 4;
	internal override float RecoilPerRound => 0.75f;
	internal override float AccuracyRecoveryDelay => 0.35f;
	internal override float DryFireDelay => 0.8f;
	internal override string CasingModel => "models/556shell.mdl";
	internal override string EmptySequence => Zoomed ? "iron_shoot_noshot" : $"shoot_noshot_{ModeSuffix}";
	internal override string WorldModelPath => "police/models/weapons/m16/p_m16.mdl";
	internal override string ShotSound => "weapons_new/m16/m16_fire.wav";
	internal override string DeploySequence => $"draw_{ModeSuffix}";
	internal override string ShotSequence => Zoomed ? "iron_shoot" : $"shoot_{ModeSuffix}";
	internal override string ReloadSequence => $"reload_{(ReloadingFromEmpty ? "empty_" : "")}{ModeSuffix}";
	internal override float? IdleAfterShot => 0.66f;
	internal override (string Name, float? Delay) IdleAnimation => (Zoomed ? "iron_idle" : $"idle_{ModeSuffix}", null);

	internal override void Configure()
	{
		base.Configure();
		HoldType = WeaponHolds.Rifle;
		Handedness = WeaponHandedness.Both;
		ClipMaxSize = 20;
		PrimaryDelay = 0.75f;
		Ballistics = new() { Damage = 16, Range = 8192, Radius = 0 };
	}

	protected override bool WantsReload() => !Input.Down( "use" ) && base.WantsReload();

	protected override bool ButtStrikeAllowed => _nextSelection <= 0;
	protected override bool WantsButtStrike() => !Input.Pressed( "reload" ) && base.WantsButtStrike();

	protected override void Think()
	{
		base.Think();
		if ( !Input.Down( "use" ) || NextPrimaryFire > 0 || NextSecondaryFire > 0 ) return;
		if ( Input.Pressed( "reload" ) ) ChangeMode();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void ChangeMode()
	{
		if ( !IsActive || !Owner.IsValid() || IsReloading || _nextSelection > 0 || ButtStrikeOnCooldown ) return;
		_nextSelection = SelectorTime;
		BurstMode = !BurstMode;
		PlaySelector( BurstMode );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlaySelector( bool burst )
	{
		if ( IsProxy ) return;
		var sequence = Zoomed
			? (burst ? "iron_singletoburst" : "iron_bursttosingle")
			: (burst ? "single_to_burst" : "burst_to_single");
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( sequence, idleAfter: SelectorTime );
		SetNextFire( SelectorTime );
	}

	public override void PrimaryAttack()
	{
		if ( StartBurst( BurstMode ? 3 : 1, BurstInterval ) )
			SetNextFire( BurstMode ? PrimaryDelay : 0.1f );
	}
}
