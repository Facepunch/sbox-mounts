using System;
using Sandbox.Npcs;

namespace Source1.Tf2;

/// <summary>
/// The Demoman's Grenade Launcher, from tf_weapon_grenadelauncher: 4 pipes loaded one at a time, 16 spare, one every
/// 0.6s. Pipes leave at 1200 units a second (plus 200 up) and burst on an enemy they hit before touching the world;
/// after that they roll and go off 2 seconds after launch.
/// </summary>
[Title( "Grenade Launcher" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2GrenadeLauncher : ProjectileWeapon
{
	internal static readonly Tf2WeaponProfile Profile = Tf2WeaponProfile.For( "tf_weapon_grenadelauncher" );
	bool _reserveGiven;

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
		TeamWeapons.Pair<Tf2GrenadeLauncher>( 0, "grenadelauncher", "Grenade Launcher", "models/weapons/w_models/w_grenadelauncher.mdl",
			"models/weapons/v_models/v_grenadelauncher_demo.mdl", w =>
			{
				w.DisplayName = "Grenade Launcher";
				w.HoldType = "rpg";
				w.PrimaryAmmoType = Tf2Gun.Ammo( "tf_weapon_grenadelauncher" );
				w.ClipMaxSize = 4;
				w.ReloadTime = 0.6f;
				w.PrimaryDelay = 0.6f;
				w.ProjectileDamage = 100;
				w.ExplosionRadius = Tf2Pipe.Radius;
				w.UsableByNpcs = false;
			}, v => { v.ReplaceHands = false; v.FieldOfView = 54; } );

	public override void DrawCrosshair( Painter painter, Vector2 center ) => Tf2Hud.Crosshair( this, painter, center, Scene.Camera.ScreenRect.Height );

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		base.OnAdded( inventory );
		if ( Sounds.Sound( "Weapon_GrenadeLauncher.Single", "tf2", false ) is { } sound ) AttackSound = sound;
		if ( _reserveGiven || WasDropped || PrimaryAmmoType is null ) return;
		_reserveGiven = true;
		inventory.GiveAmmo( PrimaryAmmoType, 16 );
	}

	protected override (Vector3 Origin, Vector3 Velocity) LaunchTransform( Vector3 eye, Vector3 forward, Vector3 inherited, ThrowStyle style ) =>
		Tf2Pipe.Launch( Scene, AimIgnoreRoot, eye, forward, 1200 );

	protected override Projectile SpawnProjectile( GameObject attacker, Vector3 origin, Vector3 velocity, float damage, float radius ) =>
		Tf2Pipe.Spawn( this, attacker, origin, velocity, damage, sticky: false, Tf2Damage.RollCrit( attacker, Profile ) );
}

/// <summary>
/// The Demoman's Stickybomb Launcher, from tf_weapon_pipebomblauncher. Holding fire charges the shot from 900 to 2400 units a
/// second over 4 seconds. Stickybombs stick to the world, arm after 0.8 seconds, and go off together on the secondary
/// attack; up to 8 can be out, and a ninth sets off the oldest.
/// </summary>
[Title( "Stickybomb Launcher" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2StickybombLauncher : ProjectileWeapon
{
	internal static readonly Tf2WeaponProfile Profile = Tf2WeaponProfile.For( "tf_weapon_stickybomblauncher" );
	public const int MaxStickies = 8;
	const float MinSpeed = 900, MaxSpeed = 2400, MaxCharge = 4;
	bool _reserveGiven;
	bool _charging;
	TimeSince _chargeStarted;
	float _launchSpeed = MinSpeed;
	SoundHandle _chargeSound;
	TimeUntil _denyAgain;
	/// <summary>This launcher's stickybombs, oldest first. Kept on the host.</summary>
	readonly List<Tf2Pipe> _stickies = new();
	[Sync( SyncFlags.FromHost )] public int StickyCount { get; set; }

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
		TeamWeapons.Pair<Tf2StickybombLauncher>( 1, "pipebomblauncher", "Stickybomb Launcher", "models/weapons/w_models/w_stickybomb_launcher.mdl",
			"models/weapons/v_models/v_stickybomb_launcher_demo.mdl", w =>
			{
				w.DisplayName = "Stickybomb Launcher";
				w.HoldType = "rpg";
				w.PrimaryAmmoType = Tf2Gun.Ammo( "tf_weapon_pipebomblauncher" );
				w.ClipMaxSize = 8;
				w.ReloadTime = 0.67f;
				w.PrimaryDelay = 0.6f;
				w.ProjectileDamage = 120;
				w.ExplosionRadius = Tf2Pipe.Radius;
				w.UsableByNpcs = false;
			}, v => { v.ReplaceHands = false; v.FieldOfView = 54; } );

	/// <summary>How far the current shot has charged, 0 to 1.</summary>
	public float Charge => _charging ? Math.Clamp( _chargeStarted / MaxCharge, 0, 1 ) : 0;

	public override void DrawCrosshair( Painter painter, Vector2 center ) => Tf2Hud.Crosshair( this, painter, center, Scene.Camera.ScreenRect.Height );

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		base.OnAdded( inventory );
		if ( Sounds.Sound( "Weapon_StickyBombLauncher.Single", "tf2", false ) is { } sound ) AttackSound = sound;
		if ( _reserveGiven || WasDropped || PrimaryAmmoType is null ) return;
		_reserveGiven = true;
		inventory.GiveAmmo( PrimaryAmmoType, 24 );
	}

	/// <summary>Pressing fire starts the charge; letting go, or 4 seconds, launches.</summary>
	public override void PrimaryAttack()
	{
		if ( _charging || !HasOwner ) return;
		_charging = true;
		_chargeStarted = 0;
		if ( !Application.IsDedicatedServer && Sounds.Sound( "Weapon_StickyBombLauncher.ChargeUp", "tf2" ) is { } charge )
			_chargeSound = GameObject.PlaySound( charge );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( IsProxy || !_charging ) return;
		if ( !IsActive || !HasOwner )
		{
			StopCharge();
			return;
		}
		if ( Input.Down( "attack1" ) && _chargeStarted < MaxCharge ) return;
		_launchSpeed = float.Lerp( MinSpeed, MaxSpeed, Charge );
		StopCharge();
		base.PrimaryAttack();
		SetNextPrimaryFire( PrimaryDelay );
	}

	void StopCharge()
	{
		_charging = false;
		_chargeSound?.Stop( 0.05f );
		_chargeSound = default;
	}

	protected override void OnDisabled()
	{
		StopCharge();
		base.OnDisabled();
	}

	public override bool CanSecondaryAttack() => HasOwner;
	public override void SecondaryAttack() => Detonate();

	[Rpc.Host]
	void Detonate()
	{
		_stickies.RemoveAll( x => !x.IsValid() );
		var armed = _stickies.Where( x => x.Armed ).ToArray();
		var waiting = _stickies.Count > armed.Length;
		foreach ( var sticky in armed ) sticky.Detonate();
		_stickies.RemoveAll( x => !x.IsValid() || x.Exploding );
		StickyCount = _stickies.Count;
		// TF2 clicks when stickies go off and buzzes when some aren't armed yet.
		if ( armed.Length > 0 ) DetonateSound( "special3" );
		else if ( waiting && _denyAgain )
		{
			_denyAgain = 1;
			DetonateSound( "special2" );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void DetonateSound( string kind )
	{
		var name = kind == "special3" ? "Weapon_StickyBombLauncher.ModeSwitch" : "Player.UseDeny";
		if ( !Application.IsDedicatedServer && Sounds.Sound( name, "tf2" ) is { } sound ) GameObject.PlaySound( sound );
	}

	protected override (Vector3 Origin, Vector3 Velocity) LaunchTransform( Vector3 eye, Vector3 forward, Vector3 inherited, ThrowStyle style ) =>
		Tf2Pipe.Launch( Scene, AimIgnoreRoot, eye, forward, _launchSpeed );

	protected override Projectile SpawnProjectile( GameObject attacker, Vector3 origin, Vector3 velocity, float damage, float radius )
	{
		var sticky = Tf2Pipe.Spawn( this, attacker, origin, velocity, damage, sticky: true, Tf2Damage.RollCrit( attacker, Profile ) );
		_stickies.RemoveAll( x => !x.IsValid() );
		_stickies.Add( sticky );
		// A ninth stickybomb sets off the oldest.
		while ( _stickies.Count > MaxStickies )
		{
			_stickies[0].Detonate();
			_stickies.RemoveAt( 0 );
		}
		StickyCount = _stickies.Count;
		return sticky;
	}

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		base.DrawHud( painter, crosshair );
		if ( !HasOwner || Owner.IsProxy ) return;
		var size = crosshair * 2;
		Tf2Hud.StickyPanel( painter, size, Owner, StickyCount, Charge );
	}
}

/// <summary>
/// A pipe or stickybomb. Pipes bounce and roll under 800 gravity.
/// A pipe bursts on an enemy it hits before touching the world and otherwise goes off 2 seconds after launch. A
/// stickybomb sticks to the world, arms after 0.8 seconds and waits for its launcher to set it off.
/// </summary>
public sealed class Tf2Pipe : Projectile
{
	public const float Radius = 146;
	const float FuseTime = 2, ArmTime = 0.8f, Elasticity = 0.45f, Friction = 0.8f;

	[Sync( SyncFlags.FromHost )] public Tf2Crit Crit { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Sticky { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Blue { get; set; }
	[Sync( SyncFlags.FromHost )] bool Stuck { get; set; }
	bool _touchedWorld, _resting;
	internal bool Exploding { get; private set; }
	Angles _spin;

	protected override float Gravity => 800;
	protected override float Lifetime => Sticky ? float.MaxValue : FuseTime;
	protected override float TraceRadius => 2;
	public bool Armed => Sticky && Age > ArmTime;

	/// <summary>
	/// TF2's launch: from 16 forward, 8 right and 6 down of the eyes (pulled back if that's inside a wall), at the given speed
	/// plus 200 up and a little random spread.
	/// </summary>
	internal static (Vector3, Vector3) Launch( Scene scene, GameObject ignore, Vector3 eye, Vector3 forward, float speed )
	{
		var aim = Rotation.LookAt( forward );
		var origin = eye + aim * new Vector3( 16, -8, -6 );
		var blocked = scene.Trace.Ray( eye, origin ).Size( 16 ).IgnoreGameObjectHierarchy( ignore ).WithoutTags( "trigger", "projectile", "player" ).Run();
		if ( blocked.Hit ) origin = blocked.EndPosition;
		var velocity = forward * speed + aim.Up * 200 + aim.Right * Game.Random.Float( -10, 10 ) + aim.Up * Game.Random.Float( -10, 10 );
		return (origin, velocity);
	}

	internal static Tf2Pipe Spawn( BaseCombatWeapon weapon, GameObject attacker, Vector3 origin, Vector3 velocity, float damage, bool sticky, Tf2Crit crit )
	{
		var player = attacker?.GetComponentInParent<PlayerController>();
		var blue = player.IsValid() && Tf2Teams.HasTeam( player ) && Tf2Teams.IsBlue( player );
		var model = sticky ? "models/weapons/w_models/w_stickybomb.mdl" : "models/weapons/w_models/w_grenade_grenadelauncher.mdl";
		var team = blue ? "blue" : "red";
		var trail = crit != Tf2Crit.None ? $"critical_pipe_{team}" : sticky ? $"stickybombtrail_{team}" : $"pipebombtrail_{team}";
		var pipe = Projectile.Spawn<Tf2Pipe>( attacker, "tf2", origin, velocity, damage, Radius, model, trail, weapon );
		pipe.Crit = crit;
		pipe.Sticky = sticky;
		pipe.Blue = blue;
		return pipe;
	}

	protected override void OnStart()
	{
		base.OnStart();
		_spin = new Angles( 600, Game.Random.Int( -1200, 1200 ), 0 );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Renderer.IsValid() )
		{
			var skin = Blue ? "Skin 1" : "Skin 0";
			if ( Renderer.MaterialGroup != skin ) Renderer.MaterialGroup = skin;
		}
	}

	protected override bool Simulate() => !Stuck && !_resting;

	protected override Rotation NextRotation() => WorldRotation * (_spin * Time.Delta).ToRotation();

	protected override void Hit( SceneTraceResult tr )
	{
		if ( Exploding ) return;
		if ( tr.HasTag( "source1_sky" ) )
		{
			GameObject.Destroy();
			return;
		}
		var character = Tf2Blast.IsCharacter( tr.GameObject );
		if ( character && !Sticky && !_touchedWorld && !IsFriendly( tr.GameObject ) )
		{
			Explode( tr.HitPosition + tr.Normal, tr.GameObject, tr.Normal );
			return;
		}
		if ( Sticky && !character )
		{
			// Stickybombs stay where they land.
			WorldPosition = tr.EndPosition;
			Velocity = Vector3.Zero;
			Stuck = true;
			return;
		}
		if ( !character ) _touchedWorld = true;
		Bounce( tr );
	}

	bool IsFriendly( GameObject target )
	{
		var player = Attacker?.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() || !Tf2Teams.HasTeam( player ) ) return false;
		if ( target.GetComponentInParent<PlayerController>() == player ) return true;
		return Tf2Teams.DispositionOf( Tf2Teams.IsBlue( player ), target ) == Disposition.Friendly;
	}

	void Bounce( SceneTraceResult tr )
	{
		var normal = tr.Normal;
		var into = Velocity.Dot( normal );
		var tangent = Velocity - into * normal;
		Velocity = tangent * Friction - into * Elasticity * normal;
		WorldPosition = tr.EndPosition + normal * TraceRadius;
		_spin *= 0.6f;
		if ( MathF.Abs( into ) > 100 ) BounceSound();
		// Settle once it has nearly stopped on the ground.
		if ( Velocity.Length < 30 && normal.z > 0.7f )
		{
			Velocity = Vector3.Zero;
			_resting = true;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void BounceSound()
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( "Weapon_Grenade_Pipebomb.Bounce", "tf2" ) is { } sound ) Sound.Play( sound, WorldPosition );
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		// A resting pipe's fuse still runs; the base stops checking it once the pipe stops simulating.
		if ( Networking.IsHost && _resting && !Sticky && Age > FuseTime ) Expire();
	}

	protected override void Expire() => Explode( WorldPosition, null, Vector3.Up );

	/// <summary>Sets the stickybomb off, on the host.</summary>
	internal void Detonate() => Explode( WorldPosition + Vector3.Up * 2, null, Vector3.Up );

	void Explode( Vector3 origin, GameObject direct, Vector3 normal )
	{
		if ( Exploding || !Networking.IsHost ) return;
		Exploding = true;
		Tf2Blast.Apply( GameObject, origin, direct, Attacker, Weapon,
			new( Damage, Radius, Radius, Crit, Sticky ? Tf2StickybombLauncher.Profile : Tf2GrenadeLauncher.Profile ) );
		ExplosionEffects( origin, "tf2", -1, Damage, direct is not null || !Stuck && !_resting ? "ExplosionCore_MidAir" : "ExplosionCore_wall",
			Rotation.LookAt( normal ), "Weapon_Grenade_Pipebomb.Explode" );
		GameObject.Destroy();
	}
}
