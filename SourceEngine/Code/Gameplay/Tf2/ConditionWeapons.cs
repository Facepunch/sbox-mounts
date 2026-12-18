using System;
using Sandbox.Npcs;

namespace Source1.Tf2;

/// <summary>
/// A TF2 throwable jar: one jar that recharges over 20 seconds. It bursts on the first thing it touches and soaks every
/// enemy within 200 units in sight of the splash for 10 seconds, and teammates on fire are put out (TF2 wiki). Once
/// thrown, the player goes back to another weapon. The throw's speed and arc are tuned by feel.
/// </summary>
public abstract class Tf2Jar : Weapon
{
	public const float LaunchSpeed = 1050, Duration = 10, Recharge = 20;

	/// <summary>How full the recharge meter is, 0 to 1.</summary>
	[Sync] public float Meter { get; set; } = 1;
	TimeUntil _putAway;
	bool _thrown;

	protected abstract Tf2Cond Soaks { get; }
	protected abstract string JarModel { get; }
	protected abstract string ImpactEffect { get; }
	protected abstract string Label { get; }

	internal static void Configure( Weapon w, string title )
	{
		w.DisplayName = title;
		w.HoldType = "grenade";
		w.UsesAmmo = false;
		w.UsableByNpcs = false;
		w.PrimaryDelay = 0.5f;
	}

	public override bool CanPrimaryAttack() => base.CanPrimaryAttack() && Meter >= 1 && !Tf2SpyState.BlocksAttack( Owner );
	public override bool CanSecondaryAttack() => false;
	public override void DrawCrosshair( Painter painter, Vector2 center ) => Tf2Hud.Crosshair( this, painter, center, Scene.Camera.ScreenRect.Height );

	public override void PrimaryAttack()
	{
		SetNextPrimaryFire( PrimaryDelay );
		Meter = 0;
		if ( WeaponModel is SourceViewModel view && view.Fire is { } clip ) view.PlayMeleeSwing( clip );
		// TF2 lets the jar go a moment into the throw.
		_thrown = true;
		_putAway = 0.25f;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( IsProxy ) return;
		if ( Meter < 1 ) Meter = MathF.Min( 1, Meter + Time.Delta / Recharge );
		if ( !_thrown || _putAway > 0 || !Owner.IsValid() ) return;
		_thrown = false;
		var eye = Owner.EyeTransform;
		Throw( eye.Position, eye.Rotation.Forward, Owner.Body?.Velocity ?? Vector3.Zero );
		PutAway();
	}

	[Rpc.Host]
	void Throw( Vector3 eye, Vector3 forward, Vector3 inherited )
	{
		if ( !Owner.IsValid() ) return;
		var thrower = Owner.GameObject;
		ITf2WeaponEvents.Post( x => x.OnAttacked( thrower ) );
		// Thrown from the throwing hand, just ahead of the eyes and below them, with a little lift.
		var aim = Rotation.LookAt( forward );
		var origin = eye + aim.Forward * 20 + aim.Right * 10 + aim.Down * 8;
		var velocity = forward * LaunchSpeed + Vector3.Up * 180 + inherited * 0.5f;
		var jar = Projectile.Spawn<Tf2JarProjectile>( Owner.GameObject, "tf2", origin, velocity, 0, Tf2JarProjectile.Radius, JarModel, null, this );
		jar.Soaks = Soaks;
		jar.ImpactEffect = ImpactEffect;
		jar.Blue = Tf2Teams.HasTeam( Owner ) && Tf2Teams.IsBlue( Owner );
	}

	void PutAway()
	{
		var inventory = Owner?.GameObject.GetComponent<BaseInventoryComponent>();
		var back = inventory?.Items.FirstOrDefault( x => x != this && x is BaseCombatWeapon && x.GameObject.PrefabInstanceSource?.Contains( "/tf2/" ) == true );
		if ( back.IsValid() ) inventory.Switch( back, true );
	}

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		base.DrawHud( painter, crosshair );
		if ( !HasOwner || Owner.IsProxy ) return;
		var blue = Tf2Teams.HasTeam( Owner ) && Tf2Teams.IsBlue( Owner );
		Tf2Hud.CounterPanel( painter, crosshair * 2, blue, null, Label, fill: Meter );
	}
}

/// <summary>The jar in flight: it bursts on contact and soaks the enemies around it.</summary>
public sealed class Tf2JarProjectile : Projectile
{
	/// <summary>JAR_EXPLODE_RADIUS.</summary>
	public const float Radius = 200;

	[Sync( SyncFlags.FromHost )] public Tf2Cond Soaks { get; set; }
	[Sync( SyncFlags.FromHost )] public string ImpactEffect { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Blue { get; set; }
	bool _burst;

	protected override float Gravity => 800;
	protected override Vector3 Spin => new( 0, 600, 0 );

	protected override void Hit( SceneTraceResult tr )
	{
		if ( _burst ) return;
		_burst = true;
		var origin = tr.HitPosition + tr.Normal * 2;
		if ( Networking.IsHost ) Splash( origin );
		if ( !Application.IsDedicatedServer )
		{
			if ( ImpactEffect is not null ) MountedEffects.Spawn( ImpactEffect, new Transform( origin ), "tf2" );
			if ( Sounds.Sound( "Jar.Explode", "tf2" ) is { } sound ) Sound.Play( sound, origin );
		}
		GameObject.Destroy();
	}

	void Splash( Vector3 origin )
	{
		var thrower = Attacker?.GetComponentInParent<PlayerController>();
		var teams = thrower.IsValid() && Tf2Teams.HasTeam( thrower );
		var seen = new HashSet<GameObject>();
		foreach ( var hit in Scene.FindInPhysics( new Sphere( origin, Radius ) ) )
		{
			if ( Tf2Hits.CharacterOf( hit ) is not { } target || !seen.Add( target ) ) continue;
			if ( Npcs.HealthOf( target ) is not { Health: > 0 } ) continue;
			// The splash isn't stopped by other characters, only by the world.
			var center = target.GetBounds().Center;
			var sight = Scene.Trace.Ray( origin, center ).WithoutTags( "trigger", "player", "projectile", "debris", "npc" ).IgnoreGameObjectHierarchy( GameObject ).Run();
			if ( sight.Hit && sight.GameObject.IsValid() && sight.GameObject.Root != target.Root ) continue;
			var friendly = thrower.IsValid() && (target == thrower.GameObject
				|| teams && Tf2Teams.DispositionOf( Tf2Teams.IsBlue( thrower ), target ) == Disposition.Friendly);
			if ( friendly )
			{
				// Teammates aren't soaked, but the jar puts their fire out.
				if ( target != thrower?.GameObject ) Tf2Conditions.Extinguish( target );
				continue;
			}
			Tf2Status.Add( target, Soaks, Tf2Jar.Duration, Attacker, Weapon );
		}
	}
}

/// <summary>Jarate: the Sniper's jar. Enemies it soaks take mini-crits from everything for 10 seconds.</summary>
[Title( "Jarate" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2Jarate : Tf2Jar
{
	const string Model = "models/weapons/c_models/urinejar.mdl";
	protected override Tf2Cond Soaks => Tf2Cond.Jarated;
	protected override string JarModel => Model;
	protected override string ImpactEffect => "peejar_impact";
	protected override string Label => "JARATE";

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
		TeamWeapons.Pair<Tf2Jarate>( 1, "jarate", "Jarate", Model, "models/weapons/c_models/c_sniper_arms.mdl", w => Configure( w, "Jarate" ),
			Tf2CModel.View( "ACT_ITEM1_VM_", Model ) );
}

/// <summary>Mad Milk: the Scout's jar. Whoever hurts an enemy it soaks gets 60% of the damage back as health.</summary>
[Title( "Mad Milk" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2MadMilk : Tf2Jar
{
	const string Model = "models/weapons/c_models/c_madmilk/c_madmilk.mdl";
	protected override Tf2Cond Soaks => Tf2Cond.Milked;
	protected override string JarModel => Model;
	protected override string ImpactEffect => "peejar_impact_milk";
	protected override string Label => "MILK";

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
		TeamWeapons.Pair<Tf2MadMilk>( 1, "madmilk", "Mad Milk", Model, "models/weapons/c_models/c_scout_arms.mdl", w => Configure( w, "Mad Milk" ),
			Tf2CModel.View( "ACT_ITEM1_VM_", Model ) );
}

/// <summary>
/// The Buff Banner: damage the Soldier deals fills its rage, 600 to full. Blowing the bugle then gives him and every
/// teammate within 450 units mini-crits for 10 seconds, while the rage drains.
/// </summary>
[Title( "Buff Banner" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2BuffBanner : Weapon
{
	const string Model = "models/weapons/c_models/c_bugle/c_bugle.mdl";
	public const float RageForFull = 600, BuffTime = 10, BuffRadius = 450;

	[Sync( SyncFlags.FromHost )] public float Rage { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool Blowing { get; private set; }

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
		TeamWeapons.Pair<Tf2BuffBanner>( 1, "buffbanner", "Buff Banner", Model, "models/weapons/c_models/c_soldier_arms.mdl", w =>
		{
			w.DisplayName = "Buff Banner";
			w.HoldType = "slam";
			w.UsesAmmo = false;
			w.UsableByNpcs = false;
			w.PrimaryDelay = 1;
		}, Tf2CModel.View( "ACT_ITEM1_VM_", Model ) );

	public override bool CanPrimaryAttack() => base.CanPrimaryAttack() && Rage >= RageForFull && !Blowing;
	public override bool CanSecondaryAttack() => false;
	public override void DrawCrosshair( Painter painter, Vector2 center ) => Tf2Hud.Crosshair( this, painter, center, Scene.Camera.ScreenRect.Height );

	public override void PrimaryAttack()
	{
		SetNextPrimaryFire( PrimaryDelay );
		var blue = Tf2Teams.HasTeam( Owner ) && Tf2Teams.IsBlue( Owner );
		if ( WeaponModel is SourceViewModel view ) view.PlayMeleeSwing( blue ? "bb_fire_blue" : "bb_fire_red" );
		Blow();
	}

	[Rpc.Host]
	void Blow()
	{
		if ( Rage < RageForFull || Blowing || !Owner.IsValid() ) return;
		Blowing = true;
		HornSound( Tf2Teams.HasTeam( Owner ) && Tf2Teams.IsBlue( Owner ) );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void HornSound( bool blue )
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( blue ? "Weapon_BuffBanner.HornBlue" : "Weapon_BuffBanner.HornRed", "tf2" ) is { } sound )
			GameObject.PlaySound( sound );
	}

	/// <summary>On the host: damage <paramref name="player"/> dealt fills their banner's rage, unless it's already in use.</summary>
	internal static void AddRage( PlayerController player, float damage )
	{
		if ( player.GetComponent<BaseInventoryComponent>()?.Items.OfType<Tf2BuffBanner>().FirstOrDefault() is not { Blowing: false } banner ) return;
		banner.Rage = MathF.Min( RageForFull, banner.Rage + damage );
	}

	/// <summary>On the host, from <see cref="Tf2UnlockRules"/>: a blown banner buffs those around its Soldier as its rage drains.</summary>
	internal static void Tick( Scene scene )
	{
		foreach ( var player in scene.GetAllComponents<PlayerController>() )
		{
			if ( player.GetComponent<BaseInventoryComponent>()?.Items.OfType<Tf2BuffBanner>().FirstOrDefault() is not { Blowing: true } banner ) continue;
			banner.Rage = MathF.Max( 0, banner.Rage - RageForFull / BuffTime * Time.Delta );
			if ( banner.Rage <= 0 ) banner.Blowing = false;
			var teams = Tf2Teams.HasTeam( player );
			var blue = teams && Tf2Teams.IsBlue( player );
			foreach ( var hit in scene.FindInPhysics( new Sphere( player.WorldPosition, BuffRadius ) ).Select( Tf2Hits.CharacterOf ).Where( x => x is not null ).Distinct() )
				if ( hit == player.GameObject || teams && Tf2Teams.DispositionOf( blue, hit ) == Disposition.Friendly )
					Tf2Status.Add( hit, Tf2Cond.MiniCritBoosted, 0.25f, player.GameObject );
		}
	}

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		base.DrawHud( painter, crosshair );
		if ( !HasOwner || Owner.IsProxy ) return;
		var blue = Tf2Teams.HasTeam( Owner ) && Tf2Teams.IsBlue( Owner );
		var text = Blowing ? "BUFF" : Rage >= RageForFull ? "READY" : "RAGE";
		Tf2Hud.CounterPanel( painter, crosshair * 2, blue, null, text, fill: Rage / RageForFull );
	}
}

/// <summary>
/// The Kritzkrieg: ÜberCharge builds 25% faster, and releasing it crit-boosts the Medic and his patient for 8 seconds
/// instead of making them invulnerable.
/// </summary>
[Title( "Kritzkrieg" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2Kritzkrieg : Tf2Medigun
{
	const string Model = "models/weapons/c_models/c_medigun/c_medigun.mdl";

	protected override float ChargeRateScale => 1.25f;
	protected override bool ReleaseIsUber => false;
	protected override void ApplyCharge( GameObject target ) => Tf2Status.Add( target, Tf2Cond.CritBoosted, 0.5f );

	[Entities.Definitions]
	public static new IEnumerable<EntityDefinition> Definitions() =>
		TeamWeapons.Pair<Tf2Kritzkrieg>( 1, "kritzkrieg", "Kritzkrieg", Model, "models/weapons/c_models/c_medic_arms.mdl", w =>
		{
			w.DisplayName = "Kritzkrieg";
			w.HoldType = "smg";
			w.UsesAmmo = false;
			w.UsableByNpcs = false;
		}, Tf2CModel.View( "ACT_SECONDARY_VM_", Model ) );
}

/// <summary>The Tribalman's Shiv: half the Kukri's damage, but each hit makes its victim bleed for 6 seconds.</summary>
[Title( "Tribalman's Shiv" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2Shiv : Tf2Melee
{
	const string Model = "models/weapons/c_models/c_wood_machete/c_wood_machete.mdl";
	public const float BleedTime = 6;

	[Entities.Definitions]
	public static new IEnumerable<EntityDefinition> Definitions() =>
		Define<Tf2Shiv>( "tribalkukri", "Tribalman's Shiv", Model, "models/weapons/c_models/c_sniper_arms.mdl", "Weapon_Machete", 32.5f, 0.8f,
			configureView: Tf2CModel.View( "ACT_MELEE_VM_", Model ) );

	protected override void OnHit( SceneTraceResult tr, float damage )
	{
		if ( damage > 0 && Tf2Hits.CharacterOf( tr.GameObject ) is { } victim ) Cut( victim );
	}

	[Rpc.Host]
	void Cut( GameObject victim )
	{
		if ( victim.IsValid() && Owner.IsValid() ) Tf2Status.Add( victim, Tf2Cond.Bleeding, BleedTime, Owner.GameObject, this );
	}
}

/// <summary>The Fan O'War: a quarter of the Bat's damage, but it marks its victim for death for 15 seconds, one at a time.</summary>
[Title( "Fan O'War" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2FanOWar : Tf2Melee
{
	const string Model = "models/weapons/c_models/c_shogun_warfan/c_shogun_warfan.mdl";
	public const float MarkTime = 15;
	GameObject _marked;

	[Entities.Definitions]
	public static new IEnumerable<EntityDefinition> Definitions() =>
		Define<Tf2FanOWar>( "warfan", "Fan O'War", Model, "models/weapons/c_models/c_scout_arms.mdl", "Weapon_Bat", 8.75f, 0.5f,
			configureView: Tf2CModel.View( "ACT_MELEE_VM_", Model ) );

	protected override void OnHit( SceneTraceResult tr, float damage )
	{
		if ( damage > 0 && Tf2Hits.CharacterOf( tr.GameObject ) is { } victim ) Mark( victim );
	}

	[Rpc.Host]
	void Mark( GameObject victim )
	{
		if ( !victim.IsValid() || !Owner.IsValid() ) return;
		if ( _marked.IsValid() && _marked != victim ) Tf2Status.Remove( _marked, Tf2Cond.MarkedForDeath );
		_marked = victim;
		Tf2Status.Add( victim, Tf2Cond.MarkedForDeath, MarkTime, Owner.GameObject, this );
	}
}
