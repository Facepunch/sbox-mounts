using GoldSrc.HalfLife;

namespace GoldSrc.OpposingForce;

[Title( "Desert Eagle" ), Category( "Opposing Force" )]
[WeaponPickup( "desert_eagle", "357", 36, WeaponBucket.Sidearm, 2, ClassName = "eagle", Mount = "opfor", AmmoMount = "hl1", SelectionBucket = 1, Weight = 15 )]
public sealed class DesertEagle : BulletWeapon
{
	private const float ToggleDelay = 0.5f;
	private TimeUntil _nextToggle, _spotSuppressed;
	private SpriteRenderer _dot;

	[Property, Sync( SyncFlags.FromHost )] public bool LaserEnabled { get; private set; }
	internal Vector3? SpotPosition { get; private set; }
	internal float ShotDelay => LaserEnabled ? 0.5f : 0.22f;

	internal override int PlayerMuzzleFlash => 31;
	internal override Vector2 PelletSpread => Vector2.One * (LaserEnabled ? 0.001f : 0.1f);
	internal override string ShotSequence => Clip1 == 0 ? "shoot_empty" : "shoot";
	internal override string ShotSound => "weapons/desert_eagle_fire.wav";
	internal override string ReloadSequence => Clip1 == 0 ? "reload" : "reload_noshot";
	internal override float IdleAfterReloadStart => Game.Random.Float( 10, 15 );

	internal override (string Name, float? Delay) IdleAnimation
	{
		get
		{
			var choice = Game.Random.Float();
			if ( Clip1 > 0 ) return choice <= 0.5f ? ("idle4", 2.5f) : ("idle5", 2);
			return choice <= 0.3f ? ("idle1", 2.5f) : choice <= 0.6f ? ("idle3", 49f / 30) : ("idle2", 2.5f);
		}
	}

	internal override void Configure()
	{
		HoldType = WeaponHolds.Pistol;
		PrimaryAutomatic = true;
		ClipMaxSize = 7;
		PrimaryDelay = 0.22f;
		SecondaryDelay = ToggleDelay;
		ReloadTime = 1.5f;
		AttackDamageTags = ["bullet"];
		Ballistics = new() { Damage = 34, Range = 8192, Radius = 0 };
	}

	public override void PrimaryAttack()
	{
		if ( Owner.IsValid() && WaterBody.Find( Scene, Owner.EyePosition ).IsValid() )
		{
			PlaySample( "weapons/357_cock1.wav", 0.8f );
			SetNextPrimaryFire( 0.15f );
			return;
		}
		base.PrimaryAttack();
		SetNextFire( ShotDelay );
	}

	public override void DryFire()
	{
		if ( AutoReload && CanReload() ) Reload();
		else
		{
			PlaySample( "weapons/357_cock1.wav", 0.8f );
			SetNextPrimaryFire( 0.2f );
		}
	}

	public override void SecondaryAttack() => ToggleLaser();

	[Rpc.Host( NetFlags.OwnerOnly )]
	private void ToggleLaser()
	{
		if ( !IsActive || IsReloading || _nextToggle > 0 ) return;
		LaserEnabled = !LaserEnabled;
		_nextToggle = ToggleDelay;
		ContentMount?.NpcAudio.Emit( LaserEnabled ? "weapons/desert_eagle_sight.wav" : "weapons/desert_eagle_sight2.wav", WorldPosition );
	}

	protected override void OnReloadStarted()
	{
		base.OnReloadStarted();
		if ( LaserEnabled ) _spotSuppressed = 1.6f;
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( shot.NoEvents ) return;
		if ( LaserEnabled ) _spotSuppressed = 0.6f;
		EjectShells( 1, false );
		if ( !IsProxy && Owner is { ThirdPerson: false } )
			MeleeViewPunch.Apply( Scene.Camera, new Angles( -4, 0, 0 ) );
	}

	internal override void DrawShotTrail( Vector3 start, Vector3 end ) { }

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !IsActive || !Owner.IsValid() || !LaserEnabled || IsReloading || _spotSuppressed > 0 )
		{
			HideSpot();
			return;
		}

		var sight = Owner.EyeTransform.ForwardRay;
		var hit = TraceLineOfFire( sight, 8192, 0 ).Run();
		SpotPosition = hit.EndPosition;
		if ( Application.IsDedicatedServer ) return;
		if ( !_dot.IsValid() )
		{
			_dot = LaserSpot.Create( GameObject, ContentMount, "Desert Eagle laser spot" );
			if ( _dot.IsValid() ) _dot.Size *= 0.5f;
		}
		if ( !_dot.IsValid() ) return;
		_dot.Enabled = hit.Hit;
		_dot.WorldPosition = hit.EndPosition - sight.Forward * 0.5f;
	}

	protected override void OnHolstered()
	{
		_spotSuppressed = 0;
		HideSpot();
		base.OnHolstered();
	}

	private void HideSpot()
	{
		SpotPosition = null;
		if ( _dot.IsValid() ) _dot.Enabled = false;
	}
}
