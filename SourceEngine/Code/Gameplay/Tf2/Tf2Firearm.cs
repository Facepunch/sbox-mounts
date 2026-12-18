using System;

namespace Source1.Tf2;

/// <summary>
/// A TF2 hitscan gun: the engine's bullet weapon, but every bullet takes TF2's distance ramp-up and falloff, and each shot
/// can be a random crit, from the shared <see cref="Tf2Damage"/> rules and the weapon's <see cref="Tf2WeaponProfile"/>.
/// </summary>
public abstract class Tf2Firearm : BulletWeapon, ITf2ShotSound
{
	string ITf2ShotSound.ShotSoundName => ShotSound;

	/// <summary>The weapon's TF2 class name, such as tf_weapon_shotgun, for its crit and falloff profile.</summary>
	protected abstract string ProfileName { get; }
	protected Tf2WeaponProfile Profile => Tf2WeaponProfile.For( ProfileName );

	/// <summary>The sound script fired on each shot, for guns whose TF2 script the mount can't match to their viewmodel.</summary>
	protected virtual string ShotSound => null;
	bool _reserveGiven;
	/// <summary>Spare rounds a fresh class spawns with (TF2's maxammo). The mount's script setup clears StartingAmmo for clip weapons.</summary>
	protected abstract int Reserve { get; }

	/// <summary>TF2 spawns a class with its full reserve as well as a loaded clip; the engine only loads the clip.</summary>
	protected override void OnAdded( BaseInventoryComponent inventory )
	{
		base.OnAdded( inventory );
		if ( ShotSound is { } shot && Sounds.Sound( shot, "tf2", false ) is { } sound ) AttackSound = sound;
		if ( _reserveGiven || WasDropped || PrimaryAmmoType is null ) return;
		_reserveGiven = true;
		inventory.GiveAmmo( PrimaryAmmoType, Reserve );
	}

	public override void DrawCrosshair( Painter painter, Vector2 center ) => Tf2Hud.Crosshair( this, painter, center, Scene.Camera.ScreenRect.Height );

	/// <summary>TF2's script spread is the tangent of the cone's half angle; the engine's is in degrees.</summary>
	internal static float Spread( float scriptSpread ) => MathF.Atan( scriptSpread ).RadianToDegree();

	public override bool CanPrimaryAttack() => base.CanPrimaryAttack() && !Tf2SpyState.BlocksAttack( Owner );

	/// <summary>False for guns that never crit at random, such as the Cleaner's Carbine.</summary>
	protected virtual bool RandomCrits => true;

	protected override SceneTraceResult[] TraceVolley( int count, Vector2 spread )
	{
		var attacker = AimIgnoreRoot;
		ITf2WeaponEvents.Post( x => x.OnAttacked( attacker ) );
		var crit = RandomCrits ? Tf2Damage.RollCrit( attacker, Profile ) : Tf2Damage.Boost( attacker );
		var aim = AimRay;
		var hits = new SceneTraceResult[count];
		Vector3? critAt = null;
		for ( var i = 0; i < count; i++ )
		{
			var ray = aim with { Forward = aim.Forward.WithAimCone( spread.x, spread.y ) };
			var hit = BulletTrace( ray, Ballistics.Range, Ballistics.Radius ).Run();
			hits[i] = hit;
			if ( !hit.Hit ) continue;
			var damage = Tf2Damage.Scale( Ballistics.Damage, hit.Distance, Profile, crit );
			ShootBullet( hit, damage, Ballistics.Force, Tf2Damage.Tags( crit, DamageTags.Bullet ) );
			if ( hit.GameObject?.GetComponentInParent<Component.IDamageable>() is null ) continue;
			Tf2Damage.RecordDamage( attacker, damage, crit );
			critAt ??= hit.HitPosition;
		}
		if ( crit != Tf2Crit.None && critAt is { } position ) Tf2Damage.CritEffect( position, crit == Tf2Crit.Mini );
		return hits;
	}
}

/// <summary>The Engineer's stock shotgun, from tf_weapon_shotgun_primary: 10 pellets of 6, 6 shells loaded one at a time.</summary>
[Title( "Shotgun" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2Shotgun : Tf2Firearm
{
	protected override string ProfileName => "tf_weapon_shotgun";
	protected override int Reserve => 32;

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
		TeamWeapons.Pair<Tf2Shotgun>( 0, "shotgun_primary", "Engineer Shotgun", "models/weapons/w_models/w_shotgun.mdl",
			"models/weapons/v_models/v_shotgun_engineer.mdl", w =>
			{
				w.DisplayName = "Engineer Shotgun";
				w.HoldType = "shotgun";
				w.PrimaryAmmoType = Tf2Gun.Ammo( "tf_weapon_shotgun_primary" );
				w.ClipMaxSize = 6;
				w.ReloadTime = 0.5f;
				w.PrimaryDelay = 0.625f;
				w.UsableByNpcs = false;
				w.Ballistics = w.Ballistics with { Damage = 6, Pellets = 10, Range = 8192, Radius = 0, SpreadBase = Spread( 0.0675f ), SpreadGrowth = 0 };
			}, v => { v.ReplaceHands = false; v.FieldOfView = 54; } );

	/// <summary>The Soldier's shotgun, from tf_weapon_shotgun_soldier: the same gun, as his secondary on secondary ammo.</summary>
	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> SoldierDefinitions() =>
		TeamWeapons.Pair<Tf2Shotgun>( 1, "shotgun_soldier", "Soldier Shotgun", "models/weapons/w_models/w_shotgun.mdl",
			"models/weapons/v_models/v_shotgun_soldier.mdl", w =>
			{
				w.DisplayName = "Soldier Shotgun";
				w.HoldType = "shotgun";
				w.PrimaryAmmoType = Tf2Gun.Ammo( "tf_weapon_shotgun_soldier" );
				w.ClipMaxSize = 6;
				w.ReloadTime = 0.5f;
				w.PrimaryDelay = 0.625f;
				w.UsableByNpcs = false;
				w.Ballistics = w.Ballistics with { Damage = 6, Pellets = 10, Range = 8192, Radius = 0, SpreadBase = Spread( 0.0675f ), SpreadGrowth = 0 };
			}, v => { v.ReplaceHands = false; v.FieldOfView = 54; } );
}

/// <summary>The Engineer's pistol, from tf_weapon_pistol: 15 damage, 12 rounds, 0.15s between shots.</summary>
[Title( "Pistol" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2Pistol : Tf2Firearm
{
	protected override string ProfileName => "tf_weapon_pistol";
	protected override string ShotSound => "Weapon_Pistol.Single";
	protected override int Reserve => 200;

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
		TeamWeapons.Pair<Tf2Pistol>( 1, "pistol", "Engineer Pistol", "models/weapons/w_models/w_pistol.mdl",
			"models/weapons/v_models/v_pistol_engineer.mdl", w =>
			{
				w.DisplayName = "Engineer Pistol";
				w.HoldType = "pistol";
				w.PrimaryAmmoType = Tf2Gun.Ammo( "tf_weapon_pistol" );
				w.ClipMaxSize = 12;
				w.ReloadTime = 1.005f;
				w.PrimaryDelay = 0.15f;
				w.PrimaryAutomatic = true;
				w.UsableByNpcs = false;
				w.Ballistics = w.Ballistics with { Damage = 15, Pellets = 1, Range = 4096, Radius = 0, SpreadBase = Spread( 0.04f ), SpreadGrowth = 0 };
			}, v => { v.ReplaceHands = false; v.FieldOfView = 54; } );
}

/// <summary>A TF2 weapon that names its own shot sound, which the mount keeps over the one its matched script gives.</summary>
public interface ITf2ShotSound
{
	string ShotSoundName { get; }
}
