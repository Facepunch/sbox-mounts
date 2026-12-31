using System;

namespace Source1.JabroniBrawl;

[Library]
public static class Weapons
{
	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
	[
		.. Firearm<Pistol>( WeaponBucket.Sidearm, "pistol", "Pistol", "pistol", automatic: false,
			configure: weapon => weapon.SecondaryDelay = 1.8f ),
		.. Firearm<BurstPistol>( WeaponBucket.Sidearm, "burstpistol", "Burst Pistol", "pistol", automatic: false, configure: weapon =>
		{
			weapon.Secondary = Weapon.SecondaryFires.Burst;
			weapon.SecondaryDelay = BurstPistol.BurstCycle;
		} ),
		.. Firearm<GoldenGun>( WeaponBucket.Sidearm, "goldengun", "Golden Gun", "pistol", automatic: true,
			configure: weapon => weapon.SecondaryDelay = InstagibWeapon.RefireTime ),
		.. Firearm<LightGun>( WeaponBucket.Sidearm, "lightgun", "Light Gun", "pistol", automatic: true,
			configure: weapon => weapon.SecondaryDelay = InstagibWeapon.RefireTime, modelName: "lightgun_insta" ),
		.. Firearm<GoldPistols>( WeaponBucket.Sidearm, "goldpistols", "Dual Golden Pistols", WeaponHolds.DualPistols, automatic: false,
			configure: weapon =>
			{
				weapon.PunchPitch = new( -4.8f, -3 );
				weapon.PunchYaw = new( -1.3f, 1.3f );
			}, configureView: view => view.SecondaryFire = "shoot2" ),
		.. Firearm<SilverPistols>( WeaponBucket.Sidearm, "silverpistols", "Dual Silver Pistols", WeaponHolds.DualPistols, automatic: true, configureView: view =>
		{
			view.Idle = "idle";
			view.Fire = "shoot_left";
			view.SecondaryFire = "shoot_right";
			view.AdditionalActivityPrefix = "ACT_BERETTA_";
		} ),
		.. Firearm<BulletWeapon>( WeaponBucket.Sidearm, "silencedpistol", "Silenced Pistol", "pistol", automatic: false ),
		.. Firearm<BulletWeapon>( WeaponBucket.Primary, "cmp2a", "CMP-2A", "smg", automatic: true ),
		.. Firearm<SilencedSmg>( WeaponBucket.Primary, "silencedsmg", "Silenced SMG", "smg", automatic: true ),
		.. EntityPrefab.WeaponSet<Revolver>( Mount.GameId, WeaponBucket.Sidearm, "revolver", "Revolver",
			"models/weapons/w_revolver.mdl", "models/weapons/v_revolver.mdl",
			weapon =>
			{
				weapon.DisplayName = "Revolver";
				weapon.HoldType = "pistol";
				weapon.PrimaryAutomatic = false;
				weapon.AutoReload = false;
				weapon.TracerFrequency = 1;
			}, view =>
			{
				view.ReplaceHands = false;
				view.IsIncremental = true;
				view.SecondaryWindup = Revolver.SpinClip;
				view.Reload = "reload1";
				view.ReloadInsert = "reload2";
				view.ReloadEnd = "reload3";
			} ),
		.. Firearm<Ax74>( WeaponBucket.Primary, "ax74", "AX-74u", "rifle", automatic: true,
			configureView: view => view.AdditionalActivityPrefix = "ACT_VM_" ),
		.. Firearm<Obrez>( WeaponBucket.ShotgunOrPrecision, "obrez", "Obrez", "rifle", automatic: true ),
		.. Firearm<Svd>( WeaponBucket.ShotgunOrPrecision, "svd", "SVD", "rifle", automatic: false ),
		.. Firearm<Vintorez>( WeaponBucket.ShotgunOrPrecision, "vintorez", "Vintorez", "rifle", automatic: true ),
		.. Firearm<Xm16>( WeaponBucket.Primary, "xm16", "XM16E1", "rifle", automatic: true ),
		.. Firearm<Z89>( WeaponBucket.Primary, "z89", "Z89", "smg", automatic: true ),
		.. Firearm<PlasmaRifle>( WeaponBucket.Primary, "plasmarifle", "Plasma Rifle", "rifle", automatic: true ),
		.. Firearm<ChargeRifle>( WeaponBucket.ShotgunOrPrecision, "chargerifle", "Charge Rifle", "rifle", automatic: true, configureView: view => view.SecondaryFire = "shoot1" ),
		.. Firearm<Railgun>( WeaponBucket.ShotgunOrPrecision, "railgun", "Railgun", "rifle", automatic: true ),
		.. Firearm<InstagibRailgun>( WeaponBucket.ShotgunOrPrecision, "railgun_instagib", "Railgun (InstaGib)", "rifle", automatic: true, modelName: "railgun_insta" ),
		.. Firearm<ShockRifle>( WeaponBucket.Primary, "shockrifle", "Shock Rifle", "rifle", automatic: true,
			configure: weapon => weapon.SecondaryDelay = ShockRifle.OrbDelay ),
		.. Firearm<SingleBarrel>( WeaponBucket.ShotgunOrPrecision, "singlebarrel", "Single Barrel", "shotgun", automatic: false,
			configureView: view => view.ReloadPlaybackRate = 1.7f ),
		.. Firearm<PumpShotgun>( WeaponBucket.ShotgunOrPrecision, "pumpshotgun", "Pump Shotgun", "shotgun", automatic: false,
			configure: weapon => weapon.SecondaryDelay = PumpShotgun.AlternateDelay, configureView: view =>
			{
				view.Pump = "pump";
				view.ReloadPlaybackRate = PumpShotgun.ReloadSpeed;
			}, modelName: "pump_shotgun" ),
		.. Firearm<ScientistShotgun>( WeaponBucket.ShotgunOrPrecision, "scishotgun", "Scientist Shotgun", "shotgun", automatic: false,
			configureView: view => view.ReloadPlaybackRate = ScientistShotgun.ReloadSpeed ),
		.. Firearm<DoubleBarrel>( WeaponBucket.ShotgunOrPrecision, "doublebarrel", "Double Barrel", "shotgun", automatic: false, configureView: view =>
		{
			view.Draw = "draw_full";
			view.Idle = "idle_full";
			view.Fire = "fire_full";
			view.DryFire = "fire_empty";
			view.Reload = "reload_half";
			view.AdditionalActivityPrefix = "ACT_DOUBLEBARREL_";
		} ),
		.. NailgunSet( "nailgun", "Nailgun", "models/weapons/w_nailgun.mdl", dualBarrels: false ),
		.. NailgunSet( "supernailgun", "Super Nailgun", "models/weapons/w_nailgun_super.mdl", dualBarrels: true ),
		.. EntityPrefab.WeaponSet<DubstepGun>( Mount.GameId, WeaponBucket.Primary, "speakers", "Dubstep Gun",
			"models/weapons/w_dubstep.mdl", "models/weapons/v_dubstep.mdl",
			weapon =>
			{
				weapon.DisplayName = "Dubstep Gun";
				weapon.HoldType = "smg";
			}, view => view.ReplaceHands = false ),
		.. EntityPrefab.WeaponSet<HornetGun>( Mount.GameId, WeaponBucket.Sidearm, "hornetgun", "Dual Hornet Guns",
			"models/weapons/w_hgun.mdl", "models/weapons/v_hgun.mdl",
			weapon =>
			{
				weapon.DisplayName = "Dual Hornet Guns";
				weapon.HoldType = WeaponHolds.DualPistols;
			}, view => view.ReplaceHands = false ),
		.. EntityPrefab.WeaponSet<PulseRifle>( Mount.GameId, WeaponBucket.Primary, "pulserifle", "Pulse Rifle",
			"models/weapons/w_pulserifle.mdl", "models/weapons/v_pulserifle.mdl",
			weapon =>
			{
				weapon.DisplayName = "Pulse Rifle";
				weapon.HoldType = "rifle";
			}, view => view.ReplaceHands = false ),
		.. EntityPrefab.WeaponSet<CatMine>( Mount.GameId, WeaponBucket.Explosive, "catmine", "CAT",
			"models/weapons/w_catmine.mdl", "models/weapons/v_catmine.mdl",
			weapon =>
			{
				weapon.DisplayName = "CAT";
				weapon.HoldType = "grenade";
				weapon.PunchPitch = new( 12, 17 );
				weapon.PunchYaw = new( -24, -15 );
			}, ConfigureGrenadeView ),
		.. GrenadeSet<FragGrenade>( "frag", "Frag Grenade", "frag_grenade" ),
		.. GrenadeSet<BouncyGrenade>( "bouncy", "Bouncy Grenade", "bounce_grenade", pitch: new( 8, 13 ) ),
		.. GrenadeSet<ImpactGrenade>( "impact", "Impact Grenade", "impact_grenade" ),
		.. GrenadeSet<SmokeGrenade>( "smoke", "Smoke Grenade", "smoke_grenade" ),
		.. GrenadeSet<FrictionGrenade>( "friction", "Friction Grenade", "friction" ),
		.. GrenadeSet<Molotov>( "fire", "Molotov", "molotov", pitch: new( 8, 13 ) ),
		.. GrenadeSet<Flashbang>( "flash", "Flashbang", "flash_grenade", pitch: new( 8, 13 ) ),
		.. GrenadeSet<RearGasGrenade>( "fart", "Rear Gas", "rear_gas", pitch: new( 8, 13 ) ),
		.. GrenadeSet<HallucinationGrenade>( "gas", "Hallucination Grenade", "gas_grenade", pitch: new( 8, 13 ) ),
		.. GrenadeSet<ChaffGrenade>( "chaff", "Chaff Grenade", "chaff_grenade", pitch: new( 8, 13 ) ),
		.. EntityPrefab.WeaponSet<TripmineWeapon>( Mount.GameId, WeaponBucket.Explosive, "tripmine_explosive", "Explosive Tripmine",
			"models/weapons/w_tripmine.mdl", "models/weapons/v_tripmine.mdl",
			weapon =>
			{
				weapon.DisplayName = "Explosive Tripmine";
				weapon.HoldType = "slam";
				weapon.PrimaryAutomatic = false;
			}, ConfigureGrenadeView ),
		.. EntityPrefab.WeaponSet<TripmineWeapon>( Mount.GameId, WeaponBucket.Explosive, "tripmine_gravity", "Gravity Tripmine",
			"models/weapons/w_gravmine.mdl", "models/weapons/v_gravmine.mdl",
			weapon =>
			{
				weapon.DisplayName = "Gravity Tripmine";
				weapon.HoldType = "slam";
				weapon.PrimaryAutomatic = false;
				weapon.Gravity = true;
			}, ConfigureGrenadeView ),
		.. EntityPrefab.WeaponSet<LandMineWeapon>( Mount.GameId, WeaponBucket.Explosive, "landmine", "Land Mine",
			"models/weapons/w_landmine.mdl", "models/weapons/v_landmine.mdl",
			weapon =>
			{
				weapon.DisplayName = "Land Mine";
				weapon.HoldType = "slam";
				weapon.PrimaryAutomatic = true;
			}, ConfigureGrenadeView ),
		.. EntityPrefab.WeaponSet<SatchelCharge>( Mount.GameId, WeaponBucket.Explosive, "satchel", "Satchel Charge",
			"models/weapons/w_satchel.mdl", "models/weapons/v_satchel.mdl",
			weapon =>
			{
				weapon.DisplayName = "Satchel Charge";
				weapon.HoldType = "slam";
				weapon.PrimaryAutomatic = false;
				weapon.SecondaryAutomatic = false;
			}, view => view.Idle = "idle01" ),
		.. EntityPrefab.WeaponSet<RadarMine>( Mount.GameId, WeaponBucket.Equipment, "radarmine", "Radar Mine",
			RadarMine.SensorModel, "models/weapons/v_radarmine.mdl",
			weapon =>
			{
				weapon.DisplayName = "Radar Mine";
				weapon.HoldType = "grenade";
				weapon.PrimaryAutomatic = false;
				weapon.SecondaryAutomatic = false;
				weapon.UsesClips = false;
				weapon.StartingAmmo = 1;
			}, view =>
			{
				view.Fire = "Throw";
				view.SecondaryFire = "Throw";
			} ),
		.. EntityPrefab.WeaponSet<Jammer>( Mount.GameId, WeaponBucket.Equipment, "jammer", "Jammer",
			"models/weapons/w_jammer.mdl", "models/weapons/v_jammer.mdl",
			weapon =>
			{
				weapon.DisplayName = "Jammer";
				weapon.HoldType = "slam";
				weapon.PrimaryAutomatic = false;
			}, view => view.ReplaceHands = false ),
		.. SonarSet( "sonar", "Sonar", pro: false ),
		.. SonarSet( "sonar_pro", null, pro: true ),
		.. DiscSet( "disc", "Disc", ricochetRules: false ),
		.. DiscSet( "disc_ricochet", "Ricochet Disc", ricochetRules: true ),
		.. EntityPrefab.WeaponSet<Boomerang>( Mount.GameId, WeaponBucket.Explosive, "boomerang", "BOOMerang",
			"models/weapons/w_boomerang.mdl", "models/weapons/v_boomerang.mdl",
			weapon =>
			{
				weapon.DisplayName = "BOOMerang";
				weapon.HoldType = "grenade";
				weapon.PrimaryAutomatic = false;
				weapon.SecondaryAutomatic = false;
			}, ConfigureGrenadeView ),
		.. EntityPrefab.WeaponSet<Snowball>( Mount.GameId, WeaponBucket.Explosive, "snowball", "Snowball",
			"models/weapons/w_snowball.mdl", "models/weapons/v_snowball.mdl",
			weapon =>
			{
				weapon.DisplayName = "Snowball";
				weapon.HoldType = "grenade";
				weapon.PrimaryAutomatic = false;
			}, ConfigureGrenadeView ),
		.. EntityPrefab.WeaponSet<ScientistSnarkWeapon>( Mount.GameId, WeaponBucket.Explosive, "scisnark", "Scientist Snark",
			"models/weapons/w_squeak.mdl", "models/weapons/v_squeak.mdl",
			weapon =>
			{
				weapon.DisplayName = "Scientist Snark";
				weapon.HoldType = "grenade";
				weapon.PrimaryAutomatic = false;
			}, view =>
			{
				view.ReplaceHands = false;
				view.Idle = "idle1";
				view.Fire = "throw";
				view.AdditionalActivityPrefix = "ACT_VM_FIDGET";
			} ),
		.. EntityPrefab.WeaponSet<Shuriken>( Mount.GameId, WeaponBucket.Explosive, "shuriken", "Shurikens",
			"models/weapons/w_shuriken.mdl", "models/weapons/v_shuriken.mdl",
			weapon =>
			{
				weapon.DisplayName = "Shurikens";
				weapon.HoldType = "grenade";
				weapon.PrimaryDelay = 0.5f;
				weapon.SecondaryDelay = 0.2f;
			}, view => view.ReplaceHands = false ),
		.. EntityPrefab.WeaponSet<QuadRocketLauncher>( Mount.GameId, WeaponBucket.Explosive, "quadrocketlauncher", "Quad Rocket Launcher",
			"models/weapons/w_quadrocketlauncher.mdl", "models/weapons/v_quadrocketlauncher.mdl",
			weapon =>
			{
				weapon.DisplayName = "Quad Rocket Launcher";
				weapon.HoldType = "rpg";
				weapon.PrimaryDelay = 1;
				weapon.SecondaryDelay = 1;
				weapon.PunchPitch = new Vector2( -12, -8 );
				weapon.PunchYaw = new Vector2( -12, 12 );
			}, view => view.ReplaceHands = false ),
		.. EntityPrefab.WeaponSet<RocketLauncher>( Mount.GameId, WeaponBucket.Explosive, "rocketlauncher", "Rocket Launcher",
			"models/weapons/w_rocketlauncher.mdl", "models/weapons/v_rocketlauncher.mdl",
			weapon =>
			{
				weapon.DisplayName = "Rocket Launcher";
				weapon.HoldType = "rpg";
				weapon.PrimaryDelay = 0.3f;
				weapon.PunchPitch = new Vector2( -25, -15 );
				weapon.PunchYaw = new Vector2( -20, -12 );
				weapon.PrimaryAutomatic = false;
			}, view =>
			{
				view.ReplaceHands = false;
				view.LastShot = "fire_last";
			} ),
		.. EntityPrefab.WeaponSet<MelonBlunderbuss>( Mount.GameId, WeaponBucket.ShotgunOrPrecision, "melongun", "Melon Blunderbuss",
			"models/weapons/w_blunderbuss.mdl", "models/weapons/v_blunderbuss.mdl",
			weapon =>
			{
				weapon.DisplayName = "Melon Blunderbuss";
				weapon.HoldType = "shotgun";
			}, view => view.ReplaceHands = false ),
		.. EntityPrefab.WeaponSet<FoodFight>( Mount.GameId, WeaponBucket.ShotgunOrPrecision, "foodfight", "Food Fight",
			"models/weapons/w_blunderbuss.mdl", "models/weapons/v_blunderbuss.mdl",
			weapon => weapon.HoldType = "shotgun", view => view.ReplaceHands = false ),
		.. EntityPrefab.WeaponSet<Displacer>( Mount.GameId, WeaponBucket.Explosive, "displacer", "Displacer",
			"models/weapons/w_displacer.mdl", "models/weapons/v_displacer.mdl",
			weapon =>
			{
				weapon.DisplayName = "Displacer";
				weapon.HoldType = "physgun";
			} ),
		.. EntityPrefab.WeaponSet<AntiAirCannon>( Mount.GameId, WeaponBucket.Explosive, "aacannon", "Anti-Air Cannon",
			"models/weapons/w_aacannon.mdl", "models/weapons/v_aacannon.mdl",
			weapon =>
			{
				weapon.DisplayName = "Anti-Air Cannon";
				weapon.HoldType = "rpg";
				weapon.PrimaryAutomatic = true;
				weapon.PunchPitch = new( -24, -16 );
				weapon.PunchYaw = new( -12, 12 );
			} ),
		.. EntityPrefab.WeaponSet<HandGun>( Mount.GameId, WeaponBucket.Sidearm, "handgun", "Hand Gun",
			null, "models/weapons/v_handgun.mdl",
			weapon =>
			{
				weapon.DisplayName = "Hand Gun";
				weapon.HoldType = "pistol";
				weapon.PrimaryAutomatic = false;
			}, view => view.ReplaceHands = false ),
		.. EntityPrefab.WeaponSet<InstagibHandGun>( Mount.GameId, WeaponBucket.Sidearm, "handgun_instagib", "Foul Language",
			null, "models/weapons/v_handgun_insta.mdl",
			weapon =>
			{
				weapon.DisplayName = "Foul Language";
				weapon.HoldType = "pistol";
				weapon.PrimaryAutomatic = true;
			}, view => view.ReplaceHands = false ),
		.. Firearm<Dilbow>( WeaponBucket.ShotgunOrPrecision, "dilbow", "Dilbow", "rifle", automatic: true,
			configure: weapon => weapon.SecondaryDelay = InstagibWeapon.RefireTime ),
		.. EntityPrefab.WeaponSet<Chainsaw>( Mount.GameId, WeaponBucket.Melee, "chainsaw", "Chainsaw",
			"models/weapons/w_chainsaw.mdl", "models/weapons/v_chainsaw.mdl",
			weapon =>
			{
				weapon.DisplayName = "Chainsaw";
				weapon.HoldType = "smg";
				weapon.PrimaryAutomatic = true;
			}, view =>
			{
				view.ReplaceHands = false;
				view.Idle = "idle";
				view.Draw = "deploy";
				view.Fire = "attack";
			} ),
		.. EntityPrefab.WeaponSet<Cash>( Mount.GameId, WeaponBucket.Equipment, "cash", "Cash",
			"models/weapons/w_cash.mdl", "models/weapons/v_cash.mdl",
			weapon =>
			{
				weapon.DisplayName = "Cash";
				weapon.HoldType = "grenade";
			}, view => view.ReplaceHands = false ),
		.. EntityPrefab.WeaponSet<Ration>( Mount.GameId, WeaponBucket.Equipment, "ration", "Ration",
			"models/weapons/w_ration.mdl", "models/weapons/v_ration.mdl",
			weapon =>
			{
				weapon.DisplayName = "Ration";
				weapon.HoldType = "grenade";
			}, view => view.ReplaceHands = false ),
		.. EntityPrefab.WeaponSet<CardboardBox>( Mount.GameId, WeaponBucket.Equipment, "box", "Cardboard Box",
			"models/weapons/w_box.mdl", "models/weapons/v_box.mdl",
			weapon =>
			{
				weapon.DisplayName = "Cardboard Box";
				weapon.HoldType = "grenade";
			}, view => view.ReplaceHands = false ),
		.. EntityPrefab.WeaponSet<Crowbar>( Mount.GameId, WeaponBucket.Melee, "crowbar", "Crowbar",
			"models/weapons/w_crowbar.mdl", "models/weapons/v_crowbar.mdl",
			weapon =>
			{
				weapon.DisplayName = "Crowbar";
				weapon.HoldType = "melee";
			}, view => view.ReplaceHands = false ),
		.. EntityPrefab.WeaponSet<Umbrella>( Mount.GameId, WeaponBucket.Melee, "umbrella", "Umbrella",
			"models/weapons/w_umbrella.mdl", "models/weapons/v_umbrella.mdl",
			weapon =>
			{
				weapon.DisplayName = "Umbrella";
				weapon.HoldType = "melee";
			}, view => view.ReplaceHands = false ),
		.. EntityPrefab.WeaponSet<Drilldo>( Mount.GameId, WeaponBucket.Melee, "drilldo", "Drilldo",
			"models/weapons/w_drilldo.mdl", "models/weapons/v_drilldo.mdl",
			weapon =>
			{
				weapon.DisplayName = "Drilldo";
				weapon.HoldType = WeaponHolds.DualPistols;
			}, view => view.ReplaceHands = false ),
		.. EntityPrefab.WeaponSet<ScopedKnife>( Mount.GameId, WeaponBucket.Melee, "knife", "Scoped Knife",
			"models/weapons/w_knife.mdl", "models/weapons/v_knife.mdl",
			weapon =>
			{
				weapon.DisplayName = "Scoped Knife";
				weapon.HoldType = "melee";
			}, view =>
			{
				view.ReplaceHands = false;
				view.AdditionalActivityPrefix = "ACT_KNIFE_";
				view.Fire = "attack1";
			} ),
		.. EntityPrefab.WeaponSet<KnifeOfTheGods>( Mount.GameId, WeaponBucket.Melee, "fists_instagib", "Knife of the Gods",
			"models/weapons/w_knife.mdl", "models/weapons/v_knife.mdl",
			weapon => weapon.HoldType = "melee", view => view.ReplaceHands = false ),
		.. EntityPrefab.WeaponSet<Fists>( Mount.GameId, WeaponBucket.Melee, "fists", "Fists", null, "models/weapons/v_punch.mdl",
			weapon =>
			{
				weapon.DisplayName = "Fists";
				weapon.HoldType = WeaponHolds.Fists;
			}, view =>
			{
				view.ReplaceHands = false;
				view.Fire = "left";
				view.SecondaryFire = "right";
			} ),
		.. EntityPrefab.WeaponSet<RocketCrowbar>( Mount.GameId, WeaponBucket.Melee, "rocketcrowbar", "Rocket Crowbar",
			"models/weapons/w_rocket_crowbar.mdl", "models/weapons/v_rocket_crowbar.mdl",
			weapon =>
			{
				weapon.DisplayName = "Rocket Crowbar";
				weapon.HoldType = "melee";
			}, view =>
			{
				view.ReplaceHands = false;
				view.SecondaryFire = "fire";
			} )
	];

	static IEnumerable<EntityDefinition> DiscSet( string name, string title, bool ricochetRules )
		=> EntityPrefab.WeaponSet<Disc>( Mount.GameId, WeaponBucket.Explosive, name, ricochetRules ? null : title,
			"models/weapons/w_ric.mdl", "models/weapons/v_ric.mdl", weapon =>
			{
				weapon.DisplayName = title;
				weapon.HoldType = "grenade";
				weapon.PrimaryAutomatic = true;
				weapon.SecondaryAutomatic = false;
				weapon.RicochetRules = ricochetRules;
				weapon.PunchPitch = new Vector2( -6.5f, -2.5f );
				weapon.PunchYaw = new Vector2( -3.5f, 3.5f );
			}, view =>
			{
				ConfigureGrenadeView( view );
				view.Idle = "idle01";
				view.Fire = "toss";
				view.SecondaryFire = "power_throw";
				view.SecondaryWindup = "wind_up";
			} );

	static IEnumerable<EntityDefinition> SonarSet( string id, string title, bool pro ) =>
		EntityPrefab.WeaponSet<Sonar>( Mount.GameId, WeaponBucket.Equipment, id, title, "models/weapons/w_sonar.mdl", "models/weapons/v_sonar.mdl",
			weapon =>
			{
				weapon.DisplayName = pro ? "Sonar Pro" : "Sonar";
				weapon.Pro = pro;
				weapon.HoldType = "pistol";
				weapon.PrimaryAutomatic = false;
			}, view => view.ReplaceHands = false );

	static IEnumerable<EntityDefinition> GrenadeSet<T>( string name, string title, string model, Vector2? pitch = null ) where T : GrenadeWeapon, new()
		=> EntityPrefab.WeaponSet<T>( Mount.GameId, WeaponBucket.Explosive, $"grenade_{name}", title, $"models/weapons/w_{model}.mdl", $"models/weapons/v_{model}.mdl",
			weapon =>
			{
				weapon.DisplayName = title;
				weapon.HoldType = "grenade";
				weapon.PrimaryAutomatic = false;
				weapon.SecondaryAutomatic = false;
				weapon.PunchPitch = pitch ?? new( -13, -8 );
				weapon.PunchYaw = new( -16, -7 );
			}, ConfigureGrenadeView );

	static void ConfigureGrenadeView( ViewModel view )
	{
		view.ReplaceHands = false;
		// Jabroni selects the pullback and release clips with its own weapon state.
		view.AdditionalActivityPrefix = "ACT_VM_";
	}

	static IEnumerable<EntityDefinition> NailgunSet( string name, string title, string worldModel, bool dualBarrels ) =>
		EntityPrefab.WeaponSet<Nailgun>( Mount.GameId, WeaponBucket.Primary, name, title, worldModel, $"models/weapons/v_{name}.mdl", weapon =>
		{
			weapon.DisplayName = title;
			weapon.HoldType = "smg";
			weapon.DualBarrels = dualBarrels;
			weapon.PrimaryAutomatic = true;
			weapon.PrimaryDelay = dualBarrels ? 0.05f : 0.1f;
			weapon.PunchPitch = new Vector2( dualBarrels ? -1 : -1.25f, -0.5f );
			weapon.PunchYaw = new Vector2( -1.25f, 1.25f );
		}, view =>
		{
			view.ReplaceHands = false;
			if ( dualBarrels ) view.SecondaryFire = "fire_right";
		} );

	static IEnumerable<EntityDefinition> Firearm<T>( WeaponBucket bucket, string name, string title, string hold, bool automatic,
		Action<T> configure = null, Action<ViewModel> configureView = null, string modelName = null ) where T : BulletWeapon, new()
	{
		modelName ??= name;
		return EntityPrefab.WeaponSet<T>( Mount.GameId, bucket, name, title, $"models/weapons/w_{modelName}.mdl", $"models/weapons/v_{modelName}.mdl", weapon =>
		{
			weapon.DisplayName = title;
			weapon.HoldType = hold;
			weapon.PrimaryAutomatic = automatic;
			configure?.Invoke( weapon );
		}, view =>
		{
			view.ReplaceHands = false;
			configureView?.Invoke( view );
		} );
	}
}
