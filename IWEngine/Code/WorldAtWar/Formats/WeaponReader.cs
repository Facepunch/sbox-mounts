using System;
using System.Collections.Generic;
using System.Linq;

namespace IWEngine.WorldAtWar.Formats;

/// <summary>A gun as the game describes it: its models, animations, sounds and numbers. Times are in seconds.</summary>
public sealed class ZoneWeapon
{
	public string Name, Title;
	/// <summary>The gun as its holder and as others see it, and the arms that hold it.</summary>
	public string ViewModel, Hands, WorldModel;
	/// <summary>Bones whose parts the gun has but doesn't show, such as sights for attachments.</summary>
	public string[] HiddenBones = [];
	/// <summary>Animation names by the game's own slot numbers.</summary>
	public string[] Animations = [];
	/// <summary>The sound for each name that the animations call out.</summary>
	public Dictionary<string, string> AnimationSounds = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>What everyone hears, and what only its holder does.</summary>
	public string FireSound, FireSoundPlayer, LoopSound, LoopSoundPlayer, StopSound, StopSoundPlayer, EmptySound, RechamberSound, RaiseSound, FirstRaiseSound;
	public string ReloadSound, ReloadEmptySound, ReloadStartSound, ReloadEndSound;
	public string ProjectileModel, RocketModel, ExplosionSound;
	/// <summary>Effects for its holder and for others, and those of what it shoots.</summary>
	public string ViewFlash, WorldFlash, ViewBrass, WorldBrass, ExplosionEffect, TrailEffect;
	public ZoneMaterial Icon;
	/// <summary>What a sniper scope covers the whole screen with, if it has one.</summary>
	public ZoneMaterial Scope;
	/// <summary>Bullet, grenade, projectile, ...; and rifle, machine gun, submachine gun, shotgun, pistol, ...</summary>
	public int Type, Class, FireType, Inventory;
	/// <summary>How what it shoots goes off: like a grenade, a rocket, ...</summary>
	public int ExplosionType;
	public int ClipSize, StartAmmo, MaxAmmo, ShotCount, Damage, FarDamage, MeleeDamage, ReloadAmmoAdd;
	public float FireTime, FireDelay, RechamberTime, ReloadTime, ReloadEmptyTime, ReloadStartTime, ReloadEndTime, RaiseTime, FirstRaiseTime, DropTime, AimInTime, AimOutTime;
	public float AimFov, HipSpreadMin, HipSpreadMax, AimSpread, FullDamageRange, MaxRange;
	public float ExplosionRadius, ExplosionDamage, ExplosionEdgeDamage, ProjectileSpeed, ProjectileLift;
	/// <summary>How much and how fast the gun sways in the hands of someone who stands still.</summary>
	public (float Amount, float Speed) Idle;
	/// <summary>How far to move and turn it while running: forward, left and up; and pitch, yaw and roll. This game has no animations for it.</summary>
	public (float X, float Y, float Z) RunOffset, RunTurn;
	/// <summary>How far to move it while lying down, and how far to move and turn it at full speed while crawling, with how fast that goes.</summary>
	public (float X, float Y, float Z) ProneOffset, CrawlOffset, CrawlTurn;
	public float CrawlRate = 8;
	/// <summary>How much steadier it is, and how much it scatters, while crouching and lying down.</summary>
	public float CrouchCalm = 1, ProneCalm = 1, CrouchSpreadMin, CrouchSpreadMax, ProneSpreadMin, ProneSpreadMax;
	/// <summary>How far it swings to the side and up while running, and how fast compared to the steps.</summary>
	public (float Side, float Up) SprintSwing;
	public float SprintCycle = 1;
	/// <summary>How fast its holder walks, also while aiming, and how long they can run.</summary>
	public float MoveScale = 1, AimMoveScale = 1, SprintTimeScale = 1;
	/// <summary>Lowest and highest pitch and yaw that a shot throws the view.</summary>
	public (float PitchMin, float PitchMax, float YawMin, float YawMax) HipKick, AimKick;
	/// <summary>How much harder or softer it hits, by the game's hit locations.</summary>
	public float[] LocationDamage = [];
	/// <summary>For what runs without magazines: how much a second heats it up and cools it down, and how cool it has to get to work again.</summary>
	public float HeatRate, CoolRate, HeatEnd;
	/// <summary>For what gets thrown: how long until it goes off, and how long the arm needs before it can let go.</summary>
	public float FuseTime, HoldTime;
	/// <summary>The fuse burns while it's still in the hand; it goes off when it hits something; it turns in the air.</summary>
	public bool Cooks, BreaksOnTouch, Spins;
	/// <summary>How much speed is left after bouncing along or straight off something, by the game's kinds of ground.</summary>
	public float[] BounceAlong = [], BounceStraight = [];
	/// <summary>The game's kinds of ground, in its own order.</summary>
	public static string[] Grounds => ["default", "bark", "brick", "carpet", "cloth", "concrete", "dirt", "flesh", "foliage", "glass", "grass", "gravel", "ice", "metal", "mud", "paper", "plaster", "rock", "sand", "snow", "water", "wood", "asphalt", "ceramic", "plastic", "rubber", "cushion", "fruit", "paintedmetal"];
	public bool Overheats, Segmented, BoltAction, CanAim, ClipOnly;
}

static class WeaponReader
{
	const int AnimationSlots = 35, HiddenBoneSlots = 8, SoundSlots = 20, Locations = 19;

	public static ZoneWeapon Read( Zone zone, ZonePtr w )
	{
		int Int( int offset ) => (int)zone.U32( w.At( offset ) );
		float Ms( int offset ) => Int( offset ) / 1000f;
		float Float( int offset ) => zone.F32( w.At( offset ) );
		float Share( int offset ) => Float( offset ) is > 0 and var share ? share : 1;
		string Text( int offset ) => zone.String( w.At( offset ) ) is { Length: > 0 } text ? text : null;
		string Model( int offset ) => zone.AssetAt<ZoneModel>( w.At( offset ) )?.Name?.TrimStart( ',' );
		string Effect( int offset ) => zone.AssetAt<ZoneEffect>( w.At( offset ) )?.Name?.TrimStart( ',' );
		string Word( int offset ) => zone.U16( w.At( offset ) ) is var i && i < zone.ScriptStrings.Length ? zone.ScriptStrings[i] ?? "" : "";
		// A sound is a pointer to its name
		string Sound( int offset ) => zone.Pointer( w.At( offset ) ) is { } name && zone.String( name ) is { Length: > 0 } text ? text : null;

		var weapon = new ZoneWeapon
		{
			Name = Text( 0 ),
			Title = Text( 4 ),
			ViewModel = Model( 12 ),
			Hands = Model( 76 ),
			WorldModel = Model( 900 ),
			Type = Int( 324 ),
			Class = Int( 328 ),
			Inventory = Int( 340 ),
			FireType = Int( 344 ),
			Overheats = Int( 352 ) != 0,
			HeatRate = Float( 356 ),
			CoolRate = Float( 360 ),
			HeatEnd = Float( 364 ),
			FireSound = Sound( 416 ),
			FireSoundPlayer = Sound( 420 ),
			LoopSound = Sound( 424 ),
			LoopSoundPlayer = Sound( 428 ),
			StopSound = Sound( 432 ),
			StopSoundPlayer = Sound( 436 ),
			EmptySound = Sound( 452 ) ?? Sound( 448 ),
			RechamberSound = Sound( 484 ) ?? Sound( 480 ),
			ReloadSound = Sound( 492 ) ?? Sound( 488 ),
			ReloadEmptySound = Sound( 500 ) ?? Sound( 496 ),
			ReloadStartSound = Sound( 508 ) ?? Sound( 504 ),
			ReloadEndSound = Sound( 516 ) ?? Sound( 512 ),
			RaiseSound = Sound( 596 ) ?? Sound( 592 ),
			FirstRaiseSound = Sound( 604 ) ?? Sound( 600 ),
			ViewFlash = Effect( 380 ),
			WorldFlash = Effect( 384 ),
			ViewBrass = Effect( 652 ),
			WorldBrass = Effect( 656 ),
			ExplosionEffect = Effect( 1672 ),
			TrailEffect = Effect( 1980 ),
			RocketModel = Model( 968 ),
			ProjectileModel = Model( 1664 ),
			ExplosionType = Int( 1668 ),
			ExplosionSound = Sound( 1684 ),
			Icon = zone.AssetAt<ZoneMaterial>( w.At( 984 ) ),
			Scope = zone.AssetAt<ZoneMaterial>( w.At( 1308 ) ),
			StartAmmo = Int( 1004 ),
			MaxAmmo = Int( 1028 ),
			ClipSize = Int( 1032 ),
			ShotCount = Int( 1036 ),
			Damage = Int( 1056 ),
			MeleeDamage = Int( 1072 ),
			FarDamage = Int( 2324 ),
			FullDamageRange = Float( 2332 ),
			MaxRange = Float( 2336 ),
			FireDelay = Ms( 1080 ),
			FireTime = Ms( 1096 ),
			RechamberTime = Ms( 1100 ),
			ReloadTime = Ms( 1124 ),
			ReloadEmptyTime = Ms( 1132 ),
			ReloadStartTime = Ms( 1144 ),
			ReloadEndTime = Ms( 1152 ),
			DropTime = Ms( 1156 ),
			RaiseTime = Ms( 1160 ),
			FirstRaiseTime = Ms( 1180 ),
			AimInTime = Ms( 1392 ),
			AimOutTime = Ms( 1396 ),
			AimFov = Float( 1296 ),
			HipSpreadMin = Float( 1340 ),
			HipSpreadMax = Float( 1352 ),
			AimSpread = Float( 2096 ),
			Idle = (Float( 1404 ), Float( 1412 )),
			RunOffset = (Float( 776 ), Float( 780 ), Float( 784 )),
			RunTurn = (Float( 788 ), Float( 792 ), Float( 796 )),
			ProneOffset = (Float( 824 ), Float( 828 ), Float( 832 )),
			CrawlOffset = (Float( 836 ), Float( 840 ), Float( 844 )),
			CrawlTurn = (Float( 848 ), Float( 852 ), Float( 856 )),
			CrawlRate = Share( 864 ),
			CrouchCalm = Share( 1416 ),
			ProneCalm = Share( 1420 ),
			CrouchSpreadMin = Float( 1344 ),
			CrouchSpreadMax = Float( 1356 ),
			ProneSpreadMin = Float( 1348 ),
			ProneSpreadMax = Float( 1360 ),
			SprintSwing = (Float( 800 ), Float( 804 )),
			SprintCycle = Share( 808 ),
			MoveScale = Share( 1284 ),
			AimMoveScale = Share( 1288 ),
			SprintTimeScale = Share( 1292 ),
			BoltAction = Int( 1492 ) != 0,
			CanAim = Int( 1496 ) != 0,
			ClipOnly = Int( 1516 ) != 0,
			Segmented = Int( 1576 ) != 0,
			ReloadAmmoAdd = Int( 1584 ),
			ExplosionRadius = Int( 1616 ),
			ExplosionDamage = Int( 1624 ),
			ExplosionEdgeDamage = Int( 1628 ),
			ProjectileSpeed = Int( 1636 ),
			ProjectileLift = Int( 1640 ),
			AimKick = (Float( 2068 ), Float( 2072 ), Float( 2076 ), Float( 2080 )),
			HipKick = (Float( 2140 ), Float( 2144 ), Float( 2148 ), Float( 2152 )),
			FuseTime = Ms( 1236 ),
			HoldTime = Ms( 1108 ),
			Cooks = Int( 1512 ) != 0,
			BreaksOnTouch = Int( 1700 ) != 0,
			Spins = Int( 1716 ) != 0,
			Animations = new string[AnimationSlots],
			LocationDamage = new float[Locations]
		};
		for ( int i = 0; i < AnimationSlots; i++ ) weapon.Animations[i] = Text( 80 + i * 4 );
		weapon.BounceAlong = Enumerable.Range( 0, ZoneWeapon.Grounds.Length ).Select( i => Float( 1724 + i * 4 ) ).ToArray();
		weapon.BounceStraight = Enumerable.Range( 0, ZoneWeapon.Grounds.Length ).Select( i => Float( 1848 + i * 4 ) ).ToArray();
		for ( int i = 0; i < Locations; i++ ) weapon.LocationDamage[i] = Float( 2352 + i * 4 );
		var hidden = new List<string>();
		for ( int i = 0; i < HiddenBoneSlots; i++ )
			if ( Word( 224 + i * 2 ) is { Length: > 0 } bone ) hidden.Add( bone );
		weapon.HiddenBones = hidden.ToArray();
		for ( int i = 0; i < SoundSlots; i++ )
			if ( Word( 240 + i * 2 ) is { Length: > 0 } key ) weapon.AnimationSounds[key] = Word( 280 + i * 2 );
		return weapon;
	}
}
