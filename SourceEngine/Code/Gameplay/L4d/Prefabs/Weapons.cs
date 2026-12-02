namespace Source1.L4d.Prefabs;

[Library]
public static class Weapons
{
	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All() =>
	[
		.. Gun<Pistol>( WeaponBucket.Sidearm, "pistol", "Pistol", "pistol", "pistol_1911", "pistol" ),
		.. Gun<DualPistols>( WeaponBucket.Sidearm, "pistol_dual", "Dual Pistols", WeaponHolds.DualPistols, "dual_pistol_1911", "dualpistols" ),
		.. Gun<Firearm>( WeaponBucket.Primary, "smg", "Submachine Gun", "smg", "smg_uzi", "smg", automatic: true ),
		.. Gun<Firearm>( WeaponBucket.Primary, "rifle", "Assault Rifle", "rifle", "rifle_m16a2", "rifle", automatic: true ),
		.. Gun<HuntingRifle>( WeaponBucket.ShotgunOrPrecision, "hunting_rifle", "Hunting Rifle", "rifle", "sniper_mini14", "huntingrifle" ),
		.. Gun<Firearm>( WeaponBucket.ShotgunOrPrecision, "pumpshotgun", "Pump Shotgun", "shotgun", "shotgun", "pumpshotgun" ),
		.. Gun<AutoShotgun>( WeaponBucket.ShotgunOrPrecision, "autoshotgun", "Auto Shotgun", "shotgun", "autoshot_m4super", "autoshotgun", automatic: true ),
		.. Grenade<PipeBomb>( "pipe_bomb", "Pipe Bomb", "pipebomb", Projectile.Kinds.L4dPipeBomb ),
		.. Grenade<Molotov>( "molotov", "Molotov", "molotov", Projectile.Kinds.L4dMolotov ),
		.. Container( "gascan", "Gas Can", "models/props_junk/gascan001a.mdl" ),
		.. Container( "propanetank", "Propane Tank", "models/props_junk/propanecanister001a.mdl" ),
		.. Container( "oxygentank", "Oxygen Tank", "models/props_equipment/oxygentank01.mdl" ),
		.. Claws( "hunter", "Hunter Claws" ),
		.. Claws( "smoker", "Smoker Claws" ),
		.. Claws( "boomer", "Boomer Claws" ),
		.. Claws( "tank", "Tank Fists", "hulk" ),
		.. Supply<PainPills>( "pain_pills", "Pain Pills", "painpills", "painpills", "_PAINPILLS", "eq_painpills_use" ),
		.. Supply<FirstAidKit>( "first_aid_kit", "First Aid Kit", "medkit", "firstaidkit", "_MEDKIT" )
	];

	static IEnumerable<EntityDefinition> Container( string name, string title, string model ) =>
		EntityPrefab.WeaponSet<CarriedProp>( "l4d", WeaponBucket.Equipment, name, title, model, model, w =>
		{
			SurvivorShove.Configure( w );
			w.DisplayName = title;
			w.HoldType = WeaponHolds.Item;
			w.UsesAmmo = w.UsesClips = false;
			w.PrimaryAutomatic = false;
			w.DeployTime = 0.1f;
		}, vm =>
		{
			vm.ActivitySuffix = "_GASCAN";
		} );

	static IEnumerable<EntityDefinition> Grenade<T>( string name, string title, string model, Projectile.Kinds kind ) where T : SurvivorGrenade, new() =>
		EntityPrefab.WeaponSet<T>( "l4d", WeaponBucket.Explosive, name, title, $"models/w_models/weapons/w_eq_{model}.mdl", $"models/v_models/v_{model}.mdl", w =>
		{
			SurvivorShove.Configure( w );
			w.DisplayName = title;
			w.HoldType = "throwable";
			w.Kind = kind;
			if ( kind == Projectile.Kinds.L4dPipeBomb ) w.ExplosionRadius = 400;
			w.PrimaryAutomatic = false;
			w.UsesClips = false;
			w.StartingAmmo = 1;
		}, vm =>
		{
			vm.ActivitySuffix = "_" + model.ToUpperInvariant();
		} );

	static IEnumerable<EntityDefinition> Supply<T>( string name, string title, string world, string view, string suffix, string use = null ) where T : Weapon, new() =>
		EntityPrefab.WeaponSet<T>( "l4d", WeaponBucket.Equipment, name, title, $"models/w_models/weapons/w_eq_{world}.mdl", $"models/v_models/v_{view}.mdl", w =>
		{
			w.DisplayName = title;
			w.HoldType = WeaponHolds.Item;
			w.UsesAmmo = w.UsesClips = false;
			SurvivorShove.Configure( w );
			w.PrimaryAutomatic = false;
		}, vm =>
		{
			vm.ActivitySuffix = suffix;
			if ( use is not null ) vm.Fire = use;
		} );

	static IEnumerable<EntityDefinition> Claws( string infected, string title, string model = null )
	{
		var path = $"models/v_models/weapons/v_claw_{model ?? infected}.mdl";
		return EntityPrefab.WeaponSet<Claw>( "l4d", WeaponBucket.Melee, infected + "_claw", title, path, path, w =>
		{
			w.DisplayName = title;
			w.HoldType = WeaponHolds.Fists;
			w.WorldModelPrefab = null;
			w.PrimaryAutomatic = true;
			w.Range = infected == "tank" ? 56 : 52;
			w.DownwardReach = infected == "tank" ? 0 : 70;
			if ( infected != "tank" ) w.AttackDamageTags = [DamageTags.Melee, "slash"];
			w.SwingDelay = infected == "tank" ? 1.5f : 1;
			w.MissSwingDelay = infected == "tank" ? 1 : 0.5f;
		}, vm => vm.ReplaceHands = false );
	}

	static IEnumerable<EntityDefinition> Gun<T>( WeaponBucket bucket, string name, string title, string hold, string world, string view, bool automatic = false ) where T : Firearm, new() =>
		EntityPrefab.WeaponSet<T>( "l4d", bucket, name, title, $"models/w_models/weapons/w_{world}.mdl", $"models/v_models/v_{view}.mdl", w =>
		{
			SurvivorShove.Configure( w );
			w.DisplayName = title;
			w.HoldType = hold;
			w.PrimaryAutomatic = automatic;
			w.TracerFrequency = 1;
		}, vm =>
		{
			vm.UseEmptyReload = name is "pumpshotgun" or "autoshotgun";
			vm.ActivitySuffix = name switch
			{
				"hunting_rifle" => "_SNIPER",
				"pistol_dual" => "_DUAL_PISTOL",
				"pumpshotgun" => "_SHOTGUN",
				_ => "_" + name.ToUpperInvariant()
			};
		} );
}
