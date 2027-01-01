using System;

namespace IWEngine.CallOfDuty.Formats;

/// <summary>Lowest and highest turn of a kick, in degrees each second.</summary>
public readonly record struct Kick( float PitchMin, float PitchMax, float YawMin, float YawMax );

/// <summary>What the game says about a weapon: a list of names and values.</summary>
public sealed class WeaponFile( string name, byte[] file ) : ValueFile( name, file, "WEAPONFILE" )
{
	/// <summary>A file, without the folder that all of its kind are in.</summary>
	string File( string name, string folder ) => this[name]?.Replace( '\\', '/' ) is { } file ? file.StartsWith( folder, StringComparison.OrdinalIgnoreCase ) ? file[folder.Length..] : file : null;

	public string Class => (this["weaponClass"] ?? "").ToLowerInvariant();
	public bool IsGrenade => Class == "grenade";
	public bool IsLauncher => Class == "rocketlauncher";
	public bool IsPistol => Class == "pistol";
	public bool IsRifle => Class == "rifle";
	/// <summary>A machine gun that has to be set up before it can shoot.</summary>
	public bool IsHeavy => Class == "lmg";
	public bool IsFlamethrower => Class == "flamethrower";
	/// <summary>Something to look through.</summary>
	public bool IsSpotter => Class == "spotter";
	public string DisplayName => this["displayName"];
	public string ViewModel => File( "gunModel", "xmodel/" );
	public string WorldModel => File( "worldModel", "xmodel/" );
	public string ProjectileModel => File( "projectileModel", "xmodel/" );
	public string AltWeapon => this["altWeapon"];
	public string ClipName => this["clipName"];
	public string AmmoName => this["ammoName"];

	public int Damage => Count( "damage" );
	/// <summary>How much of the damage is left after some distance.</summary>
	public float ShareAt( float distance )
	{
		float near = Number( "damageInnerRadius" ), far = Number( "damageOuterRadius" );
		return far <= near ? 1 : 1 - (1 - Number( "minDamagePercent", 100 ) / 100) * Math.Clamp( (distance - near) / (far - near), 0, 1 );
	}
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
	/// <summary>How long it takes to put it away for a moment, and to take it back.</summary>
	public float QuickDropTime => DropTime;
	public float QuickRaiseTime => RaiseTime;
	public float HoldTime => Number( "holdFireTime" );
	public float FuseTime => Number( "fuseTime", 4 );
	public bool Cooks => Is( "cookOffHold" );

	/// <summary>The noise of one that shoots without a pause, and those before and after it.</summary>
	public string LoopSound => this["loopFireSound"] ?? (IsFlamethrower ? "flamethrower_fire" : null);
	public string LoopStart => IsFlamethrower ? "flamethrower_start" : null;
	public string LoopStop => this["stopFireSound"] ?? (IsFlamethrower ? "flamethrower_cooldown" : null);

	public float AimInTime => Number( "adsTransInTime", 0.3f );
	public float AimOutTime => Number( "adsTransOutTime", 0.3f );
	public float AimFov => Number( "adsZoomFov", 65 );
	/// <summary>How the gun itself is seen while aiming, when that differs from everything else.</summary>
	public float AimGunFov => Number( "adsZoomGunFov" ) is > 0 and var own ? own : AimFov;
	public string Scope => this["adsOverlayReticle"] is { } reticle && !reticle.Equals( "none", StringComparison.OrdinalIgnoreCase ) ? reticle : null;
	/// <summary>Whether aiming puts a picture in front of the eye.</summary>
	public bool HasScope => ScopePicture is not null;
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

	/// <summary>Such as "grenade", "rocket", "smoke" or "artillery".</summary>
	public string ExplosionKind => (this["projExplosionType"] ?? "").ToLowerInvariant();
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
