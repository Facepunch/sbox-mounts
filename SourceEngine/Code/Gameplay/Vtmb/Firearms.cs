using System;

namespace Source1.Vtmb;

/// <summary>
/// Bloodlines' guns, each named after its item (item_w_glock_17c) so a map's <c>additionalequipment</c> names its prefab.
/// Stats come from the item file (see <see cref="WeaponItem"/>); the first-person model has no fingers, so the shared male hands play beside it (<see cref="ViewHands"/>), and characters
/// hold the item's wield model on their own skeleton.
/// The crossbows and the flamethrower fire projectiles and fire, which aren't covered here.
/// </summary>
[Library]
public static class Firearms
{
	internal enum Kind { Pistol, Smg, Rifle, Shotgun, Sniper }

	/// <summary>
	/// Item, title, model folder and file stem, kind, and the suffix of the characters' activities for it: the game's
	/// <c>ACT_IDLE_GLOCK</c>, <c>ACT_RANGE_ATTACK_M37</c> and so on (the .38 uses the SMITH set, both SMGs the SUBMACHINEGUN one).
	/// </summary>
	static readonly (string Item, string Title, string View, string Wield, string Ground, Kind Kind, string Activity)[] Guns =
	[
		("item_w_thirtyeight", "Colt Police Positive Special", "ThirtyEight/view/v_ThirtyEight", "ThirtyEight/wield/w_m_ThirtyEight", "ThirtyEight/ground/g_ThirtyEight", Kind.Pistol, "SMITH"),
		("item_w_glock_17c", "GLOCK 19", "pistol_glock/view/v_pistol_glock", "pistol_glock/wield/w_m_pistol_glock", "pistol_glock/ground/g_pistol_glock", Kind.Pistol, "GLOCK"),
		("item_w_colt_anaconda", "Colt Anaconda", "anaconda/view/v_anaconda", "anaconda/wield/w_m_anaconda", "anaconda/ground/g_anaconda", Kind.Pistol, "ANACONDA"),
		("item_w_deserteagle", "IMI Desert Eagle", "desert_eagle/view/v_desert_eagle", "desert_eagle/wield/w_m_deserteagle", "desert_eagle/ground/g_desert_eagle", Kind.Pistol, "DESERTEAGLE"),
		("item_w_uzi", "IMI Uzi", "submachine_uzi/view/v_submachine_uzi", "submachine_uzi/wield/w_m_submachine_uzi", "submachine_uzi/ground/g_uzi", Kind.Smg, "SUBMACHINEGUN"),
		("item_w_mac_10", "Ingram MAC-10", "submachine_mac10/view/v_submachine_mac10", "submachine_mac10/wield/w_m_submachine_mac10", "submachine_mac10/ground/g_submachine_mac10", Kind.Smg, "SUBMACHINEGUN"),
		("item_w_ithaca_m_37", "Ithaca M37", "m37/view/v_m37", "m37/wield/w_m_m37", "m37/world/w_m37", Kind.Shotgun, "M37"),
		("item_w_supershotgun", "Franchi SPAS-15", "supershotgun/view/v_supershotgun", "supershotgun/wield/w_m_supershotgun", "supershotgun/ground/g_supershotgun", Kind.Shotgun, "SUPERSHOTGUN"),
		("item_w_steyr_aug", "Steyr AUG A1", "rifle_steyraug/view/v_rifle_steyraug", "rifle_steyraug/wield/w_m_rifle_steyraug", "rifle_steyraug/ground/g_rifle_steyraug_r", Kind.Rifle, "STEYR"),
		("item_w_remington_m_700", "Remington M700", "rifle_rem700/view/v_rifle_rem700", "rifle_rem700/wield/w_m_rifle_rem700", "rifle_rem700/ground/g_rifle_rem700", Kind.Sniper, "REM700"),
	];

	/// <summary>Whether <paramref name="item"/> (an <c>item_w_*</c> name) is a firearm with a prefab.</summary>
	internal static bool Has( string item ) => Guns.Any( x => x.Item.Equals( item, StringComparison.OrdinalIgnoreCase ) );

	/// <summary>The activity suffix characters use while holding <paramref name="weapon"/>, from the item prefab it was made from.</summary>
	internal static string ActivitySuffix( BaseCombatWeapon weapon )
	{
		var item = weapon?.GameObject.PrefabInstanceSource is { Length: > 0 } source ? Path.GetFileNameWithoutExtension( source ) : null;
		return item is null ? null : Guns.FirstOrDefault( x => x.Item.Equals( item, StringComparison.OrdinalIgnoreCase ) ).Activity;
	}

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All() => Guns.SelectMany( gun =>
	{
		var view = $"models/weapons/{gun.View}.mdl";
		var world = $"models/weapons/{gun.Wield}.mdl";
		var ground = $"models/weapons/{gun.Ground}.mdl";
		var bucket = gun.Kind switch
		{
			Kind.Pistol => WeaponBucket.Sidearm,
			Kind.Shotgun or Kind.Sniper => WeaponBucket.ShotgunOrPrecision,
			_ => WeaponBucket.Primary
		};
		VtmbWeaponData Item() => (Sandbox.Mounting.Directory.Get( "vtmb" ) as SourceGameMount)?.FindWeaponScript( view, world, null, gun.Item ) as VtmbWeaponData;
		return EntityPrefab.WeaponSet<BulletWeapon>( "vtmb", bucket, gun.Item, gun.Title, world, view, w =>
		{
			var item = Item();
			w.DisplayName = item?.PrintName ?? gun.Title;
			w.CanCancelReload = false;
			w.HoldType = gun.Kind switch { Kind.Pistol => "pistol", Kind.Shotgun => "shotgun", _ => "rifle" };
			// Lying on the ground it's the item's playermodel; held, the wield model rides the holder's skeleton.
			if ( w.DroppedGameObject?.GetComponent<MountedModel>() is { } dropped )
			{
				dropped.ModelPath = item?.DroppedModel ?? ground;
				dropped.FallbackModelPath = world;
			}
			Configure( w, gun.Kind, item );
		}, v =>
		{
			v.WeaponClass = gun.Item;
			v.ReplaceHands = false;
			// The view models' activities pick the clips; these are their labels as fallbacks.
			v.Idle = "idle01";
			v.Draw = "draw01";
			v.Fire = "fire01";
			v.DryFire = "dryfire01";
			v.Reload = "reload01";
			if ( Item() is { ReloadSingle: true } )
			{
				v.IsIncremental = true;
				v.Reload = "reload_begin";
				v.ReloadInsert = "reload";
				v.ReloadEnd = "reload_complete";
			}
			v.TracerEffect = GameObject.GetPrefab( "prefabs/effects/default_tracer.prefab" );
			// The gun has no fingers of its own: the character's hands play beside it.
			ViewHands.AddTo( v, view );
		}, worldEffects: true ).Select( entity => entity.Kind switch
		{
			EntityKind.Weapon => entity with { PreviewModel = ground },
			EntityKind.WorldModel => entity with
			{
				Build = p =>
				{
					entity.Build( p );
					p.Root.GetComponent<WeaponWorldModel>( true ).RightHandBone = "Bip01 R Hand";
				}
			},
			_ => entity
		} );
	} );

	static void Configure( BulletWeapon w, Kind kind, VtmbWeaponData item )
	{
		var spread = item?.SpreadAngle ?? 4;
		w.Ballistics = w.Ballistics with
		{
			Range = 56755.84f,
			Radius = 0,
			Force = Hl2.Prefabs.Weapons.BulletImpulse,
			// SpreadAngle is the cone's full width.
			SpreadBase = new( spread * 0.5f, spread * 0.5f ),
			SpreadGrowth = Vector2.Zero,
			SpreadRecovery = 0,
		};
		if ( item?.ReloadTime is { } reload )
			w.ReloadTime = item.ReloadSingle && item.ClipSize > 0 ? reload / item.ClipSize : reload;

		// NPC_Attack_Rate_Min/Max is the pause between an NPC's attacks; an automatic gun's attack is a short burst.
		var automatic = item?.FullAuto == true;
		w.Npc = w.Npc with
		{
			MinRange = 0,
			MaxRange = kind switch { Kind.Shotgun => 800, Kind.Pistol or Kind.Smg => 1500, Kind.Rifle => 2500, _ => 4096 },
			BurstMin = automatic ? 3 : 1,
			BurstMax = automatic ? 6 : 1,
			RestMin = item?.NpcRestMin ?? 1,
			RestMax = item?.NpcRestMax ?? 2,
		};
	}
}
