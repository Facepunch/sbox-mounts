using System;
using System.Collections.Generic;

namespace SithEngine;

public readonly record struct SithWeaponCatalogEntry(
	string Id,
	Type WeaponType,
	string AmmoPath,
	int PowerupAmmo,
	int NpcDropAmmo,
	string PickupSoundWav )
{
	public string PrefabUrl => $"mount://jkdf2/entities/weapons/{Id}.prefab";
}

/// <summary>
/// Single ground-truth lookup for JKDF2 weapon prefab URLs, full powerup ammo (pow_*.cog),
/// NPC-drop ammo (pow_d*.cog), and pickup sounds.
/// </summary>
public static class SithWeaponCatalog
{
	private static readonly SithWeaponCatalogEntry[] Entries =
	[
		new( "fists", typeof( SithFists ), null, 0, 0, null ),
		new( "lightsaber", typeof( SithLightsaber ), null, 0, 0, "thrmlpu2.wav" ),
		new( "bryar_pistol", typeof( SithBryarPistol ), "mount://jkdf2/ammo/energy.ammo", 10, 10, "thrmlpu2.wav" ),
		new( "stormtrooper_rifle", typeof( SithStormtrooperRifle ), "mount://jkdf2/ammo/energy.ammo", 24, 12, "thrmlpu2.wav" ),
		new( "thermal_detonator", typeof( SithThermalDetonator ), "mount://jkdf2/ammo/thermaldetonators.ammo", 3, 3, "thrmlpu2.wav" ),
		new( "bowcaster", typeof( SithBowcaster ), "mount://jkdf2/ammo/power.ammo", 16, 8, "thrmlpu2.wav" ),
		new( "imperial_repeater", typeof( SithRepeater ), "mount://jkdf2/ammo/power.ammo", 24, 12, "powerpu1.wav" ),
		new( "rail_detonator", typeof( SithRailDetonator ), "mount://jkdf2/ammo/railcharges.ammo", 6, 3, "powerpu1.wav" ),
		new( "sequencer_charge", typeof( SithSequencerCharge ), "mount://jkdf2/ammo/sequencercharges.ammo", 5, 5, "thrmlpu2.wav" ),
		new( "concussion_rifle", typeof( SithConcussionRifle ), "mount://jkdf2/ammo/power.ammo", 32, 16, "crpickup01.wav" ),
	];

	public static readonly string[] AllAmmoPaths =
	[
		"mount://jkdf2/ammo/energy.ammo",
		"mount://jkdf2/ammo/power.ammo",
		"mount://jkdf2/ammo/railcharges.ammo",
		"mount://jkdf2/ammo/thermaldetonators.ammo",
		"mount://jkdf2/ammo/sequencercharges.ammo",
	];

	private static readonly Dictionary<Type, SithWeaponCatalogEntry> ByType = BuildByType();

	private static Dictionary<Type, SithWeaponCatalogEntry> BuildByType()
	{
		var dict = new Dictionary<Type, SithWeaponCatalogEntry>( Entries.Length );
		foreach ( var e in Entries )
			dict[e.WeaponType] = e;
		return dict;
	}

	public static bool TryGet( Type weaponType, out SithWeaponCatalogEntry entry )
	{
		if ( weaponType is not null && ByType.TryGetValue( weaponType, out entry ) )
			return true;

		entry = default;
		return false;
	}

	public static string GetPrefabUrl( Type weaponType )
	{
		return TryGet( weaponType, out var e ) ? e.PrefabUrl : null;
	}

	public static string GetPickupSoundWav( Type weaponType )
	{
		return TryGet( weaponType, out var e ) ? e.PickupSoundWav : "thrmlpu2.wav";
	}
}
