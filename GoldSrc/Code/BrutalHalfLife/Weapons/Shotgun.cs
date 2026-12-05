using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Title( "Shotgun" ), Category( "Brutal Half-Life" )]
[WeaponPickup( "shotgun", "buckshot", 250, WeaponBucket.ShotgunOrPrecision, 1, PickupModel = "w_weapon", SelectionBucket = 2, Weight = 15, Mount = "bhl" )]
public sealed class Shotgun : BrutalFirearm
{
	bool _deployedBefore;
	bool _doubleShot;
	int _pelletIndex;
	bool _reloadFromEmpty;
	TimeUntil? _firstInsertAt;
	TimeUntil? _ejectAt;
	int _spentShells;

	internal override string WorldModelPath => "models/p_weapon.mdl";
	internal override string DeploySequence => _deployedBefore ? $"SHOTGUN_DEPLOY{Game.Random.Int( 1, 3 )}" : "SHOTGUN_FIRST_DEPLOY";
	internal override string ReloadSequence => "SHOTGUN_RELOADSTART";
	internal override (string Name, float? Delay) IdleAnimation => ( $"SHOTGUN_IDLE{Game.Random.Int( 1, 3 )}", null );
	internal override string ShotSequence => (_doubleShot, Clip1 == 0) switch
	{
		(true, true) => "SHOTGUN_FIREDOUBLE_LAST",
		(false, true) => "SHOTGUN_FIRE_LAST",
		(true, false) => $"SHOTGUN_FIREDOUBLE{Game.Random.Int( 1, 3 )}",
		_ => $"SHOTGUN_FIRE{Game.Random.Int( 1, 3 )}"
	};
	internal override float? IdleAfterShot => _doubleShot ? (Clip1 == 0 ? 1.5f : 6) : (Clip1 == 0 ? 0.75f : 5);
	internal override int PlayerMuzzleFlash => 41;
	internal override Vector2 PelletSpread => Vector2.One * (_doubleShot ? 0.13053f : Owner is { IsDucking: true } ? 0.06976f : 0.08716f);
	internal override int FreshPickupRounds => 12;

	internal override void Configure()
	{
		HoldType = WeaponHolds.Shotgun;
		ClipMaxSize = 8;
		PrimaryDelay = 0.55f;
		SecondaryDelay = 0.75f;
		SecondaryAutomatic = true;
		IncrementalReloading = true;
		ReloadStartTime = 0.55f;
		ReloadTime = 0.25f;
		AttackDamageTags = ["bullet"];
		Ballistics = new() { Damage = 6, Range = 2048, Radius = 0 };
	}

	internal override void PosePickup( SkinnedModelRenderer renderer ) => renderer.SetBodyGroup( "weapon", 11 );

	protected override void OnEquipped()
	{
		DeployTime = _deployedBefore ? 0.4f : 1.3f;
		base.OnEquipped();
	}

	protected override void OnHolstered()
	{
		_deployedBefore = true;
		_firstInsertAt = _ejectAt = null;
		_spentShells = 0;
		base.OnHolstered();
	}

	protected override void CreateViewModel()
	{
		base.CreateViewModel();
		if ( ViewModel?.GetComponent<SkinnedModelRenderer>() is not { } renderer ) return;
		renderer.SetBodyGroup( "arms", 1 );
		renderer.SetBodyGroup( "leg", 1 );
	}

	internal override void DrawShotTrail( Vector3 start, Vector3 end ) { }

	internal override Vector2 SamplePelletOffset()
	{
		var offset = base.SamplePelletOffset();
		// The original fires a tighter final pellet in both volleys.
		if ( ++_pelletIndex != Ballistics.Pellets ) return offset;
		return offset * (!_doubleShot && Owner is { IsDucking: true } ? 0.25f : 0.4f);
	}

	public override bool HasSecondaryAmmo() => !IsHeld || Clip1 > 0;
	public override bool CanReload() => NextPrimaryFire <= 0 && base.CanReload();

	public override void DryFire()
	{
		if ( CanReload() ) Reload();
		else PlaySample( "weapons/357_cock1.wav", 0.8f );
		SetNextFire( 0.25f );
	}

	public override void PrimaryAttack() => FireShells( false );
	public override void SecondaryAttack() => FireShells( !IsHeld || Clip1 >= 2 );

	void FireShells( bool both )
	{
		if ( Owner.IsValid() && WaterBody.Find( Scene, Owner.EyePosition ).IsValid() )
		{
			PlaySample( "weapons/357_cock1.wav", 0.8f );
			SetNextFire( 0.25f );
			return;
		}
		if ( both && IsHeld && (Clip1 < 2 || !TakePrimaryAmmo()) ) return;

		_doubleShot = both;
		_pelletIndex = 0;
		Ballistics = Ballistics with { Pellets = both ? 12 : 7 };
		base.PrimaryAttack();
		SetNextFire( both ? SecondaryDelay : PrimaryDelay );
		ReportShot( both, Clip1 == 0 );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void ReportShot( bool both, bool empty )
	{
		var firstPerson = !IsProxy && Owner is { ThirdPerson: false };
		var sample = both ? "dbarrel1" : "sbarrel1";
		PlaySample( firstPerson ? $"weapons/{sample}.wav" : $"weapons/{sample}_w.wav" );

		if ( Owner is { IsProxy: false, IsDucking: false } player && player.Body.IsValid() )
			player.Body.Velocity -= player.EyeTransform.Rotation.Forward * (both ? 80 : 50);

		_spentShells = both ? 2 : 1;
		_ejectAt = empty ? null : both ? 0.57f : 0.34f;
	}

	protected override void OnReloadStarted()
	{
		_reloadFromEmpty = Clip1 == 0;
		_firstInsertAt = 0.3f;
		base.OnReloadStarted();
		SetNextFire( 0.3f );
	}

	protected override void OnReloadInserted()
	{
		base.OnReloadInserted();
		if ( Clip1 < ClipMaxSize && Ammo1 > 0 ) PlayInsert();
	}

	void PlayInsert() => ViewModel?.GetComponent<StudioWeaponView>()?.Play( $"SHOTGUN_RELOADINSERT{Game.Random.Int( 1, 3 )}" );

	protected override void OnReloadCancelled()
	{
		_firstInsertAt = null;
		base.OnReloadCancelled();
	}

	protected override void OnReloadFinished()
	{
		base.OnReloadFinished();
		_firstInsertAt = null;
		if ( !IsActive || Clip1 == 0 || (Clip1 < ClipMaxSize && Ammo1 > 0) ) return;
		ViewModel?.GetComponent<StudioWeaponView>()?.Play(
			_reloadFromEmpty ? "SHOTGUN_RELOADENDPUMP" : "SHOTGUN_RELOADENDNOPUMP", idleAfter: 1.5f );
		if ( _reloadFromEmpty && _spentShells > 0 ) _ejectAt = 0.57f;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( _firstInsertAt is { } insert && insert <= 0 )
		{
			_firstInsertAt = null;
			if ( IsReloading ) PlayInsert();
		}

		if ( _ejectAt is not { } eject || eject > 0 ) return;
		_ejectAt = null;
		if ( IsActive )
		{
			if ( IsProxy || Owner is { ThirdPerson: true } ) PlaySample( "weapons/scock1.wav" );
			EjectShells( _spentShells, true, "models/shells.mdl", bodyGroup: 1 );
		}
		_spentShells = 0;
	}
}
