using System;

namespace Source1.Valve;

public sealed partial class Left4Dead2
{
	internal override (string Model, Func<GameObject, Component> Configure)? MapPickup( string className )
	{
		if ( className == "weapon_ammo_spawn" )
			return ("models/props/terror/ammo_stack.mdl", go => go.AddComponent<L4d2.AmmoPile>());
		if ( className is not ("weapon_smg_spawn" or "weapon_smg_silenced_spawn" or "weapon_smg_mp5_spawn"
			or "weapon_rifle_spawn" or "weapon_rifle_ak47_spawn" or "weapon_rifle_desert_spawn" or "weapon_rifle_sg552_spawn") )
			return null;

		var weapon = className[..^"_spawn".Length];
		return (FindWeaponScript( null, null, null, weapon )?.WorldModel, go =>
		{
			var rack = go.AddComponent<L4d2.WeaponRack>();
			rack.WeaponPath = $"mount://{Ident}/entities/weapons/{weapon["weapon_".Length..]}.prefab";
			return rack;
		});
	}

	internal override Component CreateMapPoint( MapEntity entity, GameObject world, BspFile bsp, string contentRoot )
	{
		// Worldspawn is the first BSP entity and has already been handled by the
		// shared loader. Carry its daylight setting onto the playable world.
		if ( !world.Tags.Has( "l4d_daylight" ) && bsp.Entities.FirstOrDefault()?.Get( "timeofday" ) is "2" or "3" or "4" )
			world.Tags.Add( "l4d_daylight" );

		var name = entity.Get( "classname" ) switch
		{
			"prop_minigun_l4d1" => "minigun",
			"prop_minigun" or "prop_mounted_machine_gun" => "mounted_machine_gun",
			_ => null
		};
		return name is null || bsp.IsSkyboxPosition( entity.Vector( "origin" ) ) ? null : MapLoader.CreateMountedGun( entity, world, Ident, name );
	}

	private protected override bool AdditionalWeaponScript( string path ) => path.StartsWith( "scripts/melee/" ) && path.EndsWith( ".txt" );
	private protected override string WeaponScriptBlock( string path ) => AdditionalWeaponScript( path ) ? "MeleeWeaponData" : "WeaponData";

	private protected override IEnumerable<EntityDefinition> WeaponDefinitions( IEnumerable<SourceModelWeaponData> scripts ) =>
		scripts.SelectMany( L4d2.Prefabs.Weapons.For );

	private protected override IEnumerable<(string Path, string Hud, SourceModelWeaponData Data)> WeaponDefinitions( VmtNode root, string path, SkillConfig skill )
	{
		foreach ( var entry in base.WeaponDefinitions( root, path, skill ) )
		{
			Left4Dead.ConfigureClawScript( entry.Data );
			if ( AdditionalWeaponScript( path ) )
				entry.Data.CycleTime = new VmtParameters( root.Values, path ).Float( "refire_delay" );
			yield return entry;
		}
		if ( root?.Values.GetValueOrDefault( "viewmodel_dual" ) is not { } view
			|| root.Values.GetValueOrDefault( "playermodel_dual" ) is not { } world ) yield break;

		var dualPath = Path.ChangeExtension( path, null ) + "_dual.txt";
		var pair = ReadWeaponScript( root, dualPath, skill );
		pair.ViewModel = ScriptManifest.ContentPath( view );
		world = ScriptManifest.ContentPath( world );
		if ( GetContentPath( world ) is not null ) pair.WorldModel = world;
		Left4Dead.ConfigurePairedPistols( pair );
		yield return (dualPath, "weapon_dual", pair);
	}

	internal override ViewModel AddWeaponViewModel( GameObject root )
	{
		var view = root.AddComponent<L4d2.WeaponViewModel>();
		view.AdditionalActivityPrefix = "ACT_VM_MELEE";
		return view;
	}

	internal override void ConfigureSequenceEvents( SourceModelSequenceData[] sequences )
	{
		// Some viewmodels tag only the firing layer. Its matching full sequence supplies the base pose.
		const string attack = "ACT_VM_PRIMARYATTACK";
		if ( !sequences.Any( s => s.Activity == attack ) )
		{
			var layer = sequences.FirstOrDefault( s => s.Activity == attack + "_LAYER" && s.Name.EndsWith( "_layer", System.StringComparison.OrdinalIgnoreCase ) );
			if ( layer is not null && sequences.FirstOrDefault( s => !s.Delta && string.IsNullOrEmpty( s.Activity )
				&& string.Equals( s.Name, layer.Name[..^6], System.StringComparison.OrdinalIgnoreCase ) ) is { } full )
				full.Activity = attack;
		}

		Left4Dead.CopyActionEvents( sequences, L4d2.WeaponViewModel.ActionLayer );
	}

	protected internal override bool UseDrawSequenceDuration => true;

	internal override SourceModelWeaponData CreateWeaponData( VmtParameters script, VmtNode root ) =>
		new L4d2.WeaponData( script, root.GetBlock( "CharacterViewmodelAddon" )?.Values )
		{
			MeleeIdle = script.String( "activity_idle" ),
			MeleeCrouch = script.String( "activity_crouchidle" ),
			MeleeShove = root.GetBlock( "secondaryattacks" )?.Children.FirstOrDefault()?.Values.GetValueOrDefault( "player_activity_idle" ),
			MeleeSwings = root.GetBlock( "primaryattacks" )?.Children.Select( node =>
			{
				var attack = new VmtParameters( node.Values, "" );
				return new L4d2.Melee.Swing( attack.String( "activity" ), attack.String( "startdir" ), attack.String( "enddir" ),
					attack.Float( "starttime" ), attack.Float( "endtime" ), attack.String( "player_activity_idle" ), attack.String( "player_activity" ) );
			} ).Where( swing => !string.IsNullOrEmpty( swing.Activity ) ).ToArray(),
			DealsClubDamage = script.String( "damage_flags" )?.Split( '|' )
				.Any( part => int.TryParse( part, out var flags ) && (flags & (1 << 7)) != 0 ) == true, // DMG_CLUB
			MeleeDamageFlags = script.String( "damage_flags" )?.Split( '|' )
				.Aggregate( 0, ( all, part ) => int.TryParse( part, out var flags ) ? all | flags : all ) ?? 0,
			Decapitates = script.Integer( "decapitates" ) != 0,
			CasingEffect = script.String( "EjectBrassEffect" ),
			FirstPersonFlash = script.String( "MuzzleFlashEffect_1stPerson" ),
			WorldMuzzleParticle = script.String( "MuzzleFlashEffect_3rdPerson" )
		};

	internal override void ApplyWeaponDefaults( BaseCombatWeapon weapon, WeaponSetup setup, string worldModel )
	{
		if ( weapon is L4d2.Melee && Sounds.WeaponSound( setup.Data, "melee_miss" ) is { } swing )
			weapon.AttackSound = swing;
		if ( weapon is L4d.Firearm gun && setup.Data is L4d.WeaponData data )
		{
			gun.MuzzleFlashParticle = data.FirstPersonFlash;
			gun.ReloadInterruptDelay = 0.1f;
			if ( data.WeaponType?.Equals( "pistol", System.StringComparison.OrdinalIgnoreCase ) == true && data.CycleTime is { } cycle )
				gun.LastRoundDelay = data.ClassName == "weapon_pistol_dual" ? 0.2f : cycle * 1.5f;
		}
	}

	private protected override (string Title, int? Capacity) AmmoDefaults( string ammo ) => ammo.ToUpperInvariant() switch
	{
		"AMMO_TYPE_SMG" => ("Submachine Gun Ammo", 650),
		"AMMO_TYPE_ASSAULTRIFLE" => ("Assault Rifle Ammo", 360),
		"AMMO_TYPE_SHOTGUN" => ("Pump Shotgun Shells", 72),
		"AMMO_TYPE_AUTOSHOTGUN" => ("Automatic Shotgun Shells", 90),
		"AMMO_TYPE_HUNTINGRIFLE" => ("Hunting Rifle Ammo", 150),
		"AMMO_TYPE_SNIPERRIFLE" => ("Sniper Rifle Ammo", 180),
		"AMMO_TYPE_GRENADELAUNCHER" => ("Grenade Launcher Ammo", 30),
		"AMMO_TYPE_M60" => ("M60 Ammo", 0),
		"AMMO_TYPE_MOLOTOV" => ("Molotov", 1),
		"AMMO_TYPE_VOMITJAR" => ("Bile Jar", 1),
		"AMMO_TYPE_PIPEBOMB" => ("Pipe Bomb", 1),
		_ => base.AmmoDefaults( ammo )
	};

	internal override string WeaponHoldName( string name, SourceModelWeaponData script ) => name switch
	{
		// The retail MP5 uses the rifle stance despite its SMG animation extension.
		"rifle" or "rifle_ak47" or "rifle_desert" or "smg_mp5" => "rifle",
		"smg" or "smg_silenced" => "smg",
		"hunting_rifle" or "sniper_awp" or "sniper_scout" => "sniper",
		"rifle_m60" => "sniper_military",
		"grenade_launcher" => name,
		_ when script is L4d2.WeaponData { MeleeSwings.Length: > 0 } => name,
		"chainsaw" => name,
		"sniper_military" or "rifle_sg552" => name,
		"pistol" or "pistol_magnum" => "pistol",
		"pumpshotgun" or "shotgun_chrome" => "pumpshotgun",
		"autoshotgun" or "shotgun_spas" => "shotgun",
		"pipe_bomb" or "molotov" or "vomitjar" => "gren",
		"first_aid_kit" => "firstaidkit",
		"upgradepack_explosive" or "upgradepack_incendiary" => "upgradepack",
		"defibrillator" => name,
		"pain_pills" => "pills",
		"adrenaline" => name,
		"gascan" or "propanetank" or "fireworkcrate" => "gascan",
		"oxygentank" => "o2",
		"gnome" => name,
		"cola_bottles" => "cola",
		_ => null
	};
}
