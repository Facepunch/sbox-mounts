using System;
using System.Collections.Generic;
using System.Linq;

namespace IWEngine.CallOfDuty4.Formats;

/// <summary>A gun as the game describes it: its models, animations, sounds and numbers. Times are in seconds.</summary>
public sealed record ZoneWeapon
{
	public string Name, Title;
	/// <summary>The gun as its holder and as others see it, and the arms that hold it.</summary>
	public string ViewModel, Hands, WorldModel;
	/// <summary>The same in other colours. The first of them are the usual ones.</summary>
	public string[] ViewModels = [], WorldModels = [];
	/// <summary>The knife that belongs to it, in the hand and in the hands of others.</summary>
	public string KnifeModel, KnifeWorldModel;
	/// <summary>Which kind of gun others see someone holding: pistol, submachine gun, rifle, ...</summary>
	public int PlayerAnimation;
	/// <summary>The other weapon that it can turn into, such as the launcher under a rifle, and its kind of sight or other extra.</summary>
	public string Other, Mode;
	/// <summary>Bones whose parts the gun has but doesn't show, such as sights for attachments.</summary>
	public string[] HiddenBones = [];
	/// <summary>Animation names by the game's own slot numbers.</summary>
	public string[] Animations = [];
	/// <summary>The sound for each name that the animations call out.</summary>
	public Dictionary<string, string> AnimationSounds = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>What everyone hears, and what only its holder does.</summary>
	public string FireSound, FireSoundPlayer, LoopSound, LoopSoundPlayer, StopSound, StopSoundPlayer, EmptySound, RechamberSound, RaiseSound, FirstRaiseSound;
	public string ReloadSound, ReloadEmptySound, ReloadStartSound, ReloadEndSound, PullSound, SwipeSound, StabSound, AltSound, LastShotSound;
	/// <summary>The names of all of those.</summary>
	public IEnumerable<string> AllSounds => new[] { FireSound, FireSoundPlayer, LoopSound, LoopSoundPlayer, StopSound, StopSoundPlayer, EmptySound, RechamberSound, RaiseSound, FirstRaiseSound,
		ReloadSound, ReloadEmptySound, ReloadStartSound, ReloadEndSound, PullSound, SwipeSound, StabSound, AltSound, LastShotSound, ExplosionSound }.Concat( AnimationSounds.Values );
	public string ProjectileModel, RocketModel, ExplosionSound;
	/// <summary>Effects for its holder and for others, and those of what it shoots.</summary>
	public string ViewFlash, WorldFlash, ViewBrass, WorldBrass, ExplosionEffect, TrailEffect;
	public ZoneMaterial Icon;
	/// <summary>The names of the pictures that tell of a kill with it, and of those in the middle of the screen with their sizes there.</summary>
	public string KillIcon, ReticleCenter, ReticleSide;
	public int ReticleCenterSize, ReticleSideSize, ReticleGap;
	/// <summary>What a sniper scope covers the whole screen with, if it has one.</summary>
	public ZoneMaterial Scope;
	/// <summary>Bullet, grenade, projectile, ...; and rifle, machine gun, submachine gun, shotgun, pistol, ...</summary>
	public int Type, Class, FireType, Inventory;
	/// <summary>How well it goes through things: not at all, little, some or a lot.</summary>
	public int Pierces;
	/// <summary>What kind of bullet it is for whatever it hits: small, large, one that goes through armour, or pellets.</summary>
	public int Impact;
	/// <summary>How what it shoots goes off: like a grenade, a rocket, ...</summary>
	public int ExplosionType;
	/// <summary>How what's in it is shown: 1 as bullets, 2 as large ones, 3 as shells, 4 as rockets and 5 as a belt.</summary>
	public int ClipLook;
	public int ClipSize, StartAmmo, MaxAmmo, ShotCount, Damage, FarDamage, MeleeDamage, ReloadAmmoAdd;
	public float FireTime, FireDelay, RechamberTime, ReloadTime, ReloadEmptyTime, ReloadStartTime, ReloadEndTime, RaiseTime, FirstRaiseTime, DropTime, AimInTime, AimOutTime;
	/// <summary>How long the knife takes, and when it cuts: for a swipe, and for a jump at someone close.</summary>
	public float MeleeTime, MeleeDelay, ChargeTime, ChargeDelay;
	public float SprintInTime, SprintLoopTime, SprintOutTime;
	/// <summary>How long it takes to change to or from what's under the barrel.</summary>
	public float AltRaiseTime;
	/// <summary>How long it takes to put it away for a moment, and to take it back.</summary>
	public float QuickDropTime, QuickRaiseTime;
	public float AimFov, HipSpreadMin, HipSpreadMax, AimSpread, FullDamageRange, MaxRange;
	public float ExplosionRadius, ExplosionDamage, ExplosionEdgeDamage, ProjectileSpeed, ProjectileLift;
	/// <summary>How much and how fast the gun sways in the hands of someone who stands still.</summary>
	public (float Amount, float Speed) Idle, AimIdle;
	/// <summary>How far to move it while lying down, and how far to move and turn it at full speed while crawling, with how fast that goes.</summary>
	public (float X, float Y, float Z) ProneOffset, CrawlOffset, CrawlTurn;
	public float CrawlRate = 8;
	/// <summary>How much steadier it is, and how much it scatters, while crouching and lying down.</summary>
	public float CrouchCalm = 1, ProneCalm = 1, CrouchSpreadMin, CrouchSpreadMax, ProneSpreadMin, ProneSpreadMax;
	/// <summary>How fast its holder walks, also while aiming, and how long they can run.</summary>
	public float MoveScale = 1, AimMoveScale = 1, SprintTimeScale = 1;
	/// <summary>Lowest and highest pitch and yaw that a shot throws the view.</summary>
	public (float PitchMin, float PitchMax, float YawMin, float YawMax) HipKick, AimKick;
	/// <summary>How much harder or softer it hits, by the game's hit locations.</summary>
	public float[] LocationDamage = [];
	/// <summary>For what gets thrown: how long until it goes off, and how long the arm needs before it can let go.</summary>
	public float FuseTime, HoldTime;
	/// <summary>The fuse burns while it's still in the hand; it goes off when it hits something; it turns in the air.</summary>
	public bool Cooks, BreaksOnTouch, Spins;
	/// <summary>How much speed is left after bouncing along or straight off something, by the game's kinds of ground.</summary>
	public float[] BounceAlong = [], BounceStraight = [];
	/// <summary>The game's kinds of ground, in its own order.</summary>
	public static string[] Grounds => ["default", "bark", "brick", "carpet", "cloth", "concrete", "dirt", "flesh", "foliage", "glass", "grass", "gravel", "ice", "metal", "mud", "paper", "plaster", "rock", "sand", "snow", "water", "wood", "asphalt", "ceramic", "plastic", "rubber", "cushion", "fruit", "paintedmetal"];
	public bool Segmented, BoltAction, CanAim, ClipOnly, Silenced;

	public int Pellets => Math.Max( 1, ShotCount );
	public bool IsGrenade => Type == 1;
	public bool IsSmoke => IsGrenade && Name.StartsWith( "smoke" );
	public bool IsFlash => IsGrenade && Name.StartsWith( "flash" );
	public bool IsStun => IsGrenade && Name.StartsWith( "concussion" );
	public bool IsPistol => Class == 4;
	public bool IsShotgun => Class == 3;

	/// <summary>What a bullet does after some distance.</summary>
	public float DamageAt( float distance ) => FarDamage > 0 && MaxRange > FullDamageRange ? Damage + (FarDamage - Damage) * Math.Clamp( (distance - FullDamageRange) / (MaxRange - FullDamageRange), 0, 1 ) : Damage;

	/// <summary>Each is a weapon of its own, whatever its numbers are.</summary>
	public bool Equals( ZoneWeapon other ) => ReferenceEquals( this, other );
	public override int GetHashCode() => Name?.GetHashCode() ?? 0;

	/// <summary>The same with what other versions of a gun have and the usual one hasn't. Its animations stay.</summary>
	public ZoneWeapon With( string name, ZoneWeapon usual, params IEnumerable<ZoneWeapon> others )
	{
		var made = this with { Name = name };
		foreach ( var other in others )
		{
			T pick<T>( Func<ZoneWeapon, T> of ) => EqualityComparer<T>.Default.Equals( of( made ), of( usual ) ) ? of( other ) : of( made );
			made.HiddenBones = made.HiddenBones.Except( usual.HiddenBones.Except( other.HiddenBones ) ).Union( other.HiddenBones.Except( usual.HiddenBones ) ).ToArray();
			(made.FireSound, made.FireSoundPlayer, made.LastShotSound) = (pick( x => x.FireSound ), pick( x => x.FireSoundPlayer ), pick( x => x.LastShotSound ));
			(made.LoopSound, made.LoopSoundPlayer, made.StopSound, made.StopSoundPlayer) = (pick( x => x.LoopSound ), pick( x => x.LoopSoundPlayer ), pick( x => x.StopSound ), pick( x => x.StopSoundPlayer ));
			(made.ViewFlash, made.WorldFlash, made.Silenced) = (pick( x => x.ViewFlash ), pick( x => x.WorldFlash ), pick( x => x.Silenced ));
			(made.ClipSize, made.StartAmmo, made.MaxAmmo, made.FireTime) = (pick( x => x.ClipSize ), pick( x => x.StartAmmo ), pick( x => x.MaxAmmo ), pick( x => x.FireTime ));
			(made.Damage, made.FarDamage, made.FullDamageRange, made.MaxRange) = (pick( x => x.Damage ), pick( x => x.FarDamage ), pick( x => x.FullDamageRange ), pick( x => x.MaxRange ));
			(made.Impact, made.Pierces) = (pick( x => x.Impact ), pick( x => x.Pierces ));
			(made.AimFov, made.AimInTime, made.AimOutTime, made.AimSpread, made.Scope) = (pick( x => x.AimFov ), pick( x => x.AimInTime ), pick( x => x.AimOutTime ), pick( x => x.AimSpread ), pick( x => x.Scope ));
			(made.HipKick, made.AimKick, made.HipSpreadMin, made.HipSpreadMax) = (pick( x => x.HipKick ), pick( x => x.AimKick ), pick( x => x.HipSpreadMin ), pick( x => x.HipSpreadMax ));
			(made.ReticleCenter, made.ReticleSide, made.ReticleCenterSize, made.ReticleSideSize) = (pick( x => x.ReticleCenter ), pick( x => x.ReticleSide ), pick( x => x.ReticleCenterSize ), pick( x => x.ReticleSideSize ));
		}
		return made;
	}
}

static class WeaponReader
{
	const int AnimationSlots = 33, HiddenBoneSlots = 8, SoundSlots = 16, Locations = 19, ModelSlots = 16;

	public static ZoneWeapon Read( Zone zone, ZonePtr w )
	{
		int Int( int offset ) => (int)zone.U32( w.At( offset ) );
		float Ms( int offset ) => Int( offset ) / 1000f;
		float Float( int offset ) => zone.F32( w.At( offset ) );
		float Share( int offset ) => Float( offset ) is > 0 and var share ? share : 1;
		string Text( int offset ) => zone.String( w.At( offset ) ) is { Length: > 0 } text ? text : null;
		string Model( int offset ) => zone.AssetAt<ZoneModel>( w.At( offset ) )?.Name?.TrimStart( ',' );
		string Picture( int offset ) => zone.AssetAt<ZoneMaterial>( w.At( offset ) )?.Name?.TrimStart( ',' );
		string Effect( int offset ) => zone.AssetAt<ZoneEffect>( w.At( offset ) )?.Name?.TrimStart( ',' );
		string Word( int offset ) => zone.U16( w.At( offset ) ) is var i && i < zone.ScriptStrings.Length ? zone.ScriptStrings[i] ?? "" : "";
		// A sound is a pointer to its name
		string Sound( int offset ) => zone.Pointer( w.At( offset ) ) is { } name && zone.String( name ) is { Length: > 0 } text ? text : null;

		var weapon = new ZoneWeapon
		{
			Name = Text( 0 ),
			Title = Text( 4 ),
			Mode = Text( 212 ),
			Other = Text( 1340 ),
			ViewModel = Model( 12 ),
			Hands = Model( 76 ),
			WorldModel = Model( 700 ),
			KnifeModel = Model( 772 ),
			KnifeWorldModel = Model( 776 ),
			ViewModels = Enumerable.Range( 0, ModelSlots ).Select( x => Model( 12 + x * 4 ) ).ToArray(),
			WorldModels = Enumerable.Range( 0, ModelSlots ).Select( x => Model( 700 + x * 4 ) ).ToArray(),
			PlayerAnimation = Int( 296 ),
			Type = Int( 300 ),
			Class = Int( 304 ),
			Pierces = Int( 308 ),
			Impact = Int( 312 ),
			Inventory = Int( 316 ),
			FireType = Int( 320 ),
			PullSound = Sound( 364 ) ?? Sound( 360 ),
			FireSound = Sound( 368 ),
			FireSoundPlayer = Sound( 372 ),
			LoopSound = Sound( 376 ),
			LoopSoundPlayer = Sound( 380 ),
			StopSound = Sound( 384 ),
			StopSoundPlayer = Sound( 388 ),
			LastShotSound = Sound( 396 ) ?? Sound( 392 ),
			EmptySound = Sound( 404 ) ?? Sound( 400 ),
			SwipeSound = Sound( 412 ) ?? Sound( 408 ),
			StabSound = Sound( 416 ),
			RechamberSound = Sound( 428 ) ?? Sound( 424 ),
			ReloadSound = Sound( 436 ) ?? Sound( 432 ),
			ReloadEmptySound = Sound( 444 ) ?? Sound( 440 ),
			ReloadStartSound = Sound( 452 ) ?? Sound( 448 ),
			ReloadEndSound = Sound( 460 ) ?? Sound( 456 ),
			AltSound = Sound( 492 ) ?? Sound( 488 ),
			RaiseSound = Sound( 500 ) ?? Sound( 496 ),
			FirstRaiseSound = Sound( 508 ) ?? Sound( 504 ),
			ViewFlash = Effect( 332 ),
			WorldFlash = Effect( 336 ),
			ViewBrass = Effect( 524 ),
			WorldBrass = Effect( 528 ),
			ExplosionEffect = Effect( 1420 ),
			TrailEffect = Effect( 1704 ),
			RocketModel = Model( 768 ),
			ProjectileModel = Model( 1412 ),
			ExplosionType = Int( 1416 ),
			ExplosionSound = Sound( 1432 ),
			Icon = zone.AssetAt<ZoneMaterial>( w.At( 780 ) ),
			KillIcon = Picture( 1304 ),
			ReticleCenter = Picture( 540 ),
			ReticleSide = Picture( 544 ),
			ReticleCenterSize = Int( 548 ),
			ReticleSideSize = Int( 552 ),
			ReticleGap = Int( 556 ),
			Scope = zone.AssetAt<ZoneMaterial>( w.At( 1072 ) ),
			ClipLook = Int( 796 ),
			StartAmmo = Int( 800 ),
			MaxAmmo = Int( 820 ),
			ClipSize = Int( 824 ),
			ShotCount = Int( 828 ),
			Damage = Int( 844 ),
			MeleeDamage = Int( 852 ),
			FarDamage = Int( 2048 ),
			FullDamageRange = Float( 2056 ),
			MaxRange = Float( 2060 ),
			FireDelay = Ms( 860 ),
			MeleeDelay = Ms( 864 ),
			ChargeDelay = Ms( 868 ),
			FireTime = Ms( 876 ),
			RechamberTime = Ms( 880 ),
			HoldTime = Ms( 888 ),
			MeleeTime = Ms( 896 ),
			ChargeTime = Ms( 900 ),
			ReloadTime = Ms( 904 ),
			ReloadEmptyTime = Ms( 912 ),
			ReloadStartTime = Ms( 920 ),
			ReloadEndTime = Ms( 928 ),
			DropTime = Ms( 932 ),
			RaiseTime = Ms( 936 ),
			FirstRaiseTime = Ms( 956 ),
			AltRaiseTime = Ms( 944 ),
			QuickDropTime = Ms( 948 ),
			QuickRaiseTime = Ms( 952 ),
			SprintInTime = Ms( 968 ),
			SprintLoopTime = Ms( 972 ),
			SprintOutTime = Ms( 976 ),
			FuseTime = Ms( 1004 ),
			AimInTime = Ms( 1156 ),
			AimOutTime = Ms( 1160 ),
			AimFov = Float( 1060 ),
			HipSpreadMin = Float( 1104 ),
			HipSpreadMax = Float( 1116 ),
			AimSpread = Float( 1820 ),
			Idle = (Float( 1168 ), Float( 1176 )),
			AimIdle = (Float( 1164 ), Float( 1172 )),
			ProneOffset = (Float( 624 ), Float( 628 ), Float( 632 )),
			CrawlOffset = (Float( 636 ), Float( 640 ), Float( 644 )),
			CrawlTurn = (Float( 648 ), Float( 652 ), Float( 656 )),
			CrawlRate = Share( 664 ),
			CrouchCalm = Share( 1180 ),
			ProneCalm = Share( 1184 ),
			CrouchSpreadMin = Float( 1108 ),
			CrouchSpreadMax = Float( 1120 ),
			ProneSpreadMin = Float( 1112 ),
			ProneSpreadMax = Float( 1124 ),
			MoveScale = Share( 1048 ),
			AimMoveScale = Share( 1052 ),
			SprintTimeScale = Share( 1056 ),
			BoltAction = Int( 1256 ) != 0,
			CanAim = Int( 1260 ) != 0,
			Cooks = Int( 1276 ) != 0,
			ClipOnly = Int( 1280 ) != 0,
			Segmented = Int( 1328 ) != 0,
			ReloadAmmoAdd = Int( 1332 ),
			Silenced = Int( 1360 ) != 0,
			ExplosionRadius = Int( 1364 ),
			ExplosionDamage = Int( 1372 ),
			ExplosionEdgeDamage = Int( 1376 ),
			ProjectileSpeed = Int( 1384 ),
			ProjectileLift = Int( 1388 ),
			AimKick = (Float( 1792 ), Float( 1796 ), Float( 1800 ), Float( 1804 )),
			HipKick = (Float( 1864 ), Float( 1868 ), Float( 1872 ), Float( 1876 )),
			BreaksOnTouch = Int( 1440 ) != 0,
			Spins = Int( 1456 ) != 0,
			Animations = new string[AnimationSlots],
			LocationDamage = new float[Locations]
		};
		for ( int i = 0; i < AnimationSlots; i++ ) weapon.Animations[i] = Text( 80 + i * 4 );
		weapon.BounceAlong = Enumerable.Range( 0, ZoneWeapon.Grounds.Length ).Select( i => Float( 1472 + i * 4 ) ).ToArray();
		weapon.BounceStraight = Enumerable.Range( 0, ZoneWeapon.Grounds.Length ).Select( i => Float( 1588 + i * 4 ) ).ToArray();
		for ( int i = 0; i < Locations; i++ ) weapon.LocationDamage[i] = Float( 2076 + i * 4 );
		var hidden = new List<string>();
		for ( int i = 0; i < HiddenBoneSlots; i++ )
			if ( Word( 216 + i * 2 ) is { Length: > 0 } bone ) hidden.Add( bone );
		weapon.HiddenBones = hidden.ToArray();
		for ( int i = 0; i < SoundSlots; i++ )
			if ( Word( 232 + i * 2 ) is { Length: > 0 } key ) weapon.AnimationSounds[key] = Word( 264 + i * 2 );
		return weapon;
	}
}
