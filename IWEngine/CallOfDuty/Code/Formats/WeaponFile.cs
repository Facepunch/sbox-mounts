using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CallOfDuty.Formats;

/// <summary>Lowest and highest turn of a kick, in degrees each second.</summary>
public readonly record struct Kick( float PitchMin, float PitchMax, float YawMin, float YawMax );

/// <summary>What the game says about a weapon: a list of names and values.</summary>
public sealed class WeaponFile
{
	const string Mark = "WEAPONFILE";
	readonly Dictionary<string, string> _values = new( StringComparer.OrdinalIgnoreCase );

	public string Name { get; }

	public WeaponFile( string name, byte[] file )
	{
		Name = name;
		var parts = Encoding.Latin1.GetString( file ).Split( '\\' );
		if ( parts[0].Trim() != Mark ) throw new InvalidDataException( "Not a weapon" );
		for ( int i = 1; i + 1 < parts.Length; i += 2 ) _values[parts[i]] = parts[i + 1].Trim();
	}

	/// <summary>A value, or null when there's nothing.</summary>
	public string this[string name] => _values.GetValueOrDefault( name ) is { Length: > 0 } value ? value : null;
	public float Number( string name, float otherwise = 0 ) => GameWorld.Number( this[name], otherwise );
	public int Count( string name ) => (int)Number( name );
	public bool Is( string name ) => Number( name ) != 0;
	/// <summary>A file, without the folder that all of its kind are in.</summary>
	string File( string name, string folder ) => this[name]?.Replace( '\\', '/' ) is { } file ? file.StartsWith( folder, StringComparison.OrdinalIgnoreCase ) ? file[folder.Length..] : file : null;

	public string Class => (this["weaponClass"] ?? "").ToLowerInvariant();
	public bool IsGrenade => Class == "grenade";
	public bool IsLauncher => Class == "rocketlauncher";
	public bool IsPistol => Class == "pistol";
	public bool IsRifle => Class == "rifle";
	public string DisplayName => this["displayName"];
	public string ViewModel => File( "gunModel", "xmodel/" );
	public string WorldModel => File( "worldModel", "xmodel/" );
	public string ProjectileModel => File( "projectileModel", "xmodel/" );
	public string AltWeapon => this["altWeapon"];
	public string ClipName => this["clipName"];
	public string AmmoName => this["ammoName"];

	public int Damage => Count( "damage" );
	public int MeleeDamage => Count( "meleeDamage" );
	public int ClipSize => Math.Max( 1, Count( "clipSize" ) );
	public int StartAmmo => Count( "startAmmo" );
	public int MaxAmmo => Count( "maxAmmo" );
	public bool SemiAuto => Is( "semiAuto" );
	public bool BoltAction => Is( "boltAction" );
	public bool Segmented => Is( "segmentedReload" );
	public bool CanAim => Is( "aimDownSight" );
	public float MoveScale => Number( "moveSpeedScale", 1 );

	public float FireTime => Number( "fireTime", 0.1f );
	public float FireDelay => Number( "fireDelay" );
	public float RechamberTime => Number( "rechamberTime" );
	public float ReloadTime => Number( "reloadTime", 1 );
	public float ReloadEmptyTime => Number( "reloadEmptyTime" );
	public float ReloadStartTime => Number( "reloadStartTime" );
	public float ReloadEndTime => Number( "reloadEndTime" );
	public float MeleeTime => Number( "meleeTime", 0.7f );
	public float MeleeDelay => Number( "meleeDelay" );
	public float RaiseTime => Number( "raiseTime", 0.5f );
	public float DropTime => Number( "dropTime", 0.3f );
	public float HoldTime => Number( "holdFireTime" );
	public float FuseTime => Number( "fuseTime", 4 );
	public bool Cooks => Is( "cookOffHold" );

	public float AimInTime => Number( "adsTransInTime", 0.3f );
	public float AimOutTime => Number( "adsTransOutTime", 0.3f );
	public float AimFov => Number( "adsZoomFov", 65 );
	/// <summary>How the gun itself is seen while aiming, when that differs from everything else.</summary>
	public float AimGunFov => Number( "adsZoomGunFov" ) is > 0 and var own ? own : AimFov;
	public string Scope => this["adsOverlayReticle"] is { } reticle && !reticle.Equals( "none", StringComparison.OrdinalIgnoreCase ) ? reticle : null;
	public string ScopePicture => this["adsOverlayShader"];

	public float StandSpread => Number( "hipSpreadStandMin" );
	public float CrouchSpread => Number( "hipSpreadDuckedMin" );
	public float ProneSpread => Number( "hipSpreadProneMin" );
	public float MostSpread => Number( "hipSpreadMax" );
	public float SpreadDecay => Number( "hipSpreadDecayRate" );
	public float SpreadFire => Number( "hipSpreadFireAdd" );
	public float SpreadMove => Number( "hipSpreadMoveAdd" );
	public float AimSpread => Number( "adsSpread" );
	public Kick HipKick => ReadKick( "hipViewKick" );
	public Kick AimKick => ReadKick( "adsViewKick" );
	Kick ReadKick( string start ) => new( Number( start + "PitchMin" ), Number( start + "PitchMax" ), Number( start + "YawMin" ), Number( start + "YawMax" ) );

	/// <summary>How the weapon is held away from where the animation has it: forward, right, up.</summary>
	public Vec3 Offset( string stance, string what ) => new( Number( $"{stance}{what}F" ), Number( $"{stance}{what}R" ), Number( $"{stance}{what}U" ) );

	public float ExplosionRadius => Number( "explosionRadius" );
	public float ExplosionDamage => Number( "explosionInnerDamage" );
	public float ExplosionEdgeDamage => Number( "explosionOuterDamage" );
	public float ProjectileSpeed => Number( "projectileSpeed" );
	public float ProjectileLift => Number( "projectileSpeedUp" );

	public string ViewFlash => this["viewFlashEffect"];
	public string WorldFlash => this["worldFlashEffect"];
	public string Shell => this["shellEjectEffect"];
	public string ExplosionEffect => this["projExplosionEffect"];
	public string TrailEffect => this["projTrailEffect"];
	public string Icon => this["hudIcon"];
	public string KillIcon => this["killIcon"];
	public string AmmoIcon => this["ammoIcon"];
}
