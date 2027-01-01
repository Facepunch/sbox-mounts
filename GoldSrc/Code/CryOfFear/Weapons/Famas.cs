using GoldSrc.HalfLife;
using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

[Title( "FAMAS G2" ), Category( "Cry of Fear" )]
[WeaponPickup( "famas", "famas", 150, WeaponBucket.Primary, 2, SelectionBucket = 4, Weight = 5, ModelDirectory = "models/weapons/famas", Mount = "cof" )]
public sealed class Famas : AutomaticWeapon
{
	const string FirstDrawSound = "subtitles/french4.wav";

	[Property, Hide] public int PickupRounds { get; set; } = 30;

	internal override int FreshPickupRounds => PickupRounds;
	internal override float FirstDrawTime => 154f / 30;
	internal override float TacticalReloadTime => 2.5f;
	internal override float EmptyReloadTime => 3.6f;
	internal override float RecoilPerRound => 0.15f;
	internal override float AccuracyRecoveryDelay => 0.25f;
	internal override float DryFireDelay => 0.5f;
	internal override bool HasGunMelee => false;
	protected override bool HasRifleStock => true;
	internal override string CasingModel => "models/556shell.mdl";
	internal override string WorldModelPath => "models/weapons/famas/w_famas.mdl";
	internal override string ShotSound => "weapons_new/famas/famas_shoot.wav";
	internal override string DeploySequence => IsFirstDraw ? "draw_first" : "draw";
	internal override string ShotSequence => Zoomed ? "is_shoot" : "shoot1";
	internal override string EmptySequence => Zoomed ? "is_shoot_noshot" : "shoot_nah";
	internal override string ReloadSequence => ReloadingFromEmpty ? "reload_empty" : "reload";
	internal override string RaiseSightsSequence => "is_to";
	internal override string LowerSightsSequence => "is_from";
	internal override (string Name, float? Delay) IdleAnimation => (Zoomed ? "is_idle" : "idle", null);

	internal override void Configure()
	{
		base.Configure();
		HoldType = WeaponHolds.Pistol;
		Handedness = WeaponHandedness.Right;
		PrimaryDelay = 0.06f;
		ClipMaxSize = 30;
		Ballistics = new() { Damage = 15, Range = 8192, Radius = 0 };
	}

	internal override void PlayShotSound() => PlaySample( ShotSound );

	protected override void OnEquipped()
	{
		base.OnEquipped();
		if ( !IsFirstDraw || IsProxy ) return;
		PlaySample( FirstDrawSound );
		Scene.GetSystem<MessageDisplay>()?.Show( new TitleMessage
		{
			Text = "Ugh... Argh... French...",
			Position = new Vector2( -1, 0.82f ),
			Color = Color.White,
			HoldTime = 3
		} );
	}

	internal void ApplyMapAmmo( int rounds )
	{
		if ( rounds == -2 )
		{
			Clip1 = 0;
			StartingAmmo = ClipMaxSize;
		}
		else if ( rounds > 0 )
		{
			PickupRounds = rounds;
			if ( rounds < ClipMaxSize ) Clip1 = rounds;
		}
	}
}
