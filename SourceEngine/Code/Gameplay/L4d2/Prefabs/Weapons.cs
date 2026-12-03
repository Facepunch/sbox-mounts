using System;

namespace Source1.L4d2.Prefabs;

internal static class Weapons
{
	internal static IEnumerable<EntityDefinition> For( SourceModelWeaponData data )
	{
		if ( data.WorldModel is null || data.ViewModel is null ) return [];
		var name = data.ClassName;
		if ( !name.StartsWith( "weapon_" ) )
			return Set<MeleeWeapon>( WeaponBucket.Melee, WeaponHolds.MeleeTwoHanded, w =>
			{
				w.Damage = data.PlayerDamage ?? w.Damage;
				w.SwingDelay = w.MissSwingDelay = data.CycleTime ?? w.SwingDelay;
			} );
		name = name["weapon_".Length..];
		if ( name.EndsWith( "_claw" ) )
			return Set<L4d.Claw>( WeaponBucket.Melee, WeaponHolds.Fists, w => w.WorldModelPrefab = null,
				view => view.ReplaceHands = false, data.ViewModel );
		return name switch
		{
			"pistol" => Gun<L4d.Pistol>( WeaponBucket.Sidearm, "pistol" ),
			"pistol_dual" => Gun<L4d.DualPistols>( WeaponBucket.Sidearm, WeaponHolds.DualPistols ),
			"pistol_magnum" => Gun<L4d.Firearm>( WeaponBucket.Sidearm, "pistol" ),
			"smg" or "smg_mp5" or "smg_silenced" => Gun<MagazineFirearm>( WeaponBucket.Primary, "smg", true ),
			"rifle" or "rifle_ak47" or "rifle_desert" or "rifle_m60" or "rifle_sg552" => Gun<MagazineFirearm>( WeaponBucket.Primary, "rifle", true ),
			"hunting_rifle" or "sniper_awp" or "sniper_military" or "sniper_scout" => Gun<L4d.HuntingRifle>( WeaponBucket.ShotgunOrPrecision, "rifle" ),
			"autoshotgun" or "shotgun_spas" => Gun<L4d.AutoShotgun>( WeaponBucket.ShotgunOrPrecision, "shotgun", true ),
			"pumpshotgun" or "shotgun_chrome" => Gun<L4d.Firearm>( WeaponBucket.ShotgunOrPrecision, "shotgun" ),
			"grenade_launcher" => Set<ProjectileWeapon>( WeaponBucket.Primary, "rifle", w => w.Kind = Projectile.Kinds.ContactGrenade ),
			"pipe_bomb" => Grenade<L4d.PipeBomb>( Projectile.Kinds.L4dPipeBomb ),
			"molotov" => Grenade<L4d.Molotov>( Projectile.Kinds.L4dMolotov ),
			"gascan" or "propanetank" or "oxygentank" or "fireworkcrate" => Supply<L4d.CarriedProp>(),
			"first_aid_kit" => Supply<L4d.FirstAidKit>(),
			"pain_pills" => Supply<L4d.PainPills>(),
			"chainsaw" => Set<MeleeWeapon>( WeaponBucket.Melee, WeaponHolds.MeleeTwoHanded ),
			"vomitjar" or "adrenaline" or "defibrillator" or "upgradepack_explosive" or "upgradepack_incendiary"
				or "ammo_pack" or "gnome" or "cola_bottles" => Supply<Equipment>(),
			_ => []
		};

		IEnumerable<EntityDefinition> Supply<T>() where T : Weapon, new() =>
			Set<T>( WeaponBucket.Equipment, WeaponHolds.Item, w => w.UsesAmmo = w.UsesClips = false );

		IEnumerable<EntityDefinition> Grenade<T>( Projectile.Kinds kind ) where T : L4d.SurvivorGrenade, new() =>
			Set<T>( WeaponBucket.Explosive, "throwable", w =>
			{
				w.Kind = kind;
				w.UsesClips = false;
				w.StartingAmmo = 1;
				if ( kind == Projectile.Kinds.L4dPipeBomb ) w.ExplosionRadius = 400;
			} );

		IEnumerable<EntityDefinition> Gun<T>( WeaponBucket bucket, string hold, bool automatic = false ) where T : L4d.Firearm, new() =>
			Set<T>( bucket, hold, w =>
			{
				w.TracerFrequency = 1;
				w.PrimaryAutomatic = automatic;
			} );

		IEnumerable<EntityDefinition> Set<T>( WeaponBucket bucket, string hold, Action<T> configure = null, Action<ViewModel> view = null, string world = null ) where T : Weapon, new()
		{
			var title = name switch
			{
				"rifle_ak47" => "AK-47", "rifle_m60" => "M60", "rifle_sg552" => "SG 552", "rifle_desert" => "Desert Rifle",
				"smg" => "SMG", "smg_mp5" => "MP5", "smg_silenced" => "Silenced SMG", "pistol_dual" => "Dual Pistols",
				"shotgun_spas" => "Combat Shotgun", "pumpshotgun" => "Pump Shotgun", "autoshotgun" => "Auto Shotgun",
				"vomitjar" => "Bile Jar", "fireaxe" => "Fire Axe", "gascan" => "Gas Can",
				_ => name.Replace( '_', ' ' ).ToTitleCase()
			};
			return EntityPrefab.WeaponSet<T>( "l4d2", bucket, name, title, world ?? data.WorldModel, data.ViewModel, w =>
			{
				w.DisplayName = title;
				w.HoldType = hold;
				if ( w is not L4d.Claw ) L4d.SurvivorShove.Configure( w );
				configure?.Invoke( w );
			}, vm =>
			{
				vm.ActivitySuffix = name switch
				{
					"molotov" or "vomitjar" => "_MOLOTOV",
					"pipe_bomb" => "_PIPEBOMB",
					"pain_pills" => "_PAINPILLS",
					"hunting_rifle" => "_SNIPER",
					"gascan" or "fireworkcrate" or "gnome" or "oxygentank" or "propanetank" => "_GASCAN",
					_ => null
				};
				view?.Invoke( vm );
			} );
		}
	}
}
