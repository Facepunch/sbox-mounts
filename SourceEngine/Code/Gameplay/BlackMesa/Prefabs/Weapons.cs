using System;

namespace Source1.BlackMesa.Prefabs;

/// <summary>
/// Black Mesa's weapons. Fire rate, damage, pellets, clip size, ammo and sounds come from the weapon's DMX script
/// (read by the Black Mesa mount) when the game is installed; these definitions supply what the script does not carry.
/// </summary>
[Library]
public static class Weapons
{
	const string Game = "bms";
	internal const float BulletImpulse = 667.973f;

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Crowbar() =>
		Define<MeleeWeapon>( WeaponBucket.Melee, "crowbar", "Crowbar", "crowbar", "melee",
			w =>
			{
				w.ClipMaxSize = 1;
				w.UsableByNpcs = false;
				w.UsesAmmo = false;
				w.PrimaryDelay = 0.5f;
				w.Damage = 10;
				w.Range = 56;
				w.SwingDelay = 0.25f;
				w.MissSwingDelay = 0.5f;
				w.Handedness = BaseCombatWeapon.WeaponHandedness.Right;
			} );

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Glock() =>
		Define<Glock>( WeaponBucket.Sidearm, "glock", "Glock 17", "glock", "pistol",
			w =>
			{
				w.SecondaryAutomatic = true;
				w.SecondaryDelay = 0.18f;
				w.Ballistics = w.Ballistics with { Damage = 8, Range = 56755.84f, Radius = 0, Force = BulletImpulse, SpreadBase = new( 1, 1 ), SpreadGrowth = new( 0, 0 ) };
				w.ClipMaxSize = 17;
				w.PrimaryDelay = 0.32f;
				w.Handedness = BaseCombatWeapon.WeaponHandedness.Right;
				w.HoldType = "pistol";
				w.Npc = w.Npc with { MinRange = 24, MaxRange = 1500, BurstMin = 3, BurstMax = 6 };
			}, bulletEffects: true );

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Revolver() =>
		Define<Revolver>( WeaponBucket.Sidearm, "357", ".357 Magnum", "357", "pistol",
			w =>
			{
				w.Ballistics = w.Ballistics with { Damage = 45, Range = 56755.84f, Radius = 0, Force = 10905.682f, SpreadBase = new( 0, 0 ), SpreadGrowth = new( 0, 0 ) };
				w.ClipMaxSize = 6;
				w.PrimaryDelay = 0.75f;
				w.FiresUnderwater = false;
				w.PunchResponse = Weapon.PunchResponses.AddImpulse;
				w.PunchPitch = new( -5, -4 );
				w.ZoomLevels = [55];
				w.Handedness = BaseCombatWeapon.WeaponHandedness.Right;
				w.HoldType = "pistol_two_handed";
				w.Npc = w.Npc with { MinRange = 65, MaxRange = 1024, BurstMin = 1, BurstMax = 2 };
			}, bulletEffects: true );

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Mp5() =>
		Define<BulletWeapon>( WeaponBucket.Primary, "mp5", "MP5", "mp5", "smg1",
			w =>
			{
				w.Ballistics = w.Ballistics with { Damage = 8, Range = 56755.84f, Radius = 0, Force = BulletImpulse, SpreadBase = new( 1.75f, 1.75f ), SpreadGrowth = new( 0, 0 ) };
				w.ClipMaxSize = 30;
				w.PrimaryDelay = 0.1f;
				w.ContinuousFireRate = true;
				w.FiresUnderwater = false;
				w.SecondaryAutomatic = true;
				w.CanLaunchDuringReload = true;
				w.PrimaryDelayAfterLaunch = 0.5f;
				w.SecondaryDelay = 0.75f;
				// Picking one up also gives grenades for its launcher, as the Half-Life 2 SMG does.
				w.SecondaryPickupAmmo = 3;
				w.HoldType = "smg";
				w.Npc = w.Npc with { MinRange = 65, MaxRange = 2048, BurstMin = 3, BurstMax = 6 };
			}, bulletEffects: true );

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Shotgun() =>
		Define<BulletWeapon>( WeaponBucket.ShotgunOrPrecision, "shotgun", "Shotgun", "shotgun", "shotgun",
			w =>
			{
				w.AttackDamageTags = new TagSet( ["bullet", "buckshot"] );
				w.Ballistics = w.Ballistics with { Pellets = 8, Damage = 7, Range = 56755.84f, Force = 1308.6818f, SpreadBase = new( 4, 3 ), SpreadGrowth = new( 0, 0 ) };
				w.ClipMaxSize = 8;
				w.PrimaryDelay = 0.25f;
				w.PunchResponse = Weapon.PunchResponses.AddImpulse;
				w.PunchPitch = new( -6, -5 );
				w.FiresUnderwater = false;
				w.TracerFrequency = 4;
				w.HoldType = "shotgun";
				w.Npc = w.Npc with { MaxRange = 500, BurstMin = 1, BurstMax = 1, RestMin = 0.875f, RestMax = 1.3125f };
				w.Secondary = Weapon.SecondaryFires.DoubleShot;
				w.SecondaryAutomatic = true;
			}, bulletEffects: true );

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Crossbow() =>
		Define<Crossbow>( WeaponBucket.ShotgunOrPrecision, "crossbow", "Crossbow", "crossbow", "crossbow",
			w =>
			{
				w.ClipMaxSize = 5;
				w.PrimaryDelay = 0.75f;
				w.PunchResponse = Weapon.PunchResponses.AddImpulse;
				w.PunchPitch = new( -3, -3 );
				w.HoldType = "shotgun";
				w.Kind = Projectile.Kinds.Bolt;
				w.ProjectileModel = "models/weapons/crossbow_bolt.mdl";
				w.ProjectileDamage = 115;
				w.Secondary = Weapon.SecondaryFires.Zoom;
				w.Npc = w.Npc with { MinRange = 65, MaxRange = 1024 };
			} );

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Rpg() =>
		Define<Hl2.RocketLauncher>( WeaponBucket.Explosive, "rpg", "RPG", "rpg", "rpg",
			w =>
			{
				w.ClipMaxSize = 1;
				w.PrimaryDelay = 0.5f;
				w.ReloadTime = 2.2f;
				w.HoldType = "shoulder";
				w.Kind = Projectile.Kinds.Rocket;
				w.ProjectileModel = "models/weapons/w_rpg_projectile.mdl";
				w.ProjectileDamage = 175;
				w.ExplosionRadius = 300;
				w.Secondary = Weapon.SecondaryFires.Guide;
				w.Npc = w.Npc with { MinRange = 480, MaxRange = 6000 };
			} );

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Grenade() =>
		Define<ProjectileWeapon>( WeaponBucket.Equipment, "frag", "Frag Grenade", "grenade", "grenade",
			w =>
			{
				w.ClipMaxSize = 1;
				w.PrimaryDelay = 0.8f;
				w.ReloadTime = 0.5f;
				w.HoldType = "grenade";
				w.HoldFallback = "item";
				w.Handedness = BaseCombatWeapon.WeaponHandedness.Right;
				w.SecondaryAutomatic = true;
				w.UsableByNpcs = false;
				w.Kind = Projectile.Kinds.Grenade;
				w.ProjectileModel = "models/weapons/w_grenade.mdl";
				w.ProjectileDamage = 100;
				w.ExplosionRadius = 250;
			} );

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> HivehandWeapon() =>
		Define<Hivehand>( WeaponBucket.Explosive, "hivehand", "Hivehand", "hgun", "pistol",
			w =>
			{
				w.ClipMaxSize = -1;
				w.UsesClips = false;
				w.PrimaryDelay = 0.25f;
				w.SecondaryDelay = 0.1f;
				w.SecondaryAutomatic = true;
				w.PrimaryAutomatic = true;
				w.HoldType = "pistol";
				w.UsableByNpcs = false;
			} );

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> SatchelWeapon() =>
		Define<Satchel>( WeaponBucket.Equipment, "satchel", "Satchel Charge", "satchel", "grenade",
			w =>
			{
				w.ClipMaxSize = -1;
				w.UsesClips = false;
				w.PrimaryDelay = 1;
				w.HoldType = "grenade";
				w.HoldFallback = "item";
				w.UsableByNpcs = false;
			} );

	/// <summary>The radio the player holds once satchel charges are out. It is only the satchel's view model, not a weapon to spawn.</summary>
	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> SatchelRadio() =>
		Define<Satchel>( WeaponBucket.Equipment, "satchel_radio", null, "satchel_radio", "grenade",
			w => w.UsableByNpcs = false,
			v => v.WeaponClass = "weapon_satchel", worldModel: "satchel" );

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> TripmineWeapon() =>
		Define<Tripmine>( WeaponBucket.Equipment, "tripmine", "Tripmine", "tripmine", "grenade",
			w =>
			{
				w.ClipMaxSize = -1;
				w.UsesClips = false;
				w.PrimaryDelay = 1;
				w.HoldType = "grenade";
				w.HoldFallback = "item";
				w.UsableByNpcs = false;
			} );

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> SnarkWeapon() =>
		Define<Snark>( WeaponBucket.Equipment, "snark", "Snarks", "squeak", "grenade",
			w =>
			{
				w.ClipMaxSize = -1;
				w.UsesClips = false;
				w.PrimaryDelay = 0.5f;
				w.HoldType = "grenade";
				w.HoldFallback = "item";
				w.UsableByNpcs = false;
			}, worldModel: "snark" );

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Tau() =>
		Define<TauCannon>( WeaponBucket.Explosive, "tau", "Tau Cannon", "gauss", "ar2",
			w =>
			{
				w.ClipMaxSize = -1;
				w.UsesClips = false;
				w.PrimaryDelay = 0.2f;
				w.SecondaryDelay = 0.2f;
				w.HoldType = "rifle";
				w.UsableByNpcs = false;
			} );

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Gluon() =>
		Define<GluonGun>( WeaponBucket.Explosive, "gluon", "Gluon Gun", "egon", "ar2",
			w =>
			{
				w.ClipMaxSize = -1;
				w.UsesClips = false;
				w.PrimaryDelay = 0.1f;
				w.PrimaryAutomatic = true;
				w.HoldType = "rifle";
				w.UsableByNpcs = false;
			} );

	static Sandbox.Animation.Graph HoldPose( string name ) => Sandbox.Animation.Graph.Load( $"mount://hl2dm/animations/holds/{name}.ag" );

	/// <summary>
	/// A Black Mesa weapon whose view and world models are <c>models/weapons/v_{model}.mdl</c> and <c>w_{model}.mdl</c>.
	/// Black Mesa's class names such as <c>weapon_crowbar</c> match Half-Life 2's, so the title is prefixed to tell them apart.
	/// </summary>
	static IEnumerable<EntityDefinition> Define<T>( WeaponBucket bucket, string name, string title, string model, string hold, Action<T> configure,
		Action<ViewModel> configureView = null, bool bulletEffects = false, string worldModel = null ) where T : Weapon, new() =>
		EntityPrefab.WeaponSet<T>( Game, bucket, name, title, $"models/weapons/w_{worldModel ?? model}.mdl", $"models/weapons/v_{model}.mdl", w =>
		{
			w.DisplayName = $"BMS {title}";
			w.HoldGraph = HoldPose( hold );
			w.Value = 10;
			w.CanCancelReload = false;
			w.SecondaryDelay = 1;
			configure( w );
		}, v =>
		{
			if ( bulletEffects )
			{
				v.MuzzleEffect = GameObject.GetPrefab( "prefabs/effects/default_muzzleflash.prefab" );
				v.TracerEffect = GameObject.GetPrefab( "prefabs/effects/default_tracer.prefab" );
			}
			else v.EjectBrass = null;
			configureView?.Invoke( v );
		}, worldEffects: bulletEffects );
}
