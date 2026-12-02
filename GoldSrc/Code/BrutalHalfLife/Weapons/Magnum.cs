using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Hide]
public abstract class MagnumWeapon : PairedHandgun
{
	internal override string PairedPickupPath => "mount://bhl/entities/items/weapon_pythondual.prefab";
	internal override string ShotSound => IsProxy || Owner is { ThirdPerson: true } ? "weapons/357_shot1_w.wav" : "weapons/357_shot1.wav";
	internal override int PlayerMuzzleFlash => 31;

	internal override void Configure()
	{
		HoldType = WeaponHolds.Pistol;
		Handedness = WeaponHandedness.Right;
		ClipMaxSize = 6;
		PrimaryDelay = 0.4f;
		PrimaryAutomatic = false;
		ReloadTime = 2.3f;
		AttackDamageTags = ["bullet"];
		Ballistics = new() { Damage = 40, Range = 8192, Radius = 0 };
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !ComingFromPartner || !IsActive || NextPrimaryFire > 0 ) return;
		ComingFromPartner = false;
		PoseView();
	}

	protected bool ComingFromPartner { get; private set; }
	internal override void SwitchingFromPartner() => ComingFromPartner = true;

	protected override void OnHolstered()
	{
		ComingFromPartner = false;
		base.OnHolstered();
	}

	protected override void CreateViewModel()
	{
		base.CreateViewModel();
		PoseView();
	}

	void PoseView()
	{
		if ( ViewModel?.GetComponent<SkinnedModelRenderer>() is not { } renderer ) return;
		var showPair = IsPaired || ComingFromPartner;
		renderer.SetBodyGroup( "refs/leftgun", showPair ? 1 : 0 );
		renderer.SetBodyGroup( "chromes", showPair ? 1 : 0 );
	}

	public override bool CanReload() => NextPrimaryFire <= 0 && base.CanReload();

	public override void DryFire()
	{
		if ( AutoReload && CanReload() )
		{
			Reload();
			return;
		}

		PlaySample( "weapons/357_cock1.wav", 0.8f, attenuation: 0.8f );
		SetNextPrimaryFire( 0.15f );
	}

	protected override void OnReloadStarted()
	{
		base.OnReloadStarted();
		SetNextFire( ReloadDuration );
	}

	internal virtual float ReloadDuration => 2.3f;
}

[Title( ".357 Magnum" ), Category( "Brutal Half-Life" )]
[WeaponPickup( "357", "357", 250, WeaponBucket.Sidearm, 1, PickupModel = "w_weapon", SelectionBucket = 1, Weight = 15, Mount = "bhl" )]
public sealed class Magnum : MagnumWeapon
{
	[Sync( SyncFlags.FromHost )] public bool FirstDraw { get; internal set; }
	bool _hasDrawn;
	bool _traceNext = true;
	string _draw = "PYTHON_DEPLOY1";
	string _shot = "PYTHON_FIRE1";

	internal override Vector2 PelletSpread => Vector2.One * (Owner is { IsDucking: true } ? 0.02618f : 0.03490f);
	internal override string DeploySequence => _draw;
	internal override string ShotSequence => _shot;
	internal override string ReloadSequence => "PYTHON_RELOAD";
	internal override (string Name, float? Delay) IdleAnimation => Game.Random.Int( 1, 4 ) switch
	{
		1 => ("PYTHON_IDLE1", 70f / 30f),
		2 => ("PYTHON_IDLE2", 170f / 30f),
		3 => ("PYTHON_IDLE3", 2f),
		_ => ("PYTHON_IDLE4", 88f / 30f)
	};

	internal override void PosePickup( SkinnedModelRenderer renderer ) => renderer.SetBodyGroup( "weapon", 2 );

	protected override void OnEquipped()
	{
		if ( ComingFromPartner )
		{
			_draw = "PYTHON_DUALTOSINGLE";
			DeployTime = 19f / 67f;
		}
		else if ( FirstDraw && !_hasDrawn )
		{
			_draw = "PYTHON_FIRST_DEPLOY";
			DeployTime = 79f / 39f;
		}
		else
		{
			var variant = Game.Random.Int( 1, 2 );
			_draw = $"PYTHON_DEPLOY{variant}";
			DeployTime = variant == 1 ? 42f / 60f : 1f;
		}

		_hasDrawn = true;
		base.OnEquipped();
	}

	public override void PrimaryAttack()
	{
		_shot = $"PYTHON_FIRE{Game.Random.Int( 1, 3 )}";
		base.PrimaryAttack();
	}

	internal override void DrawShotTrail( Vector3 start, Vector3 end )
	{
		if ( _traceNext ) base.DrawShotTrail( start, end );
		_traceNext = !_traceNext;
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( !shot.NoEvents && !IsProxy && Owner is { ThirdPerson: false } )
			MeleeViewPunch.Apply( Scene.Camera, new Angles( -Game.Random.Float( 3, 4 ), Game.Random.Float( -0.7f, 0.7f ), 0 ) );
	}
}

[Title( "Dual .357 Magnums" ), Category( "Brutal Half-Life" )]
[WeaponPickup( "357", "357", 250, WeaponBucket.Sidearm, 4, ClassName = "pythondual", PickupModel = "w_weapon", SelectionBucket = 1, Weight = 20, Mount = "bhl" )]
public sealed class DualMagnums : MagnumWeapon
{
	[Sync( SyncFlags.FromHost )] public bool LongReload { get; private set; }
	bool _shotLeft;

	internal override bool IsPaired => true;
	internal override string PreferredWorldModel => "models/p_pythondual.mdl";
	internal override Vector2 PelletSpread => Vector2.One * (Owner is { IsDucking: true } ? 0.03490f : 0.04362f);
	internal override string DeploySequence => ComingFromPartner ? "PYTHON_SINGLETODUAL" : "PYTHONDUAL_DEPLOY";
	internal override string ShotSequence => _shotLeft ? "PYTHONDUAL_FIRE_LEFT" : "PYTHONDUAL_FIRE_RIGHT";
	internal override string ReloadSequence => LongReload ? "PYTHONDUAL_RELOAD2" : "PYTHONDUAL_RELOAD";
	internal override float ReloadDuration => LongReload ? 4.3f : 2.7f;
	internal override float IdleAfterReloadStart => LongReload ? 4.3f : 3f;
	internal override (string Name, float? Delay) IdleAnimation => ("PYTHONDUAL_IDLE", 5.667f);
	internal override void PosePickup( SkinnedModelRenderer renderer ) => renderer.SetBodyGroup( "weapon", 14 );

	internal override void Configure()
	{
		base.Configure();
		SecondaryClipSize = ClipMaxSize;
		PrimaryDelay = 0.2f;
	}

	public override void Reload()
	{
		if ( Networking.IsHost && CanReload() )
		{
			LongReload = Game.Random.Int( 0, 2 ) != 0;
			ReloadTime = ReloadDuration;
		}
		base.Reload();
	}

	protected override void OnEquipped()
	{
		DeployTime = ComingFromPartner ? 19f / 47f : 24f / 36f;
		base.OnEquipped();
	}

	public override void PrimaryAttack()
	{
		if ( !TrySpendPairedRound( out _shotLeft ) ) return;
		FirePairedShot( _shotLeft, 0.4f );
		if ( !IsProxy && Owner is { ThirdPerson: false } )
			MeleeViewPunch.Apply( Scene.Camera, new Angles( -Game.Random.Float( 3, 4 ), (_shotLeft ? 1 : -1) * Game.Random.Float( 0.7f, 1.4f ), 0 ) );
	}

	internal override void DrawShotTrail( Vector3 start, Vector3 end ) { }
}
