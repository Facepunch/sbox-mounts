using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "USAS-12" ), Category( "Brutal Half-Life" )]
[WeaponPickup( "m4a1", "buckshot", 250, WeaponBucket.ShotgunOrPrecision, 3, ClassName = "usas12", PickupModel = "w_weapon", SelectionBucket = 5, Weight = 30, Mount = "bhl" )]
public sealed class Usas12 : BrutalFirearm
{
	bool _deployedBefore;
	bool _doubleShot;
	int _pelletIndex;

	internal override string WorldModelPath => "models/p_weapon.mdl";
	internal override string DeploySequence => _deployedBefore ? "USAS12_DEPLOY" : "USAS12_FIRST_DEPLOY";
	internal override string ShotSequence
	{
		get
		{
			var action = _doubleShot ? "SCDRY" : "SHOOT";
			var variant = Game.Random.Int( 1, 2 );
			return $"USAS12_{action}{variant}{(Clip1 == 0 ? "_LAST" : "")}";
		}
	}
	internal override float? IdleAfterShot => _doubleShot ? (Clip1 == 0 ? 1.5f : 6) : (Clip1 == 0 ? 0.75f : 5);
	internal override (string Name, float? Delay) IdleAnimation => ("USAS12_IDLE", null);
	internal override string ReloadSequence => Clip1 == 0 ? "USAS_RELOAD_EMPTY" : "USAS_RELOAD";
	internal override float IdleAfterReloadStart => Clip1 == 0 ? 2.7f : 2.2f;
	internal override int PlayerMuzzleFlash => 41;
	internal override Vector2 PelletSpread => Vector2.One * (_doubleShot ? 0.13053f : Owner is { IsDucking: true } ? 0.06976f : 0.08716f);

	internal override void Configure()
	{
		HoldType = WeaponHolds.Shotgun;
		ClipMaxSize = 20;
		PrimaryDelay = 0.15f;
		PrimaryAutomatic = true;
		SecondaryDelay = 0.25f;
		ReloadTime = 0.7f;
		AttackDamageTags = ["bullet"];
		Ballistics = new() { Damage = 6, Range = 2048, Radius = 0 };
	}

	internal override void PosePickup( SkinnedModelRenderer renderer ) => renderer.SetBodyGroup( "weapon", 31 );
	internal override bool UsesViewSequence( string name ) => name.Contains( "USAS", System.StringComparison.OrdinalIgnoreCase );
	internal override void DrawShotTrail( Vector3 start, Vector3 end ) { }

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
		renderer.SetBodyGroup( "weapon", 2 );
		renderer.SetBodyGroup( "arms", 1 );
		renderer.SetBodyGroup( "legs", 2 );
	}

	internal override Vector2 SamplePelletOffset()
	{
		var offset = base.SamplePelletOffset();
		if ( ++_pelletIndex != Ballistics.Pellets ) return offset;
		var tightSpread = !_doubleShot && Owner is { IsDucking: true } ? 0.03490f : 0.05234f;
		return offset * (tightSpread / PelletSpread.x);
	}

	public override bool HasSecondaryAmmo() => !IsHeld || Clip1 > 0;
	public override bool CanReload() => NextPrimaryFire <= 0 && base.CanReload();

	protected override void OnReloadStarted()
	{
		base.OnReloadStarted();
		SetNextFire( Clip1 == 0 ? 2.25f : 1.85f );
	}

	public override void DryFire()
	{
		if ( IsReloading ) return;
		if ( CanReload() )
		{
			Reload();
			return;
		}
		PlaySample( "weapons/usas_dryfire.wav" );
		SetNextPrimaryFire( 0.45f );
	}

	public override void PrimaryAttack() => FireShells( false );
	public override void SecondaryAttack() => FireShells( !IsHeld || Clip1 >= 2 );

	void FireShells( bool both )
	{
		if ( !both && Owner.IsValid() && WaterBody.Find( Scene, Owner.EyePosition ).IsValid() && Game.Random.Int( 0, 99 ) < 20 )
		{
			PlaySample( "weapons/usas_dryfire.wav" );
			SetNextPrimaryFire( 0.45f );
			return;
		}
		if ( both && IsHeld && (Clip1 < 2 || !TakePrimaryAmmo()) ) return;

		_doubleShot = both;
		_pelletIndex = 0;
		Ballistics = Ballistics with { Pellets = both ? 10 : 5 };
		base.PrimaryAttack();
		SetNextFire( both ? SecondaryDelay : PrimaryDelay );
		ReportShot( both );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void ReportShot( bool both )
	{
		var firstPerson = !IsProxy && Owner is { ThirdPerson: false };
		PlaySample( both
			? (firstPerson ? "weapons/dbarrel1.wav" : "weapons/dbarrel1_w.wav")
			: (firstPerson ? "weapons/usas_fire.wav" : "weapons/sbarrel1_w.wav") );

		if ( Owner is { IsProxy: false, IsDucking: false } player && player.Body.IsValid() )
		{
			var view = player.EyeTransform.Rotation;
			var kick = !both ? 50 : player.IsOnGround ? 230 : 80;
			player.Body.Velocity += view.Right - view.Forward * kick;
		}

		EjectShells( both ? 2 : 1, true, "models/shells.mdl", bodyGroup: 1 );
	}
}
