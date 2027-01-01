using System;
using System.Collections.Generic;
using System.Linq;

namespace IWEngine.ModernWarfare2.Formats;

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
	public static string[] Grounds => ["default", "bark", "brick", "carpet", "cloth", "concrete", "dirt", "flesh", "foliage", "glass", "grass", "gravel", "ice", "metal", "mud", "paper", "plaster", "rock", "sand", "snow", "water", "wood", "asphalt", "ceramic", "plastic", "rubber", "cushion", "fruit", "paintedmetal", "riotshield", "slush"];
	public bool Segmented, BoltAction, CanAim, ClipOnly, Silenced;
	/// <summary>It shows warmth through its sight; it goes through armour; it can't be carried in both hands.</summary>
	public bool Thermal, PiercesArmor, OneHandOnly;
	/// <summary>What the left hand does when there's one in each.</summary>
	public string[] LeftAnimations = [];
	/// <summary>How far apart two of them are held.</summary>
	public float PairOffset;
	/// <summary>The streak that its bullets draw, or null.</summary>
	public ZoneTracer Tracer;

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
			(made.PiercesArmor, made.Thermal) = (pick( x => x.PiercesArmor ), pick( x => x.Thermal ));
		}
		return made;
	}
}

static class WeaponReader
{
	const int AnimationSlots = 37, HiddenBoneSlots = 32, SoundSlots = 16, Locations = 20, ModelSlots = 16;

	/// <summary>What makes a gun differ from others of its kind is in a first part, and what they share is in a second.</summary>
	public static ZoneWeapon Read( Zone zone, ZonePtr own )
	{
		if ( zone.Pointer( own.At( 8 ) ) is not { } w ) return new ZoneWeapon { Name = zone.String( own ) };
		int Int( int offset ) => (int)zone.U32( w.At( offset ) );
		bool Is( int offset ) => zone.U8( w.At( offset ) ) != 0;
		float Ms( int offset ) => Int( offset ) / 1000f;
		float OwnMs( int offset ) => (int)zone.U32( own.At( offset ) ) / 1000f;
		float Float( int offset ) => zone.F32( w.At( offset ) );
		float Share( int offset ) => Float( offset ) is > 0 and var share ? share : 1;
		string Text( ZonePtr at ) => zone.String( at ) is { Length: > 0 } text ? text : null;
		string ModelAt( ZonePtr at ) => zone.AssetAt<ZoneModel>( at )?.Name?.TrimStart( ',' );
		string Model( int offset ) => ModelAt( w.At( offset ) );
		string PictureAt( ZonePtr at ) => zone.AssetAt<ZoneMaterial>( at )?.Name?.TrimStart( ',' );
		string Picture( int offset ) => PictureAt( w.At( offset ) );
		string Effect( int offset ) => zone.AssetAt<ZoneEffect>( w.At( offset ) )?.Name?.TrimStart( ',' );
		// A sound is a pointer to its name
		string Sound( int offset ) => zone.Pointer( w.At( offset ) ) is { } name ? Text( name ) : null;
		// A pointer to a list, which weapons can share
		T[] List<T>( ZonePtr at, int count, int size, Func<ZonePtr, T> read ) => zone.Pointer( at ) is { } first ? Enumerable.Range( 0, count ).Select( i => read( first.At( i * size ) ) ).ToArray() : [];
		string[] Words( ZonePtr at, int count ) => List( at, count, 2, zone.Word );
		(float, float, float) Three( int offset ) => (Float( offset ), Float( offset + 4 ), Float( offset + 8 ));
		(float, float, float, float) Kick( int offset ) => (Float( offset ), Float( offset + 4 ), Float( offset + 8 ), Float( offset + 12 ));

		var views = List( w.At( 8 ), ModelSlots, Zone.Wide, ModelAt );
		var worlds = List( w.At( 736 ), ModelSlots, Zone.Wide, ModelAt );
		string[] all = List( own.At( 32 ), AnimationSlots, Zone.Wide, Text ), right = List( w.At( 24 ), AnimationSlots, Zone.Wide, Text ), left = List( w.At( 32 ), AnimationSlots, Zone.Wide, Text );
		var weapon = new ZoneWeapon
		{
			Name = zone.String( own ),
			Title = Text( own.At( 16 ) ),
			Mode = Text( w.At( 40 ) ),
			Other = Text( own.At( 80 ) ),
			ViewModel = views.FirstOrDefault(),
			Hands = Model( 16 ),
			WorldModel = worlds.FirstOrDefault(),
			KnifeModel = Model( 760 ),
			KnifeWorldModel = Model( 768 ),
			ViewModels = views,
			WorldModels = worlds,
			PlayerAnimation = Int( 80 ),
			Type = Int( 84 ),
			Class = Int( 88 ),
			Pierces = Int( 92 ),
			Impact = (int)zone.U32( own.At( 56 ) ),
			Inventory = Int( 96 ),
			FireType = Int( 100 ),
			PullSound = Sound( 176 ) ?? Sound( 168 ),
			FireSound = Sound( 184 ),
			FireSoundPlayer = Sound( 192 ),
			LoopSound = Sound( 200 ),
			LoopSoundPlayer = Sound( 208 ),
			StopSound = Sound( 216 ),
			StopSoundPlayer = Sound( 224 ),
			LastShotSound = Sound( 248 ) ?? Sound( 240 ),
			EmptySound = Sound( 264 ) ?? Sound( 256 ),
			SwipeSound = Sound( 280 ) ?? Sound( 272 ),
			StabSound = Sound( 288 ),
			RechamberSound = Sound( 312 ) ?? Sound( 304 ),
			ReloadSound = Sound( 328 ) ?? Sound( 320 ),
			ReloadEmptySound = Sound( 344 ) ?? Sound( 336 ),
			ReloadStartSound = Sound( 360 ) ?? Sound( 352 ),
			ReloadEndSound = Sound( 376 ) ?? Sound( 368 ),
			AltSound = Sound( 440 ) ?? Sound( 432 ),
			RaiseSound = Sound( 456 ) ?? Sound( 448 ),
			FirstRaiseSound = Sound( 472 ) ?? Sound( 464 ),
			ViewFlash = Effect( 112 ),
			WorldFlash = Effect( 120 ),
			ViewBrass = Effect( 512 ),
			WorldBrass = Effect( 520 ),
			ExplosionEffect = Effect( 1424 ),
			TrailEffect = Effect( 1488 ),
			RocketModel = Model( 752 ),
			ProjectileModel = Model( 1408 ),
			ExplosionType = Int( 1416 ),
			ExplosionSound = Sound( 1440 ),
			Icon = zone.AssetAt<ZoneMaterial>( w.At( 776 ) ),
			KillIcon = PictureAt( own.At( 96 ) ),
			ReticleCenter = Picture( 544 ),
			ReticleSide = Picture( 552 ),
			ReticleCenterSize = Int( 560 ),
			ReticleSideSize = Int( 564 ),
			ReticleGap = Int( 568 ),
			Scope = zone.AssetAt<ZoneMaterial>( w.At( 1104 ) ),
			ClipLook = Int( 820 ),
			StartAmmo = Int( 824 ),
			MaxAmmo = Int( 860 ),
			ClipSize = (int)zone.U32( own.At( 52 ) ),
			ShotCount = Int( 864 ),
			Damage = Int( 888 ),
			MeleeDamage = Int( 896 ),
			FarDamage = Int( 1872 ),
			FullDamageRange = Float( 1880 ),
			MaxRange = Float( 1884 ),
			FireDelay = Ms( 904 ),
			MeleeDelay = Ms( 908 ),
			ChargeDelay = Ms( 912 ),
			FireTime = OwnMs( 60 ),
			RechamberTime = Ms( 920 ),
			HoldTime = Ms( 932 ),
			MeleeTime = Ms( 940 ),
			ChargeTime = Ms( 944 ),
			ReloadTime = Ms( 948 ),
			ReloadEmptyTime = Ms( 956 ),
			ReloadStartTime = Ms( 964 ),
			ReloadEndTime = Ms( 972 ),
			DropTime = Ms( 976 ),
			RaiseTime = Ms( 980 ),
			FirstRaiseTime = Ms( 996 ),
			AltRaiseTime = OwnMs( 92 ),
			QuickDropTime = Ms( 988 ),
			QuickRaiseTime = Ms( 992 ),
			SprintInTime = Ms( 1008 ),
			SprintLoopTime = Ms( 1012 ),
			SprintOutTime = Ms( 1016 ),
			FuseTime = Ms( 1056 ),
			AimInTime = OwnMs( 44 ),
			AimOutTime = OwnMs( 48 ),
			AimFov = zone.F32( own.At( 40 ) ),
			HipSpreadMin = Float( 1168 ),
			HipSpreadMax = Float( 1180 ),
			AimSpread = Float( 1620 ),
			Idle = (Float( 1224 ), Float( 1232 )),
			AimIdle = (Float( 1220 ), Float( 1228 )),
			ProneOffset = Three( 660 ),
			CrawlOffset = Three( 672 ),
			CrawlTurn = Three( 684 ),
			CrawlRate = Share( 700 ),
			CrouchCalm = Share( 1236 ),
			ProneCalm = Share( 1240 ),
			CrouchSpreadMin = Float( 1172 ),
			CrouchSpreadMax = Float( 1184 ),
			ProneSpreadMin = Float( 1176 ),
			ProneSpreadMax = Float( 1188 ),
			MoveScale = Share( 1084 ),
			AimMoveScale = Share( 1088 ),
			SprintTimeScale = Share( 1092 ),
			BoltAction = Is( 2150 ),
			CanAim = Is( 2151 ),
			Cooks = Is( 2154 ),
			ClipOnly = Is( 2155 ),
			Segmented = Is( 2166 ),
			ReloadAmmoAdd = Int( 1328 ),
			Silenced = Is( 2168 ),
			Thermal = Is( 2179 ),
			PiercesArmor = Is( 2149 ),
			OneHandOnly = Is( 2163 ),
			ExplosionRadius = Int( 1348 ),
			ExplosionDamage = Int( 1356 ),
			ExplosionEdgeDamage = Int( 1360 ),
			ProjectileSpeed = Int( 1376 ),
			ProjectileLift = Int( 1380 ),
			AimKick = Kick( 1596 ),
			HipKick = Kick( 1664 ),
			BreaksOnTouch = Is( 2171 ),
			Spins = Is( 2176 ),
			PairOffset = Float( 1320 ),
			Tracer = zone.AssetAt<ZoneTracer>( w.At( 1928 ) ),
			Animations = Enumerable.Range( 0, AnimationSlots ).Select( i => all.ElementAtOrDefault( i ) ?? right.ElementAtOrDefault( i ) ).ToArray(),
			LeftAnimations = left,
			BounceAlong = List( w.At( 1472 ), ZoneWeapon.Grounds.Length, 4, zone.F32 ),
			BounceStraight = List( w.At( 1480 ), ZoneWeapon.Grounds.Length, 4, zone.F32 ),
			LocationDamage = List( w.At( 1904 ), Locations, 4, zone.F32 ),
			HiddenBones = Words( own.At( 24 ), HiddenBoneSlots ).Where( x => x.Length > 0 ).ToArray()
		};
		foreach ( var (key, sound) in Words( w.At( 48 ), SoundSlots ).Zip( Words( w.At( 56 ), SoundSlots ) ) ) if ( key.Length > 0 ) weapon.AnimationSounds[key] = sound;
		return weapon;
	}
}
