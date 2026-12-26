using System;
using System.Collections.Generic;

namespace BlackOps2.Formats;

/// <param name="Bone">What it goes on, or nothing for the gun itself.</param>
/// <param name="Offset">Where it goes from there.</param>
/// <param name="Angles">Pitch, yaw and roll in degrees.</param>
public readonly record struct ZonePart( string Model, string Bone, (float X, float Y, float Z) Offset, (float Pitch, float Yaw, float Roll) Angles );

/// <summary>A gun as the game describes it: its models, animations, sounds and numbers. Times are in seconds.</summary>
public sealed class ZoneWeapon
{
	public string Name, Title, SharedAmmo;
	/// <summary>First-person parts: the gun first, then other finishes of it. Third-person ones are in <see cref="WorldModel"/>.</summary>
	public string ViewModel, Hands, WorldModel;
	/// <summary>Extra parts such as magazines and sights.</summary>
	public ZonePart[] ViewParts = [], WorldParts = [];
	/// <summary>Bones whose parts the gun has but doesn't show, such as sights for attachments.</summary>
	public string[] HiddenBones = [];
	/// <summary>Animation names by the game's own slot numbers.</summary>
	public string[] Animations = [];
	/// <summary>The sound for each name that the animations call out.</summary>
	public Dictionary<string, string> AnimationSounds = new( StringComparer.OrdinalIgnoreCase );
	public string FireSound, FireSoundPlayer, LastShotSound, EmptySound, RaiseSound;
	public string ProjectileModel, ExplosionSound;
	/// <summary>Effects for its holder and for others, and those of what it shoots.</summary>
	public string ViewFlash, WorldFlash, ViewBrass, WorldBrass, ExplosionEffect, TrailEffect;
	/// <summary>The streak of its bullets.</summary>
	public ZoneTracer Tracer;
	/// <summary>Its other finishes, such as the one of upgraded guns.</summary>
	public ZoneCamo Camo;
	public ZoneMaterial Icon;
	/// <summary>What a sniper scope covers the whole screen with, if it has one.</summary>
	public ZoneMaterial Scope;
	/// <summary>Bullet, grenade, projectile, ...; and rifle, machine gun, submachine gun, shotgun, pistol, ...</summary>
	public int Type, Class, FireType;
	public int ClipSize, StartAmmo, MaxAmmo, ShotCount, Damage, FarDamage, MeleeDamage, ReloadAmmoAdd;
	public float FireTime, RechamberTime, BurstDelay, ReloadTime, ReloadEmptyTime, ReloadStartTime, ReloadEndTime, RaiseTime, FirstRaiseTime, DropTime, AimInTime, AimOutTime;
	public float AimFov, HipSpreadMin, HipSpreadMax, SpreadPerShot, AimSpread, FullDamageRange, MaxRange;
	public float ExplosionRadius, ExplosionDamage, ExplosionEdgeDamage, ProjectileSpeed;
	/// <summary>For grenades: when it goes off, how long the pin takes, when it leaves the hand and how fast it goes up.</summary>
	public float FuseTime, HoldTime, ThrowDelay, ProjectileLift;
	/// <summary>How much of its speed a grenade keeps when it touches something at an angle, or straight on.</summary>
	public (float Along, float Straight) Bounce;
	/// <summary>Its time runs while it's still in the hand; and it stays where it hits.</summary>
	public bool Cooks, Sticks;
	/// <summary>How fast its holder walks, walks while aiming and how long they can sprint, compared to normal.</summary>
	public float MoveScale = 1, AimMoveScale = 1, SprintTimeScale = 1;
	/// <summary>How much and how fast the gun sways in the hands of someone who stands still, and what is left of that when they crouch or lie down.</summary>
	public (float Amount, float Speed, float Crouched, float Prone) Idle;
	/// <summary>Lowest and highest pitch and yaw that a shot throws the view.</summary>
	public (float PitchMin, float PitchMax, float YawMin, float YawMax) HipKick, AimKick;
	/// <summary>Head, neck and body damage, by the game's hit locations.</summary>
	public float[] LocationDamage = [];
	/// <summary>For what runs without ammo: how fast it heats up and cools down, and how cool it has to get to work again.</summary>
	public float HeatRate, CoolRate, HeatEnd;
	public bool Segmented, BoltAction, CanAim, DualWield;
}

static class WeaponReader
{
	const int AnimationSlots = 88, HiddenBoneSlots = 32, SoundSlots = 20, PartSlots = 8, Locations = 21;

	public static ZoneWeapon Read( Zone zone, ZonePtr v )
	{
		if ( zone.Pointer( v.At( 8 ) ) is not { } d ) return null;
		float Ms( ZonePtr at ) => (int)zone.U32( at ) / 1000f;
		int Int( int offset ) => (int)zone.U32( d.At( offset ) );
		string Model( ZonePtr at ) => zone.AssetAt<ZoneModel>( at )?.Name?.TrimStart( ',' );
		string Effect( int offset ) => zone.AssetAt<ZoneEffect>( d.At( offset ) )?.Name?.TrimStart( ',' );
		// The first of each is for ground that is nothing special
		float First( int offset ) => zone.Pointer( d.At( offset ) ) is { } values ? zone.F32( values ) : 0;
		string FirstModel( ZonePtr at ) => zone.Pointer( at ) is { } models ? Model( models ) : null;
		string Word( ZonePtr at ) => zone.U16( at ) is var i && i < zone.ScriptStrings.Length ? zone.ScriptStrings[i] ?? "" : "";
		(float, float, float) Three( ZonePtr at ) => (zone.F32( at ), zone.F32( at.At( 4 ) ), zone.F32( at.At( 8 ) ));
		ZonePart[] Parts( int models, int tags, int offsets, int angles )
		{
			var parts = new List<ZonePart>();
			if ( zone.Pointer( v.At( models ) ) is { } m && zone.Pointer( v.At( tags ) ) is { } t )
				for ( int i = 0; i < PartSlots; i++ )
					if ( Model( m.At( i * 4 ) ) is { } part ) parts.Add( new( part, zone.String( t.At( i * 4 ) ), Three( v.At( offsets + i * 12 ) ), Three( v.At( angles + i * 12 ) ) ) );
			return parts.ToArray();
		}

		// Most guns count their spare ammo in magazines
		int clip = (int)zone.U32( v.At( 476 ) ), perClip = zone.U8( d.At( 993 ) ) != 0 ? clip : 1;
		var weapon = new ZoneWeapon
		{
			Name = zone.String( v ),
			Title = zone.String( v.At( 12 ) ),
			SharedAmmo = zone.String( v.At( 512 ) ),
			ViewModel = FirstModel( d.At( 4 ) ),
			Hands = Model( d.At( 8 ) ),
			WorldModel = FirstModel( d.At( 916 ) ),
			ViewParts = Parts( 40, 48, 56, 248 ),
			WorldParts = Parts( 44, 52, 152, 344 ),
			FireSound = zone.String( d.At( 176 ) ),
			FireSoundPlayer = zone.String( d.At( 180 ) ),
			LastShotSound = zone.String( d.At( 228 ) ),
			EmptySound = zone.String( d.At( 236 ) ),
			RaiseSound = zone.String( d.At( 388 ) ),
			Type = Int( 28 ),
			Class = Int( 32 ),
			FireType = Int( 48 ),
			ClipSize = clip,
			StartAmmo = Int( 968 ) * perClip,
			MaxAmmo = Int( 972 ) * perClip,
			ShotCount = Int( 976 ),
			Damage = Int( 996 ),
			FarDamage = Int( 1016 ),
			MeleeDamage = Int( 1060 ),
			ReloadAmmoAdd = Int( 1644 ),
			FireTime = Ms( d.At( 1128 ) ),
			RechamberTime = Ms( d.At( 1136 ) ),
			BurstDelay = Ms( d.At( 1156 ) ),
			ReloadTime = Ms( v.At( 480 ) ),
			ReloadEmptyTime = Ms( v.At( 484 ) ),
			ReloadStartTime = Ms( d.At( 1196 ) ),
			ReloadEndTime = Ms( d.At( 1204 ) ),
			RaiseTime = Ms( d.At( 1212 ) ),
			FirstRaiseTime = Ms( d.At( 1228 ) ),
			DropTime = Ms( d.At( 1208 ) ),
			AimInTime = Ms( v.At( 496 ) ),
			AimOutTime = Ms( v.At( 500 ) ),
			AimFov = zone.F32( v.At( 548 ) ),
			HipSpreadMin = zone.F32( d.At( 1456 ) ),
			HipSpreadMax = zone.F32( d.At( 1468 ) ),
			SpreadPerShot = zone.F32( d.At( 1484 ) ),
			AimSpread = zone.F32( d.At( 2016 ) ),
			FullDamageRange = zone.F32( d.At( 1020 ) ),
			MaxRange = zone.F32( d.At( 1040 ) ),
			ExplosionRadius = Int( 1708 ),
			ExplosionDamage = Int( 1720 ),
			ExplosionEdgeDamage = Int( 1724 ),
			ProjectileSpeed = Int( 1732 ),
			FuseTime = Ms( d.At( 1356 ) ),
			HoldTime = Ms( d.At( 1144 ) ),
			ThrowDelay = Ms( d.At( 1148 ) ),
			ProjectileLift = Int( 1736 ) + Int( 1740 ),
			Cooks = zone.U8( d.At( 1604 ) ) != 0,
			Sticks = Int( 1840 ) == 1,
			Bounce = (First( 1880 ), First( 1884 )),
			MoveScale = zone.F32( d.At( 1416 ) ),
			AimMoveScale = zone.F32( d.At( 1420 ) ),
			SprintTimeScale = zone.F32( d.At( 1424 ) ),
			Idle = (zone.F32( d.At( 1512 ) ), zone.F32( d.At( 1520 ) ), zone.F32( d.At( 1524 ) ), zone.F32( d.At( 1528 ) )),
			HipKick = (zone.F32( d.At( 2060 ) ), zone.F32( d.At( 2064 ) ), zone.F32( d.At( 2072 ) ), zone.F32( d.At( 2076 ) )),
			AimKick = (zone.F32( d.At( 1976 ) ), zone.F32( d.At( 1980 ) ), zone.F32( d.At( 1988 ) ), zone.F32( d.At( 1992 ) )),
			HeatRate = zone.F32( d.At( 2100 ) ),
			CoolRate = zone.F32( d.At( 2108 ) ),
			HeatEnd = zone.F32( d.At( 2112 ) ),
			BoltAction = zone.U8( d.At( 1588 ) ) != 0,
			CanAim = zone.U8( d.At( 1592 ) ) != 0,
			DualWield = zone.U8( d.At( 1615 ) ) != 0,
			Segmented = zone.U8( d.At( 1642 ) ) != 0,
			Camo = zone.AssetAt<ZoneCamo>( d.At( 2420 ) ),
			Tracer = zone.AssetAt<ZoneTracer>( d.At( 2320 ) ),
			Icon = zone.AssetAt<ZoneMaterial>( d.At( 940 ) ),
			Scope = zone.AssetAt<ZoneMaterial>( v.At( 596 ) ),
			ProjectileModel = Model( d.At( 1768 ) ),
			ExplosionSound = zone.String( d.At( 1820 ) ),
			ViewFlash = Effect( 108 ),
			WorldFlash = Effect( 112 ),
			ViewBrass = Effect( 464 ),
			WorldBrass = Effect( 468 ),
			ExplosionEffect = Effect( 1776 ),
			TrailEffect = Effect( 1888 )
		};

		if ( zone.Pointer( v.At( 32 ) ) is { } clips )
		{
			weapon.Animations = new string[AnimationSlots];
			for ( int i = 0; i < AnimationSlots; i++ ) weapon.Animations[i] = zone.String( clips.At( i * 4 ) ) ?? "";
		}
		if ( zone.Pointer( v.At( 36 ) ) is { } hidden )
		{
			var bones = new List<string>();
			for ( int i = 0; i < HiddenBoneSlots; i++ )
				if ( Word( hidden.At( i * 2 ) ) is { Length: > 0 } bone ) bones.Add( bone );
			weapon.HiddenBones = bones.ToArray();
		}
		if ( zone.Pointer( d.At( 16 ) ) is { } keys && zone.Pointer( d.At( 20 ) ) is { } values )
			for ( int i = 0; i < SoundSlots; i++ )
				if ( Word( keys.At( i * 2 ) ) is { Length: > 0 } key ) weapon.AnimationSounds[key] = Word( values.At( i * 2 ) );
		if ( zone.Pointer( d.At( 2300 ) ) is { } damage )
		{
			weapon.LocationDamage = new float[Locations];
			for ( int i = 0; i < Locations; i++ ) weapon.LocationDamage[i] = zone.F32( damage.At( i * 4 ) );
		}
		return weapon;
	}
}
