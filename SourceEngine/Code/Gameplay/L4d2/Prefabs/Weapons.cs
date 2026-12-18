using System;

namespace Source1.L4d2.Prefabs;

internal static class Weapons
{
	internal static IEnumerable<EntityDefinition> For( SourceModelWeaponData data )
	{
		if ( data.WorldModel is null || data.ViewModel is null ) return [];
		var name = data.ClassName;
		if ( !name.StartsWith( "weapon_" ) )
			return Set<Melee>( WeaponBucket.Melee, WeaponHolds.MeleeTwoHanded, w =>
			{
				w.Range = 70; // Retail melee_range, shared by the handheld melee weapons.
				w.Damage = data.PlayerDamage ?? w.Damage;
				w.SwingDelay = w.MissSwingDelay = data.CycleTime ?? w.SwingDelay;
			}, view => ((WeaponViewModel)view).MeleeActivities = (data as WeaponData)?.MeleeSwings?.Select( swing => swing.Activity ).ToArray() );
		name = name["weapon_".Length..];
		if ( name.EndsWith( "_claw" ) )
			return Set<L4d.Claw>( WeaponBucket.Melee, WeaponHolds.Fists, w =>
			{
				w.ConfigureSwing( name == "tank_claw" );
				w.SwingOnSecondary = name == "charger_claw";
			},
				view => view.ReplaceHands = false, data.ViewModel );
		return name switch
		{
			"pistol" => Gun<L4d.Pistol>( WeaponBucket.Sidearm, "pistol" ),
			"pistol_dual" => Gun<L4d.DualPistols>( WeaponBucket.Sidearm, WeaponHolds.DualPistols ),
			"pistol_magnum" => Gun<L4d.Firearm>( WeaponBucket.Sidearm, "pistol" ),
			"smg" or "smg_mp5" or "smg_silenced" => Gun<SubmachineGun>( WeaponBucket.Primary, "smg", true ),
			"rifle" or "rifle_ak47" or "rifle_desert" => Gun<MagazineFirearm>( WeaponBucket.Primary, "rifle", true ),
			"rifle_sg552" => Gun<ScopedAssaultRifle>( WeaponBucket.Primary, "rifle", true ),
			"rifle_m60" => Gun<M60>( WeaponBucket.Primary, "rifle", true ),
			"hunting_rifle" or "sniper_awp" or "sniper_military" or "sniper_scout" => Gun<L4d.HuntingRifle>( WeaponBucket.ShotgunOrPrecision, "rifle" ),
			"autoshotgun" or "shotgun_spas" => Gun<L4d.AutoShotgun>( WeaponBucket.ShotgunOrPrecision, "shotgun", true ),
			"pumpshotgun" or "shotgun_chrome" => Gun<PumpShotgun>( WeaponBucket.ShotgunOrPrecision, "shotgun" ),
			"grenade_launcher" => Set<GrenadeLauncher>( WeaponBucket.Primary, "rifle", w =>
			{
				w.RecoilPitch = w.RecoilYaw = Vector2.Zero;
				w.Kind = Projectile.Kinds.Custom;
				w.AutoReload = true;
				w.AutoReloadDelay = data.CycleTime ?? w.PrimaryDelay;
			} ),
			"pipe_bomb" => Grenade<L4d.PipeBomb>( Projectile.Kinds.L4dPipeBomb ),
			"vomitjar" => Grenade<BileJar>( Projectile.Kinds.Custom ),
			"molotov" => Grenade<L4d.Molotov>( Projectile.Kinds.L4dMolotov ),
			"gascan" or "propanetank" or "oxygentank" or "fireworkcrate" => Supply<L4d.CarriedProp>( view => view.ReplaceHands = false ),
			"gnome" or "cola_bottles" => Supply<L4d.CarriedItem>(),
			"first_aid_kit" => Supply<L4d.FirstAidKit>(),
			"adrenaline" => Supply<Adrenaline>(),
			"pain_pills" => Supply<L4d.PainPills>( view => view.Fire = "eq_painpills_use" ),
			"chainsaw" => Set<Chainsaw>( WeaponBucket.Melee, WeaponHolds.MeleeTwoHanded, w =>
			{
				w.UsesAmmo = w.UsesClips = w.PrimaryAutomatic = true;
				w.Range = 50;
				w.AttackDamageTags = [DamageTags.Melee, "slash"];
				w.SwingDelay = w.MissSwingDelay = 0.1f;
			}, view => ((WeaponViewModel)view).MeleeActivities = ["ACT_VM_SWINGHIT"] ),
			"upgradepack_explosive" or "upgradepack_incendiary" => Set<AmmoUpgradePack>( WeaponBucket.Equipment, WeaponHolds.Item, w =>
			{
				w.UsesAmmo = w.UsesClips = false;
				w.Incendiary = name == "upgradepack_incendiary";
			} ),
			"defibrillator" => Supply<Equipment>(),
			_ => []
		};

		IEnumerable<EntityDefinition> Supply<T>( Action<SourceViewModel> view = null ) where T : Weapon, new() =>
			Set<T>( WeaponBucket.Equipment, WeaponHolds.Item, w => w.UsesAmmo = w.UsesClips = false, view );

		IEnumerable<EntityDefinition> Grenade<T>( Projectile.Kinds kind ) where T : L4d.SurvivorGrenade, new() =>
			Set<T>( WeaponBucket.Explosive, "throwable", w =>
			{
				w.Kind = kind;
				w.ProjectileModel = data.WorldModel;
				w.UsesClips = false;
				w.StartingAmmo = 1;
				w.ThrowReleaseDelay = 0.2f;
				w.ThrowRecovery = 1.3f;
				if ( kind == Projectile.Kinds.L4dPipeBomb ) w.ExplosionRadius = 400;
			} );

		IEnumerable<EntityDefinition> Gun<T>( WeaponBucket bucket, string hold, bool automatic = false ) where T : L4d.Firearm, new() =>
			Set<T>( bucket, hold, w =>
			{
				w.RecoilPitch = w.RecoilYaw = Vector2.Zero;
				w.TracerFrequency = 1;
				w.PrimaryAutomatic = automatic;
				if ( data.Bullets > 1 ) w.AttackDamageTags = [DamageTags.Bullet, "buckshot"];
				w.StowWhenEmpty = bucket is WeaponBucket.Primary or WeaponBucket.ShotgunOrPrecision;
				if ( w is L4d.HuntingRifle sniper && name is ("sniper_awp" or "sniper_scout") )
					sniper.ScopedFov = 40;
				if ( name == "rifle_desert" && data.CycleTime is { } interval )
				{
					// Retail repeats three-shot bursts every eleven 30 Hz simulation ticks.
					w.Burst = new( 3, interval, 11f / 30f );
				}
			} );

		IEnumerable<EntityDefinition> Set<T>( WeaponBucket bucket, string hold, Action<T> configure = null, Action<SourceViewModel> view = null, string world = null ) where T : Weapon, new()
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
				if ( w is L4d.CarriedItem carried )
				{
					carried.ThrowFromHullCenter = true;
					carried.UseLevelCarryPose = name is "gascan" or "cola_bottles";
				}
				if ( bucket is WeaponBucket.Primary or WeaponBucket.ShotgunOrPrecision )
					w.GameObject.AddComponent<UpgradedRounds>();
				if ( w is not L4d.Claw ) L4d.SurvivorShove.Configure<SurvivorShove>( w );
				configure?.Invoke( w );
			}, vm =>
			{
				vm.UseEmptyReload = bucket == WeaponBucket.Sidearm;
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
