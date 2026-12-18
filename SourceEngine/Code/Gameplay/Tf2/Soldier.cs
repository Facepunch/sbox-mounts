using System;
using Sandbox.Npcs;

namespace Source1.Tf2;

/// <summary>
/// The Soldier's Rocket Launcher, from tf_weapon_rocketlauncher: 4 rockets loaded one at a time, 20 spare, 0.8s between
/// shots. Rockets fly straight at 1100 units a second toward what the crosshair is on.
/// </summary>
[Title( "Rocket Launcher" )]
[Category( "Team Fortress 2" )]
public class Tf2RocketLauncher : ProjectileWeapon, ITf2ShotSound
{
	string ITf2ShotSound.ShotSoundName => FireSound;

	internal static readonly Tf2WeaponProfile Profile = Tf2WeaponProfile.For( "tf_weapon_rocketlauncher" );
	public const float Speed = 1100;
	bool _reserveGiven;

	// What the Soldier's unlocks change.
	protected virtual float RocketSpeed => Speed;
	protected virtual float RadiusScale => 1;
	protected virtual bool MiniCritsAirborne => false;
	/// <summary>Health back on hitting someone, up to this much, scaled by the damage dealt (the Black Box).</summary>
	protected virtual float HealOnHit => 0;
	protected virtual string FireSound => "Weapon_RPG.Single";
	protected virtual string ExplodeSound => "BaseExplosionEffect.Sound";
	protected virtual string RocketModel => "models/weapons/w_models/w_rocket.mdl";

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
		TeamWeapons.Pair<Tf2RocketLauncher>( 0, "rocketlauncher", "Rocket Launcher", "models/weapons/w_models/w_rocketlauncher.mdl",
			"models/weapons/v_models/v_rocketlauncher_soldier.mdl", w =>
			{
				w.DisplayName = "Rocket Launcher";
				w.HoldType = "rpg";
				w.PrimaryAmmoType = Tf2Gun.Ammo( "tf_weapon_rocketlauncher" );
				w.ClipMaxSize = 4;
				w.ReloadTime = 0.83f;
				w.PrimaryDelay = 0.8f;
				w.ProjectileDamage = 90;
				w.ExplosionRadius = Tf2Rocket.Radius;
				w.UsableByNpcs = false;
			}, v => { v.ReplaceHands = false; v.FieldOfView = 54; } );

	public override void DrawCrosshair( Painter painter, Vector2 center ) => Tf2Hud.Crosshair( this, painter, center, Scene.Camera.ScreenRect.Height );

	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		base.OnAdded( inventory );
		if ( Sounds.Sound( FireSound, "tf2", false ) is { } sound ) AttackSound = sound;
		if ( _reserveGiven || WasDropped || PrimaryAmmoType is null ) return;
		_reserveGiven = true;
		inventory.GiveAmmo( PrimaryAmmoType, 20 );
	}

	/// <summary>
	/// TF2 launches from the right of the eyes, 23.5 forward, 12 right and 3 down, aimed at whatever the crosshair is on
	/// within 2000 units so the rocket still lands where the player is looking.
	/// </summary>
	protected override (Vector3 Origin, Vector3 Velocity) LaunchTransform( Vector3 eye, Vector3 forward, Vector3 inherited, ThrowStyle style )
	{
		var origin = eye + Rotation.LookAt( forward ) * new Vector3( 23.5f, -12, -3 );
		var aim = Scene.Trace.Ray( eye, eye + forward * 2000 ).IgnoreGameObjectHierarchy( AimIgnoreRoot ).WithoutTags( "trigger", "projectile" ).Run();
		var blocked = Scene.Trace.Ray( eye, origin ).IgnoreGameObjectHierarchy( AimIgnoreRoot ).WithoutTags( "trigger", "projectile" ).Run();
		if ( blocked.Hit ) origin = eye;
		return (origin, (aim.EndPosition - origin).Normal * RocketSpeed);
	}

	protected override Projectile SpawnProjectile( GameObject attacker, Vector3 origin, Vector3 velocity, float damage, float radius )
	{
		var rocket = Projectile.Spawn<Tf2Rocket>( attacker, "tf2", origin, velocity, damage, radius, RocketModel,
			"rockettrail", this );
		rocket.Crit = Tf2Damage.RollCrit( attacker, Profile );
		rocket.RadiusScale = RadiusScale;
		rocket.MiniCritsAirborne = MiniCritsAirborne;
		rocket.HealOnHit = HealOnHit;
		rocket.ExplodeSound = ExplodeSound;
		return rocket;
	}
}

/// <summary>
/// A TF2 rocket. It explodes on contact with <see cref="Tf2Blast"/>'s rules: 146 units for others and 121 for its own
/// Soldier, so that his rocket jumps match TF2's.
/// </summary>
public sealed class Tf2Rocket : Projectile
{
	public const float Radius = 146;
	const float SelfRadius = 121;

	[Sync( SyncFlags.FromHost )] public Tf2Crit Crit { get; set; }
	[Sync( SyncFlags.FromHost )] public float RadiusScale { get; set; } = 1;
	[Sync( SyncFlags.FromHost )] public string ExplodeSound { get; set; } = "BaseExplosionEffect.Sound";
	public bool MiniCritsAirborne { get; set; }
	public float HealOnHit { get; set; }
	bool _exploded;

	protected override void Hit( SceneTraceResult tr )
	{
		if ( _exploded ) return;
		if ( tr.HasTag( "source1_sky" ) )
		{
			GameObject.Destroy();
			return;
		}
		_exploded = true;
		var origin = tr.HitPosition + tr.Normal;
		if ( Networking.IsHost )
		{
			var dealt = Tf2Blast.Apply( GameObject, origin, tr.GameObject, Attacker, Weapon,
				new( Damage, Radius * RadiusScale, SelfRadius * RadiusScale, Crit, Tf2RocketLauncher.Profile ) { MiniCritAirborne = MiniCritsAirborne } );
			if ( HealOnHit > 0 && dealt > 0 ) Tf2Hits.HealOwner( Attacker, MathF.Min( HealOnHit, HealOnHit * dealt / Damage ) );
		}
		ExplosionEffects( origin, "tf2", -1, Damage, Tf2Blast.IsCharacter( tr.GameObject ) ? "ExplosionCore_MidAir" : "ExplosionCore_wall",
			Rotation.LookAt( tr.Normal ), ExplodeSound );
		GameObject.Destroy();
	}
}
