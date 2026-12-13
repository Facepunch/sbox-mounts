using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;
using UnrealEngine2.KillingFloor.Script;

namespace UnrealEngine2.KillingFloor.Weapons;

/// <summary>How a fire mode behaves, decided from the UnrealScript fire class's ancestry.</summary>
public enum FireKind
{
	/// <summary>No fire mode (KF's <c>NoFire</c>).</summary>
	None,
	/// <summary>Instant-hit bullets (<c>InstantFire</c>, <c>KFFire</c>, <c>KFHighROFFire</c>).</summary>
	Hitscan,
	/// <summary>Several instant pellets per shot (a <c>KFShotgunFire</c> spawning <c>ShotgunBullet</c>s).</summary>
	Pellets,
	/// <summary>A held stream of short-lived projectiles (flamethrower <c>FlameTendril</c>, BlowerThrower bile).</summary>
	Flame,
	/// <summary>A flying projectile (grenades, rockets, arrows, blades, darts).</summary>
	Projectile,
	/// <summary>A thrown grenade (<c>FragFire</c>).</summary>
	Throw,
	/// <summary>A melee swing (<c>KFMeleeFire</c>).</summary>
	Melee,
	/// <summary>The Med-Syringe (<c>SyringeFire</c>; the alt fire heals yourself).</summary>
	Heal,
	/// <summary>The welder (<c>WeldFire</c>/<c>UnWeldFire</c>).</summary>
	Weld,
}

/// <summary>A projectile class's defaults, in Unreal units.</summary>
public sealed record ProjectileInfo
{
	public string ClassName { get; init; }
	/// <summary>KF effect class trailing the shot (<c>FlameTrailEmitterClass</c>; FlameTendril's hard-coded FlameThrowerFlameB).</summary>
	public string TrailEffect { get; init; }
	/// <summary>KF effect class spawned where it hits (<c>ExplosionEmitter</c>).</summary>
	public string ImpactEffect { get; init; }
	public string MeshPath { get; init; }
	public float Speed { get; init; }
	public float Damage { get; init; }
	public float ImpactDamage { get; init; }
	public float DamageRadius { get; init; }
	public bool Falling { get; init; }
	/// <summary>Within this distance of where it was fired the shell is a dud: impact damage only (KF's ArmDistSquared, square-rooted).</summary>
	public float ArmDistance { get; init; }
	public float Fuse { get; init; }
	public float LifeSpan { get; init; }
	public float Heal { get; init; }
	public string ExplosionSound { get; init; }
	public string FlightSound { get; init; }
	/// <summary>
	/// Bolts and bullets that pass through Zeds (M99, crossbow, buzzsaw bow): they never explode, and lose a fifth of
	/// their damage per body hit. In KF these classes override <c>Explode</c> to do nothing and keep the stock
	/// <c>Projectile.DamageRadius</c>, which is therefore ignored here.
	/// </summary>
	public bool Penetrates { get; init; }
	/// <summary>Its damage type sets Zeds alight (<c>bDealBurningDamage</c>: flamethrower, Husk gun, flare revolver...).</summary>
	public bool Burns { get; init; }
	/// <summary>
	/// How hard its blast pushes physics objects, 0-1: KF's <c>MomentumTransfer</c> over 50000, so every explosive
	/// (50000 and up) pushes fully and Bloat bile (2000) barely does.
	/// </summary>
	public float Push { get; init; } = 1;
	/// <summary>Times a buzzsaw blade bounces off walls (MaxBounces).</summary>
	public int Bounces { get; init; }
	/// <summary>Pipe bomb: a proximity mine that triggers on Zeds within this radius (DetectionRadius), or 0.</summary>
	public float ProximityRadius { get; init; }
	/// <summary>Pipe bomb: seconds after it settles before it arms (ArmingCountDown).</summary>
	public float ArmDelay { get; init; }
	/// <summary>Pipe bomb: warning beeps before it goes off (Countdown).</summary>
	public int Countdown { get; init; }
	public string BeepSound { get; init; }
}

/// <summary>One fire mode of a weapon, read from its <c>FireModeClass</c>.</summary>
public sealed record FireInfo
{
	public string ClassName { get; init; }
	public FireKind Kind { get; init; }
	public float FireRate { get; init; }
	public float DamageMin { get; init; }
	public float DamageMax { get; init; }
	/// <summary>Spread cone half-angle in degrees.</summary>
	public float SpreadDegrees { get; init; }
	public int Pellets { get; init; } = 1;
	public int AmmoPerFire { get; init; } = 1;
	public bool Automatic { get; init; }
	public float Range { get; init; }
	/// <summary>
	/// Seconds from the action starting until it lands: a melee swing's DamagedelayMin, a syringe's InjectDelay, or
	/// the pipe bomb's ProjectileSpawnDelay (it leaves the hand partway through the toss).
	/// </summary>
	public float HitDelay { get; init; }
	/// <summary>False when the fire class sets <c>FlashEmitterClass=None</c> (the pipe bomb toss).</summary>
	public bool MuzzleFlash { get; init; } = true;
	public string Sound { get; init; }
	public string DrySound { get; init; }
	/// <summary>
	/// Held fire that runs while the button is down (a <c>FireLoopAnim</c> set by the fire class itself: chainsaw,
	/// flamethrower, BlowerThrower): a start sound, a looping sound and an end sound instead of a sound per shot.
	/// </summary>
	public bool Continuous { get; init; }
	/// <summary>
	/// The clip looped while the trigger is held (<c>FireLoopAnim</c>), and its aimed version: held fire, and the
	/// automatic rifles and SMGs of <c>KFHighROFFire</c>, which loop their clip and sound instead of playing them per shot.
	/// </summary>
	public string LoopAnim { get; init; }
	public string LoopAimedAnim { get; init; }
	public string StartSound { get; init; }
	public string LoopSound { get; init; }
	public string EndSound { get; init; }
	/// <summary>Random extra damage per hit, 0 to this minus one (MaxAdditionalDamage).</summary>
	public float ExtraDamage { get; init; }
	/// <summary>Bullets that set Zeds alight (Trenchgun dragon's breath, incendiary MAC-10).</summary>
	public bool Burns { get; init; }
	public string Anim { get; init; }
	public string AimedAnim { get; init; }
	/// <summary>Random swing animations of melee weapons.</summary>
	public string[] AlternateAnims { get; init; } = [];
	/// <summary>Dual pistols: the left gun's shot (<c>FireAnim2</c>/<c>FireAimedAnim2</c>). KF alternates hands every shot.</summary>
	public string AnimLeft { get; init; }
	public string AimedAnimLeft { get; init; }
	/// <summary>The bone spent casings leave from (the fire class's <c>ShellEjectBoneName</c>).</summary>
	public string ShellBone { get; init; }
	public ProjectileInfo Projectile { get; init; }
	public bool UsesSecondaryAmmo { get; init; }
	/// <summary>
	/// The Husk gun's charge (<c>HuskGunFire</c>, <c>bFireOnRelease</c>): seconds of holding for a full charge
	/// (<c>MaxChargeTime</c>), or 0 for modes that fire on the press.
	/// </summary>
	public float MaxChargeTime { get; init; }
	/// <summary>Charged modes: the shot of a short hold (<c>WeakProjectileClass</c>) and of a long one (<c>StrongProjectileClass</c>).</summary>
	public ProjectileInfo WeakProjectile { get; init; }
	public ProjectileInfo StrongProjectile { get; init; }
	/// <summary>Charged modes: looped while charging (<c>AmbientChargeUpSoundRef</c>), then once fully charged (<c>AmbientFireSoundRef</c>).</summary>
	public string ChargeSound { get; init; }
	public string ChargedSound { get; init; }
}

/// <summary>Everything the mount needs to build one Killing Floor weapon, resolved from <c>KFMod</c>'s script defaults.</summary>
public sealed record WeaponInfo
{
	public string ClassName { get; init; }
	public string Title { get; init; }
	public string Description { get; init; }
	public int Group { get; init; }
	/// <summary>The inventory slot, from 0 (key 1), laid out like the Sandbox game's own weapons (see <see cref="WeaponCatalog"/>).</summary>
	public int Slot { get; init; }
	/// <summary>Order within the slot: KF's <c>GroupOffset</c>.</summary>
	public int SlotOrder { get; init; }
	public int Cost { get; init; }
	public float Weight { get; init; }

	public string ViewMesh { get; init; }
	public (string Ref, string Type)[] ViewSkins { get; init; } = [];
	public int SleeveSlot { get; init; } = 1;
	/// <summary>
	/// The scope lens slot (<c>lenseMaterialID</c>), or -1. KF renders the scope view into it while zoomed and otherwise
	/// shows the reflective <c>ScriptedTextureFallbackRef</c>, which is already the slot's skin.
	/// </summary>
	public int LensSlot { get; init; } = -1;
	/// <summary>KF's <c>PlayerViewOffset</c>, in Unreal units (X forward, Y right, Z up).</summary>
	public Vector3 ViewOffset { get; init; }
	public float DisplayFov { get; init; } = 90;
	public float IronSightFov { get; init; }
	/// <summary>The weapon's display FOV while aiming (<c>ZoomedDisplayFOV</c>), reached over <see cref="ZoomTime"/> seconds.</summary>
	public float ZoomedDisplayFov { get; init; }
	/// <summary>The scope overlay FinalBlend (<c>ZoomMatRef</c>): the M99's and the crossbow's.</summary>
	public string ScopeOverlayRef { get; init; }
	public float ZoomTime { get; init; } = 0.25f;
	/// <summary>KF's <c>ZoomInRotation</c> (pitch, yaw, roll in degrees): a tilt the gun passes through while raising the sights.</summary>
	public Angles ZoomInRotation { get; init; }
	public bool HasAimingMode { get; init; }
	/// <summary>The viewmodel bone shots leave from (<c>FlashBoneName</c>), and the left gun's on dual pistols (<c>altFlashBoneName</c>).</summary>
	public string MuzzleBone { get; init; } = "tip";
	public string AltMuzzleBone { get; init; }

	public string WorldMesh { get; init; }
	public (string Ref, string Type)[] WorldSkins { get; init; } = [];
	public string ThirdPersonAnimKey { get; init; }
	public string HoldType { get; init; }

	public string PickupMesh { get; init; }
	/// <summary>The pickup class's <c>Skins</c>: how the Golden and Neon guns colour the shared pickup mesh.</summary>
	public (string Ref, string Type)[] PickupSkins { get; init; } = [];
	public string PickupSound { get; init; }
	public string SelectSound { get; init; }
	/// <summary>A sound the weapon loops while held (the chainsaw's idling motor, the attachment's AmbientSoundRef).</summary>
	public string IdleSound { get; init; }
	/// <summary>The attachment's ambient volume, 0-1 (UE2 <c>SoundVolume</c>, 0-255, default 128).</summary>
	public float IdleVolume { get; init; } = 1;
	/// <summary>The HUD weapon-select image (<c>SelectedHudImageRef</c> / <c>SelectedHudImage</c>), as <c>Package.Group.Name</c>.</summary>
	public string HudIcon { get; init; }

	public string SelectAnim { get; init; } = "Select";
	public string PutDownAnim { get; init; } = "PutDown";
	public string IdleAnim { get; init; } = "Idle";
	public string IdleAimAnim { get; init; } = "Idle_Iron";
	public string ReloadAnim { get; init; } = "Reload";
	public float ReloadTime { get; init; }
	public bool IncrementalReload { get; init; }
	public int MagCapacity { get; init; }

	public string AmmoClass { get; init; }
	public string AmmoTitle { get; init; }
	public int MaxAmmo { get; init; }
	public int InitialAmmo { get; init; }
	public string AltAmmoClass { get; init; }
	public int AltMaxAmmo { get; init; }

	public float HealAmount { get; init; }
	public float Range { get; init; }

	public FireInfo Primary { get; init; }
	public FireInfo Secondary { get; init; }

	/// <summary>True when the right mouse button fires a second mode rather than raising the iron sights.</summary>
	public bool HasAltFire => Secondary is { Kind: not FireKind.None };
	public bool IsMelee => Primary?.Kind == FireKind.Melee;
}

/// <summary>
/// Builds <see cref="WeaponInfo"/> for every concrete <c>KFWeapon</c> subclass in the shipped UnrealScript.
/// Gold, Camo and Neon editions are separate classes in KF, so they become separate weapons here too.
/// </summary>
internal static class WeaponCatalog
{
	/// <summary>Concrete KFWeapon subclasses that aren't real inventory: story-mode duplicates, AI/test classes and unused legacy weapons.</summary>
	static readonly HashSet<string> Excluded = new( StringComparer.OrdinalIgnoreCase )
	{
		"BullpupDM", "BullpupSP", "DualiesDM", "CrossbowSP", "LAWDM", "WinchesterDM",
		"Dummy_JoggingWeapon", "FakeSyringe", "KF_PawnWelder", "KFMedicGun", "KFMeleeGun", "Claws", "MachinePistol", "StunNade",
		// The hand grenade isn't wanted as a separate weapon.
		"Frag",
	};

	/// <summary>KF third-person animation sets (the attachment's <c>IdleWeaponAnim</c>) mapped to s&amp;box hold types.</summary>
	static readonly Dictionary<string, string> HoldTypes = new( StringComparer.OrdinalIgnoreCase )
	{
		["Idle_Single9mm"] = WeaponHolds.Pistol,
		["Idle_Dual9mm"] = WeaponHolds.DualPistols,
		["Idle_MP5"] = WeaponHolds.Smg,
		["Idle_MP7"] = WeaponHolds.Smg,
		["Idle_Kriss"] = WeaponHolds.Smg,
		["Idle_Mac10"] = WeaponHolds.Smg,
		["Idle_Thompson"] = WeaponHolds.Smg,
		["Idle_IJC_spThompson_Drum"] = WeaponHolds.Smg,
		["Idle_Bullpup"] = WeaponHolds.Rifle,
		["Idle_AK47"] = WeaponHolds.Rifle,
		["Idle_M4"] = WeaponHolds.Rifle,
		["Idle_M4203"] = WeaponHolds.Rifle,
		["Idle_SCAR"] = WeaponHolds.Rifle,
		["Idle_M14"] = WeaponHolds.Rifle,
		["Idle_Winchester"] = WeaponHolds.Rifle,
		["Idle_Crossbow"] = WeaponHolds.Rifle,
		["Idle_Cheetah"] = WeaponHolds.Rifle,
		["Idle_Flamethrower"] = WeaponHolds.Rifle,
		["Idle_IJC_BlowerThrower"] = WeaponHolds.Rifle,
		["Idle_ZED"] = WeaponHolds.Rifle,
		["Idle_M79"] = WeaponHolds.Rifle,
		["Idle_M32_MGL"] = WeaponHolds.Rifle,
		// The AA12 is a box-magazine automatic held like a rifle, so it uses the rifle set rather than the pump shotgun's.
		["Idle_AA12"] = WeaponHolds.Rifle,
		["Idle_Shotgun"] = WeaponHolds.Shotgun,
		["Idle_HuntingShotgun"] = WeaponHolds.Shotgun,
		["Idle_LAW"] = WeaponHolds.Shoulder,
		["Idle_HuskGun"] = WeaponHolds.Shoulder,
		["Idle_IJC_SealSqueal"] = WeaponHolds.Shoulder,
		["Idle_Knife"] = WeaponHolds.Knife,
		["Idle_Pipe"] = WeaponHolds.Melee,
		["Idle_Axe"] = WeaponHolds.MeleeTwoHanded,
		["Idle_Katana"] = WeaponHolds.MeleeTwoHanded,
		["Idle_Chainsaw"] = WeaponHolds.MeleeTwoHanded,
		["Idle_PipeBomb"] = WeaponHolds.Throwable,
		["Idle_Syringe"] = WeaponHolds.Item,
	};

	public static List<WeaponInfo> Build( ScriptClasses classes )
	{
		var result = new List<WeaponInfo>();
		foreach ( var name in classes.Names.OrderBy( n => n, StringComparer.OrdinalIgnoreCase ) )
		{
			if ( Excluded.Contains( name ) ) continue;
			var weapon = classes.Get( name );
			if ( weapon is null || weapon.IsAbstract || weapon.Package != "KFMod" || !classes.IsA( name, "KFWeapon" ) || name.Equals( "KFWeapon", StringComparison.OrdinalIgnoreCase ) ) continue;
			try
			{
				if ( Describe( classes, weapon ) is { ViewMesh: not null } info ) result.Add( info );
			}
			catch ( Exception e )
			{
				Log.Warning( $"Killing Floor: skipped weapon {name}: {e.Message}" );
			}
		}
		return result;
	}

	static WeaponInfo Describe( ScriptClasses classes, ScriptClass weapon )
	{
		var attachment = classes.Get( weapon.ObjectRef( "AttachmentClass" ) );
		var pickup = classes.Get( weapon.ObjectRef( "PickupClass" ) );
		var primary = Fire( classes, weapon, weapon.ObjectRef( "FireModeClass(0)" ) );
		var secondary = Fire( classes, weapon, weapon.ObjectRef( "FireModeClass(1)" ) );
		var ammo = classes.Get( primary?.ClassName is { } f0 ? classes.Get( f0 )?.ObjectRef( "AmmoClass" ) : null );
		var altAmmo = classes.Get( secondary?.ClassName is { } f1 ? classes.Get( f1 )?.ObjectRef( "AmmoClass" ) : null );
		if ( altAmmo is not null && ammo is not null && altAmmo.Name == ammo.Name ) altAmmo = null;
		var animKey = attachment?.String( "IdleWeaponAnim" );
		var offset = weapon.Struct( "PlayerViewOffset" );
		var holdType = HoldTypeFor( animKey, primary );

		return new WeaponInfo
		{
			ClassName = weapon.Name,
			Title = weapon.String( "ItemName" ) ?? pickup?.String( "ItemName" ) ?? weapon.Name,
			Description = weapon.String( "Description" ),
			Group = weapon.Int( "InventoryGroup", 3 ),
			Slot = SlotFor( weapon, primary, holdType ),
			SlotOrder = weapon.Int( "GroupOffset", 0 ),
			Cost = pickup?.Int( "Cost" ) ?? 0,
			Weight = weapon.Float( "Weight" ),

			ViewMesh = GameMount.ModelPath( MeshOf( weapon ) ),
			ViewSkins = Skins( weapon ),
			SleeveSlot = weapon.Int( "SleeveNum", 1 ),
			LensSlot = weapon.Raw( "ScriptedTextureFallbackRef" ) is null ? -1 : weapon.Int( "lenseMaterialID", -1 ),
			ViewOffset = new Vector3( Num( offset, "X" ), Num( offset, "Y" ), Num( offset, "Z" ) ),
			DisplayFov = weapon.Float( "StandardDisplayFOV", weapon.Float( "DisplayFOV", 90 ) ),
			IronSightFov = weapon.Float( "PlayerIronSightFOV", 0 ),
			ZoomedDisplayFov = weapon.Float( "ZoomedDisplayFOV", 0 ),
			ScopeOverlayRef = weapon.ObjectRef( "ZoomMatRef" ),
			ZoomTime = weapon.Float( "ZoomTime", 0.25f ),
			ZoomInRotation = weapon.Struct( "ZoomInRotation" ) is var zoomRot
				? new Angles( Num( zoomRot, "Pitch" ), Num( zoomRot, "Yaw" ), Num( zoomRot, "Roll" ) ) * (360f / 65536f) : default,
			HasAimingMode = weapon.Bool( "bHasAimingMode" ),
			MuzzleBone = weapon.String( "FlashBoneName" ) ?? "tip",
			AltMuzzleBone = weapon.String( "altFlashBoneName" ),

			WorldMesh = attachment is null ? null : GameMount.ModelPath( MeshOf( attachment ) ),
			WorldSkins = attachment is null ? [] : Skins( attachment ),
			ThirdPersonAnimKey = animKey,
			HoldType = holdType,

			PickupMesh = pickup is null ? null : GameMount.ModelPath( pickup.ObjectRef( "StaticMeshRef" ) ?? pickup.ObjectRef( "StaticMesh" ) ),
			PickupSkins = pickup is null ? [] : Skins( pickup ),
			PickupSound = GameMount.SoundPath( pickup?.ObjectRef( "PickupSoundRef" ) ?? pickup?.ObjectRef( "PickupSound" ) ),
			SelectSound = GameMount.SoundPath( weapon.ObjectRef( "SelectSoundRef" ) ?? weapon.ObjectRef( "SelectSound" ) ),
			IdleSound = GameMount.SoundPath( attachment?.ObjectRef( "AmbientSoundRef" ) ),
			IdleVolume = Math.Clamp( (attachment?.Int( "SoundVolume", 128 ) ?? 128) / 255f, 0, 1 ),
			HudIcon = weapon.ObjectRef( "SelectedHudImageRef" ) ?? weapon.ObjectRef( "SelectedHudImage" ),

			SelectAnim = weapon.String( "SelectAnim" ) ?? "Select",
			PutDownAnim = weapon.String( "PutDownAnim" ) ?? "PutDown",
			IdleAnim = weapon.String( "IdleAnim" ) ?? "Idle",
			IdleAimAnim = weapon.String( "IdleAimAnim" ) ?? "Idle_Iron",
			ReloadAnim = weapon.String( "ReloadAnim" ) ?? "Reload",
			ReloadTime = weapon.Float( "ReloadRate", 2 ),
			IncrementalReload = weapon.Bool( "bHoldToReload" ),
			MagCapacity = weapon.Int( "MagCapacity", 0 ),

			AmmoClass = ammo?.Name,
			AmmoTitle = ammo?.String( "ItemName" ) ?? pickup?.String( "AmmoItemName" ),
			MaxAmmo = ammo?.Int( "MaxAmmo", 0 ) ?? 0,
			InitialAmmo = ammo?.Int( "InitialAmount", 0 ) ?? 0,
			AltAmmoClass = altAmmo?.Name,
			AltMaxAmmo = altAmmo?.Int( "MaxAmmo", 0 ) ?? 0,

			HealAmount = weapon.Float( "HealBoostAmount", 0 ),
			Range = weapon.Float( "weaponRange", 0 ),

			Primary = primary,
			Secondary = secondary is null ? null : secondary with { UsesSecondaryAmmo = altAmmo is not null },
		};
	}

	static string MeshOf( ScriptClass c ) => c.ObjectRef( "MeshRef" ) ?? c.ObjectRef( "Mesh" );

	/// <summary>Material overrides per slot: <c>SkinRefs(n)</c> (loaded dynamically by KF) win over <c>Skins(n)</c>.</summary>
	static (string Ref, string Type)[] Skins( ScriptClass c )
	{
		var refs = c.Elements( "SkinRefs", 8 );
		var skins = c.Elements( "Skins", 8 );
		int count = Math.Max( refs.Length, skins.Length );
		var result = new (string, string)[count];
		for ( int i = 0; i < count; i++ )
		{
			if ( i < refs.Length && ScriptClass.ParseObject( refs[i] ) is { } r ) result[i] = (r, null);
			else if ( i < skins.Length && ScriptClass.ParseObject( skins[i] ) is { } s ) result[i] = (s, ScriptClass.ParseObjectType( skins[i] ));
		}
		return result;
	}

	static string HoldTypeFor( string animKey, FireInfo primary )
	{
		// Grenades and tools reuse rifle/syringe third-person sets in KF; s&box has dedicated holds for them.
		switch ( primary?.Kind )
		{
			case FireKind.Throw: return WeaponHolds.Throwable;
			case FireKind.Weld: return WeaponHolds.Tool;
			case FireKind.Heal: return WeaponHolds.Item;
		}
		if ( animKey is not null && HoldTypes.TryGetValue( animKey, out var hold ) ) return hold;
		return primary?.Kind == FireKind.Melee ? WeaponHolds.Melee : WeaponHolds.Rifle;
	}

	/// <summary>
	/// The Sandbox game's slot layout (its crowbar, pistols, SMG/rifle, shotgun/sniper and grenade/RPG): 1 melee and
	/// tools, 2 pistols, 3 automatic weapons and flamethrowers, 4 shotguns and rifles, 5 explosives. KF's own
	/// <c>InventoryGroup</c> mixes these (the chainsaw is in group 4 with the LAW).
	/// </summary>
	static int SlotFor( ScriptClass weapon, FireInfo primary, string holdType )
	{
		// Sandbox's slot indexes: 0 is the 1 key. Tools sit on the 6 key, as Sandbox's camera does.
		const int Melee = 0, Pistol = 1, Automatic = 2, Rifle = 3, Explosive = 4, Tool = 5;
		switch ( primary?.Kind )
		{
			case FireKind.Heal or FireKind.Weld: return Tool;
			case FireKind.Melee or null: return Melee;
			case FireKind.Throw: return Explosive;
			case FireKind.Flame: return Automatic;
		}
		if ( holdType is WeaponHolds.Pistol or WeaponHolds.DualPistols ) return Pistol;
		if ( primary.Kind == FireKind.Pellets || primary.Pellets > 1 ) return Rifle;
		// Grenades, rockets, the Husk gun and the pipe bomb; bolts that go through Zeds are rifles.
		if ( primary.Kind == FireKind.Projectile && primary.Projectile is { Penetrates: false } ) return Explosive;
		return primary.Automatic ? Automatic : Rifle;
	}

	static float Num( Dictionary<string, string> s, string key ) => s.TryGetValue( key, out var v ) ? ScriptClass.ParseFloat( v, 0 ) : 0;

	static FireInfo Fire( ScriptClasses classes, ScriptClass weapon, string fireClass )
	{
		var fire = classes.Get( fireClass );
		if ( fire is null || fire.Name.Equals( "NoFire", StringComparison.OrdinalIgnoreCase ) ) return null;
		// Fire modes that only toggle the flashlight (the pistols', shotguns' and Vlad's alt fire, all firing
		// FlashlightAmmo): no fire mode, so right-click aims instead and nothing flashes.
		if ( fire.ObjectRef( "AmmoClass" )?.EndsWith( "FlashlightAmmo", StringComparison.OrdinalIgnoreCase ) == true
			|| classes.IsA( fire.Name, "SingleALTFire" ) || classes.IsA( fire.Name, "ShotgunLightFire" ) ) return null;
		var projectileClass = classes.Get( fire.ObjectRef( "ProjectileClass" ) );
		var kind = classes.IsA( fire.Name, "SyringeFire" ) || classes.IsA( fire.Name, "SyringeAltFire" ) ? FireKind.Heal
			: classes.IsA( fire.Name, "WeldFire" ) ? FireKind.Weld
			: classes.IsA( fire.Name, "KFMeleeFire" ) ? FireKind.Melee
			: classes.IsA( fire.Name, "FragFire" ) ? FireKind.Throw
			: projectileClass is null ? (classes.IsA( fire.Name, "InstantFire" ) ? FireKind.Hitscan : FireKind.None)
			: classes.IsA( projectileClass.Name, "FlameTendril" ) || classes.IsA( projectileClass.Name, "BlowerBileProjectile" ) ? FireKind.Flame
			// Vlad's nails are visible, bouncing projectiles; other ShotgunBullets are invisible pellets.
			: classes.IsA( projectileClass.Name, "ShotgunBullet" ) && !classes.IsA( projectileClass.Name, "NailGunProjectile" ) ? FireKind.Pellets
			: FireKind.Projectile;
		if ( kind == FireKind.None ) return null;

		// InstantFire spread is a direction offset; projectile fire spread is in rotator units (65536 per turn).
		float spread = fire.Float( "Spread", 0 );
		float spreadDegrees = kind == FireKind.Hitscan ? MathF.Atan( spread ) * (180f / MathF.PI) : spread * (360f / 65536f);
		var fireAnims = fire.Elements( "FireAnims", 8 ).Select( ScriptClass.Unquote ).Where( a => !string.IsNullOrEmpty( a ) ).ToList();
		// Engine.WeaponFire defaults FireLoopAnim to "FireLoop" for every fire class; only a KF class setting its own
		// (ChainsawFire, FlameBurstFire, BlowerThrowerFire) holds fire.
		bool ownLoop = fire.String( "FireLoopAnim" ) is { Length: > 0 } && fire.Definer( "FireLoopAnim" ) is { Package: not "Engine" };
		bool continuous = ownLoop && kind is FireKind.Melee or FireKind.Flame;
		// KFHighROFFire automatics loop one sound while the trigger is held and end it with a tail (FireLoop state),
		// rather than playing a sound per bullet.
		bool highRof = !continuous && classes.IsA( fire.Name, "KFHighROFFire" ) && !fire.Bool( "bWaitForRelease" ) && fire.ObjectRef( "AmbientFireSoundRef" ) is not null;
		// Instant fire names its damage type on the fire class; pellets on the ShotgunBullet they spawn.
		bool burns = Burning( classes, kind == FireKind.Pellets ? projectileClass?.ObjectRef( "MyDamageType" ) : fire.ObjectRef( "DamageType" ) );
		string loopSound = GameMount.SoundPath( fire.ObjectRef( "AmbientFireSoundRef" ) );

		return new FireInfo
		{
			ClassName = fire.Name,
			Kind = kind,
			FireRate = fire.Float( "FireRate", 0.5f ),
			DamageMin = kind == FireKind.Melee ? fire.Float( "MeleeDamage", 20 ) : fire.Float( "DamageMin", 0 ),
			DamageMax = kind == FireKind.Melee ? fire.Float( "MeleeDamage", 20 ) : fire.Float( "DamageMax", 0 ),
			SpreadDegrees = spreadDegrees,
			Pellets = Math.Max( fire.Int( "ProjPerFire", 1 ), 1 ),
			AmmoPerFire = Math.Max( fire.Int( "AmmoPerFire", 1 ), 0 ),
			// KF fires continuously unless the mode waits for the trigger to be released. Melee keeps swinging while held
			// (KF turned bWaitForRelease off for its blades "to allow Auto Fire again"); FireRate paces the swings.
			Automatic = continuous || kind == FireKind.Melee || (!fire.Bool( "bWaitForRelease" ) && kind is not FireKind.Throw),
			Continuous = continuous,
			StartSound = continuous ? GameMount.SoundPath( fire.ObjectRef( "FireStartSoundRef" ) ) : null,
			LoopSound = continuous || highRof ? loopSound : null,
			EndSound = continuous || highRof ? GameMount.SoundPath( fire.ObjectRef( "FireEndSoundRef" ) ) : null,
			LoopAnim = continuous || highRof ? fire.String( "FireLoopAnim" ) : null,
			LoopAimedAnim = highRof ? fire.String( "FireLoopAimedAnim" ) : null,
			ExtraDamage = kind == FireKind.Melee ? fire.Float( "MaxAdditionalDamage", 0 ) : 0,
			Burns = burns && kind is FireKind.Hitscan or FireKind.Pellets,
			// The chainsaw's own weaponRange (150) is longer than the melee fire class default it inherits (70).
			Range = continuous && kind == FireKind.Melee ? weapon.Float( "weaponRange", 70 )
				: kind == FireKind.Melee ? fire.Float( "weaponRange", weapon.Float( "weaponRange", 70 ) )
				: kind == FireKind.Heal ? fire.Float( "HealeeRange", weapon.Float( "weaponRange", 90 ) )
				: fire.Float( "TraceRange", 10000 ),
			HitDelay = continuous ? 0 : kind == FireKind.Melee ? fire.Float( "DamagedelayMin", 0.3f ) : kind == FireKind.Heal ? fire.Float( "InjectDelay", 0.3f )
				: fire.Float( "ProjectileSpawnDelay", 0 ),
			MuzzleFlash = !string.Equals( fire.Raw( "FlashEmitterClass" )?.Trim(), "none", StringComparison.OrdinalIgnoreCase ),
			Sound = continuous || highRof ? null : GameMount.SoundPath( fire.ObjectRef( "FireSoundRef" ) ?? fire.ObjectRef( "FireSound" ) ),
			DrySound = GameMount.SoundPath( fire.ObjectRef( "NoAmmoSoundRef" ) ?? fire.ObjectRef( "NoAmmoSound" ) ),
			Anim = continuous ? fire.String( "FireLoopAnim" ) : fire.String( "FireAnim" ) is { Length: > 0 } a ? a : "Fire",
			AimedAnim = fire.String( "FireAimedAnim" ),
			AlternateAnims = [.. fireAnims],
			AnimLeft = fire.String( "FireAnim2" ),
			AimedAnimLeft = fire.String( "FireAimedAnim2" ),
			ShellBone = fire.String( "ShellEjectBoneName" ),
			MaxChargeTime = fire.Bool( "bFireOnRelease" ) ? fire.Float( "MaxChargeTime", 0 ) : 0,
			WeakProjectile = classes.Get( fire.ObjectRef( "WeakProjectileClass" ) ) is { } weak ? Projectile( classes, weak ) : null,
			StrongProjectile = classes.Get( fire.ObjectRef( "StrongProjectileClass" ) ) is { } strong ? Projectile( classes, strong ) : null,
			ChargeSound = GameMount.SoundPath( fire.ObjectRef( "AmbientChargeUpSoundRef" ) ),
			ChargedSound = fire.Bool( "bFireOnRelease" ) ? GameMount.SoundPath( fire.ObjectRef( "AmbientFireSoundRef" ) ) : null,
			Projectile = projectileClass is null || kind is FireKind.Pellets ? null
				// FragFire sets the grenade's speed when it is thrown (mHoldSpeedMin for a tap, more when held), not from the projectile.
				: kind == FireKind.Throw ? Projectile( classes, projectileClass ) with { Speed = fire.Float( "mHoldSpeedMin", 850 ) }
				: Projectile( classes, projectileClass ),
		} is var info && kind == FireKind.Pellets
			? info with { DamageMin = projectileClass.Float( "Damage", 10 ), DamageMax = projectileClass.Float( "Damage", 10 ) }
			: info;
	}

	/// <summary>True for KF damage types that set Zeds on fire (<c>KFWeaponDamageType.bDealBurningDamage</c>).</summary>
	static bool Burning( ScriptClasses classes, string damageType ) => classes.Get( damageType )?.Bool( "bDealBurningDamage" ) ?? false;

	/// <summary>
	/// A projectile class used by a Zed rather than a weapon (the Bloat's <c>KFBloatVomit</c>), or null if the install
	/// doesn't have it. Its <c>ImpactSound</c> stands in for an explosion sound.
	/// </summary>
	internal static ProjectileInfo ZedProjectile( ScriptClasses classes, string className )
	{
		if ( classes.Get( className ) is not { } p ) return null;
		var info = Projectile( classes, p );
		return info.ExplosionSound is not null ? info : info with { ExplosionSound = GameMount.SoundPath( p.ObjectRef( "ImpactSound" ) ) };
	}

	/// <summary>
	/// Effects KF projectiles spawn in script (<c>PostBeginPlay</c>/<c>Explode</c>) rather than naming in a default:
	/// the trail they fly with and the burst where they explode. Looked up from the class up its parents, so the M32
	/// and M203 grenades share the M79's.
	/// </summary>
	static readonly Dictionary<string, (string Trail, string Impact)> ScriptedEffects = new( StringComparer.OrdinalIgnoreCase )
	{
		["LAWProj"] = ("PanzerfaustTrail", "KFMod.LawExplosion"),
		["M79GrenadeProjectile"] = ("PanzerfaustTrail", "KFMod.KFNadeLExplosion"),
		["PipeBombProjectile"] = (null, "KFMod.KFNadeLExplosion"),
		["SeekerSixRocketProjectile"] = ("SeekerSixRocketTrailX", "KFMod.SeekerSixExplosionEmitter"),
		["HuskGunProjectile"] = ("FlameThrowerFlame", null),
		["FlareRevolverProjectile"] = (null, null),
		["ZEDGunProjectile"] = (null, null),
		["ZEDMKIIPrimaryProjectile"] = (null, null),
		["CrossbuzzsawBlade"] = ("CrossbuzzsawTracer", null),
		["CrossbowArrow"] = ("KFArrowTracer", null),
		["M99Bullet"] = ("KFArrowTracer", null),
		["SealSquealProjectile"] = ("NailGunTracer", null),
		["NailGunProjectile"] = ("NailGunTracer", null),
		["BlowerBileProjectile"] = ("BlowerThrowerPrimaryEmitter", null),
	};

	static (string Trail, string Impact) ScriptedEffectsOf( ScriptClass p )
	{
		for ( var c = p; c is not null; c = c.Parent )
			if ( ScriptedEffects.TryGetValue( c.Name, out var effects ) ) return effects;
		return default;
	}

	static ProjectileInfo Projectile( ScriptClasses classes, ScriptClass p )
	{
		// Classes that never set DamageRadius themselves inherit Engine.Projectile's 220 but don't explode in KF.
		bool stockRadius = p.Definer( "DamageRadius" ) is { Package: "Engine", Name: "Projectile" };
		bool nail = classes.IsA( p.Name, "NailGunProjectile" );
		bool penetrates = nail || stockRadius && p.Float( "HealBoostAmount", 0 ) <= 0 && p.Float( "Damage", 0 ) > 0;
		var scripted = ScriptedEffectsOf( p );
		return new ProjectileInfo
		{
			ClassName = p.Name,
			// The crossbow bolt is a skeletal mesh (MeshRef); everything else flies as a static mesh.
			MeshPath = GameMount.ModelPath( p.ObjectRef( "StaticMeshRef" ) ?? p.ObjectRef( "StaticMesh" ) ?? p.ObjectRef( "MeshRef" ) ),
			Speed = p.Float( "Speed", 1000 ),
			Damage = p.Float( "Damage", 0 ),
			ImpactDamage = p.Float( "ImpactDamage", 0 ),
			DamageRadius = penetrates ? 0 : p.Float( "DamageRadius", 0 ),
			Penetrates = penetrates,
			Burns = Burning( classes, p.ObjectRef( "MyDamageType" ) ),
			Push = Math.Clamp( p.Float( "MomentumTransfer", 50000 ) / 50000f, 0, 1 ),
			Bounces = p.Int( "MaxBounces", 0 ),
			ProximityRadius = p.Float( "DetectionRadius", 0 ),
			ArmDelay = p.Float( "ArmingCountDown", 0 ),
			Countdown = p.Int( "Countdown", 0 ),
			BeepSound = GameMount.SoundPath( p.ObjectRef( "BeepSound" ) ),
			// FlameTendril spawns its trail in code (PostBeginPlay), not from a default.
			TrailEffect = p.ObjectRef( "FlameTrailEmitterClass" ) ?? (classes.IsA( p.Name, "FlameTendril" ) ? "KFMod.FlameThrowerFlameB" : scripted.Trail),
			ImpactEffect = p.ObjectRef( "ExplosionEmitter" ) ?? scripted.Impact,
			// PHYS_Falling grenades, and ROBallisticProjectile shells flown with bTrueBallistics (M79, M32), drop under gravity.
			Falling = string.Equals( p.Raw( "Physics" )?.Trim(), "PHYS_Falling", StringComparison.OrdinalIgnoreCase ) || p.Bool( "bTrueBallistics" ),
			ArmDistance = MathF.Sqrt( Math.Max( p.Float( "ArmDistSquared", 0 ), 0 ) ),
			Fuse = p.Float( "ExplodeTimer", 0 ),
			LifeSpan = p.Float( "LifeSpan", 0 ),
			Heal = p.Float( "HealBoostAmount", 0 ),
			ExplosionSound = GameMount.SoundPath( p.ObjectRef( "ExplosionSoundRef" ) ?? p.ObjectRef( "ExplosionSound" ) ?? p.ObjectRef( "ExplodeSoundRefs(0)" ) ),
			FlightSound = GameMount.SoundPath( p.ObjectRef( "AmbientSoundRef" ) ?? p.ObjectRef( "AmbientSound" ) ),
		};
	}
}
