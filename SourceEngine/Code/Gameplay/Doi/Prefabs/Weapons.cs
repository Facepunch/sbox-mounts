namespace Source1.Doi.Prefabs;

[Library]
public static class Weapons
{
	/// <summary>A gun by its theater entry without the "weapon_" prefix. Models are named without their folder or extension.</summary>
	readonly record struct GunInfo( string Name, string Title, string Hold, string View, string World );

	static readonly GunInfo[] Guns =
	[
		new( "bar", "BAR", "rifle", "v_bar", "w_bar" ),
		new( "bren_mk2", "Bren Mk II", "rifle", "v_bren", "w_bren" ),
		new( "browninghp", "Browning Hi-Power", "pistol", "v_browninghp", "w_browninghp" ),
		new( "c96", "Mauser C96", "pistol", "v_c96", "w_c96" ),
		new( "c96carbine", "C96 Carbine", "smg", "v_c96_carbine", "w_c96_carbine" ),
		new( "enfield", "Lee-Enfield No.4", "rifle", "v_enfield", "w_enfield" ),
		new( "fg42", "FG 42", "rifle", "v_fg42", "w_fg42" ),
		new( "g43", "Gewehr 43", "rifle", "v_g43", "w_g43" ),
		new( "ithaca", "Ithaca 37", "rifle", "v_ithaca", "w_ithaca" ),
		new( "k98", "Karabiner 98k", "rifle", "v_kar98k", "w_kar98k" ),
		new( "lewis", "Lewis Gun", "rifle", "v_lewis", "w_lewis" ),
		new( "luger", "Luger P08", "pistol", "v_lugerp08", "w_lugerp08" ),
		new( "m1911", "Colt M1911", "pistol", "v_m1911", "w_1911" ),
		new( "m1919", "Browning M1919", "rifle", "v_m1919", "w_m1919" ),
		new( "m1carbine", "M1A1 Carbine", "rifle", "v_m1a1", "w_m1a1" ),
		new( "m1garand", "M1 Garand", "rifle", "v_garand", "w_garand" ),
		new( "m1paratrooper", "M1A1 Paratrooper Carbine", "rifle", "v_m1a1para", "w_m1a1para" ),
		new( "m3greasegun", "M3 Grease Gun", "smg", "v_m3greasegun", "w_m3greasegun" ),
		new( "mg34", "MG 34", "rifle", "v_mg34", "w_mg34" ),
		new( "mg42", "MG 42", "rifle", "v_mg42", "w_mg42" ),
		new( "mp40", "MP 40", "smg", "v_mp40", "w_mp40" ),
		new( "owen", "Owen Gun", "smg", "v_owen", "w_owen" ),
		new( "owen_mk2", "Owen Gun Mk II", "smg", "v_owen_mk2", "w_owen" ),
		new( "p38", "Walther P38", "pistol", "v_p38", "w_p38" ),
		new( "ppk", "Walther PPK", "pistol", "v_ppk", "w_ppk" ),
		new( "springfield", "Springfield M1903", "rifle", "v_springfield", "w_springfield" ),
		new( "sten_mk2", "Sten Mk II", "smg", "v_sten_mk2", "w_sten" ),
		new( "sten_mk5", "Sten Mk V", "smg", "v_sten_mk5", "w_sten_mk5" ),
		new( "stg44", "StG 44", "rifle", "v_stg44", "w_stg44" ),
		new( "sw1917", "S&W 1917", "pistol", "v_sw1917", "w_sw1917" ),
		new( "thompson_m1928a1", "Thompson M1928A1", "smg", "v_thompson", "w_thompson" ),
		new( "thompson_m1a1", "Thompson M1A1", "smg", "v_thompson_m1a1", "w_thompson_m1a1" ),
		new( "vickers", "Vickers", "rifle", "v_vickers", "w_vickers" ),
		new( "webley", "Webley Revolver", "pistol", "v_webley", "w_webley" ),
		new( "welrod", "Welrod", "pistol", "v_welrod", "w_welrod" ),
	];

	/// <summary>A thrown weapon. What it throws, and how, is in its theater entry.</summary>
	readonly record struct ThrownInfo( string Name, string Title, string View, string World, bool Smoke = false, bool Fire = false );

	static readonly ThrownInfo[] Thrown =
	[
		new( "mk2", "Mk 2 Grenade", "v_mk2", "w_mk2" ),
		new( "stielhandgranate", "Stielhandgranate", "v_stielhandgranate", "w_stielhandgranate" ),
		new( "splintering", "Splintering Stielhandgranate", "v_splintering_stielhandgranate", "w_splintering_stielhandgranate" ),
		new( "no36", "No. 36M Mills Bomb", "v_mills", "w_mills" ),
		new( "no69", "No. 69 Grenade", "v_no69", "w_no69" ),
		new( "no77", "No. 77 Incendiary Grenade", "v_no77", "w_no77", Fire: true ),
		new( "tnt", "TNT Charge", "v_compb_allied", "w_compb_allied" ),
		new( "sprengbuchse", "Sprengbuchse", "v_compb_axis", "w_compb_axis" ),
		new( "smoke", "M18 Smoke Grenade", "v_m18", "w_m18", Smoke: true ),
		new( "nebelhandgranate", "Nebelhandgranate", "v_nebelhandgranate", "w_nebelhandgranate", Smoke: true ),
		new( "no79", "No. 79 Smoke Grenade", "v_no79", "w_no79", Smoke: true ),
	];

	/// <summary>A bayonet by its theater entry without the "weapon_" prefix.</summary>
	readonly record struct BayonetInfo( string Name, string Title, string View, string World );

	static readonly BayonetInfo[] Bayonets =
	[
		new( "garand_bayonet", "M1 Garand Bayonet", "v_garand_bayonet", "w_bayonet_garand" ),
		new( "enfield_bayonet", "Enfield Bayonet", "v_enfield_bayonet", "w_bayonet_enfield" ),
		new( "k98bayonet", "Kar98k Bayonet", "v_k98kbayonet", "w_bayonet_kar98k" ),
	];

	/// <summary>A launcher by its theater entry without the "weapon_" prefix.</summary>
	readonly record struct LauncherInfo( string Name, string Title, string View, string World );

	static readonly LauncherInfo[] Launchers =
	[
		new( "bazooka", "M1 Bazooka", "v_bazooka", "w_bazooka" ),
		new( "piat", "PIAT", "v_piat", "w_piat" ),
		new( "panzerfaust", "Panzerfaust", "v_panzerfaust", "w_panzerfaust" ),
		new( "panzerschreck", "Panzerschreck", "v_panzerschreck", "w_panzerschreck" ),
	];

	/// <summary>A flamethrower by its theater entry without the "weapon_" prefix.</summary>
	readonly record struct FlamethrowerInfo( string Name, string Title, string View, string World );

	static readonly FlamethrowerInfo[] Flamethrowers =
	[
		new( "flamethrower_american", "M2 Flamethrower", "v_flame_mk2", "w_m2" ),
		new( "flamethrower_british", "Flamethrower, Portable, No. 2", "v_flame_lifebuoy", "w_lufboy" ),
		new( "flamethrower_german", "Flammenwerfer 41", "v_flame_werfer41", "w_flammenwerfer41" ),
	];

	/// <summary>Binoculars by their theater entry without the "weapon_" prefix.</summary>
	readonly record struct BinocularsInfo( string Name, string Title, string View, string World );

	static readonly BinocularsInfo[] BinocularSets =
	[
		new( "binoculars_american", "American Binoculars", "v_binoculars_american", "w_binoculars_american" ),
		new( "binoculars_british", "British Binoculars", "v_binoculars_british", "w_binoculars_british" ),
		new( "binoculars_german", "German Binoculars", "v_binoculars_german", "w_binoculars_german" ),
	];

	/// <summary>A weapon's own model is its receiver. Its default parts are drawn over the view model and the world model.</summary>
	static void Dress( ViewModel view )
	{
		view.ReplaceHands = false;
		// A reload from empty has its own animation where the weapon has one: the bolt or slide is already open.
		view.UseEmptyReload = true;
		view.GameObject.AddComponent<Attachments>();
	}

	static void DressWorld( GameObject world ) => world.AddComponent<Attachments>();

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All() =>
		[.. Guns.SelectMany( Gun ), .. Thrown.SelectMany( Grenade ), .. Bayonets.SelectMany( Bayonet ), .. Launchers.SelectMany( LauncherPrefab ),
		.. Flamethrowers.SelectMany( FlamethrowerPrefab ), .. BinocularSets.SelectMany( BinocularsPrefab )];

	static IEnumerable<EntityDefinition> BinocularsPrefab( BinocularsInfo binoculars ) =>
		EntityPrefab.WeaponSet<Binoculars>( "doi", WeaponBucket.Equipment, binoculars.Name, binoculars.Title, $"models/weapons/{binoculars.World}.mdl", $"models/weapons/{binoculars.View}.mdl", w =>
		{
			w.DisplayName = binoculars.Title;
			w.HoldType = "item";
			w.Secondary = Weapon.SecondaryFires.Zoom;
			w.UsesAmmo = false;
			w.UsableByNpcs = false;
		}, Dress, configureWorld: DressWorld );

	static IEnumerable<EntityDefinition> FlamethrowerPrefab( FlamethrowerInfo flamethrower ) =>
		EntityPrefab.WeaponSet<Flamethrower>( "doi", WeaponBucket.Primary, flamethrower.Name, flamethrower.Title, $"models/weapons/{flamethrower.World}.mdl", $"models/weapons/{flamethrower.View}.mdl", w =>
		{
			w.DisplayName = flamethrower.Title;
			w.HoldType = "rpg";
			w.Kind = Projectile.Kinds.DoiFlame;
			w.PrimaryAutomatic = true;
			w.UsableByNpcs = false;
		}, Dress, configureWorld: DressWorld );

	static IEnumerable<EntityDefinition> LauncherPrefab( LauncherInfo launcher ) =>
		EntityPrefab.WeaponSet<Launcher>( "doi", WeaponBucket.Explosive, launcher.Name, launcher.Title, $"models/weapons/{launcher.World}.mdl", $"models/weapons/{launcher.View}.mdl", w =>
		{
			w.DisplayName = launcher.Title;
			w.HoldType = "rpg";
			w.Ballistics = w.Ballistics with { Force = 0 };
		}, Dress, configureWorld: DressWorld );

	static IEnumerable<EntityDefinition> Grenade( ThrownInfo grenade ) =>
		EntityPrefab.WeaponSet<ProjectileWeapon>( "doi", WeaponBucket.Explosive, grenade.Name, grenade.Title, $"models/weapons/{grenade.World}.mdl", $"models/weapons/{grenade.View}.mdl", w =>
		{
			w.DisplayName = grenade.Title;
			w.HoldType = "grenade";
			w.Kind = grenade.Smoke ? Projectile.Kinds.DoiSmoke : grenade.Fire ? Projectile.Kinds.DoiFire : Projectile.Kinds.DoiFrag;
			w.UsableByNpcs = false;
		}, Dress, configureWorld: DressWorld );

	static IEnumerable<EntityDefinition> Bayonet( BayonetInfo bayonet ) =>
		EntityPrefab.WeaponSet<Melee>( "doi", WeaponBucket.Melee, bayonet.Name, bayonet.Title, $"models/weapons/{bayonet.World}.mdl", $"models/weapons/{bayonet.View}.mdl", w =>
		{
			w.DisplayName = bayonet.Title;
			w.HoldType = "knife";
		}, Dress, configureWorld: DressWorld );

	static WeaponBucket Bucket( GunInfo gun ) => gun.Name == "ithaca" ? WeaponBucket.ShotgunOrPrecision
		: gun.Hold == "pistol" ? WeaponBucket.Sidearm : WeaponBucket.Primary;

	static IEnumerable<EntityDefinition> Gun( GunInfo gun ) =>
		EntityPrefab.WeaponSet<Firearm>( "doi", Bucket( gun ), gun.Name, gun.Title, $"models/weapons/{gun.World}.mdl", $"models/weapons/{gun.View}.mdl", w =>
		{
			w.DisplayName = gun.Title;
			w.HoldType = gun.Hold;
			w.Ballistics = w.Ballistics with { Force = gun.Hold switch { "pistol" => 5000, "smg" => 7000, _ => 9000 } };
		}, Dress, configureWorld: DressWorld );
}
