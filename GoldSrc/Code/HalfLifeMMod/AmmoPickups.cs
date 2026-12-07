using GoldSrc.HalfLife;

namespace GoldSrc.HalfLifeMMod;

internal static class AmmoPickups
{
	const string StackModel = "models/w_ammo_stack.mdl";

	// The original DLL selects a body on the shared model and sets the campaign pickup amount.
	static readonly (string ClassName, string Title, string Pool, int Amount, string Sound, int Body)[] Definitions =
	[
		("ammo_9mmclip", "9mm Pistol Magazine", "9mm", 17, "glock", 0),
		("ammo_357sl", ".357 Speedloader", "357", 6, "speedloader", 1),
		("ammo_357", ".357 Ammo Box", "357", 6, "python", 2),
		("ammo_9mmar", "MP5 Magazine", "9mm", 50, "mp5", 3),
		("ammo_9mmbox", "9mm Ammo Box", "9mm", 200, "9mmbox", 4),
		("ammo_argrenades", "MP5 Grenades", "argrenades", 2, "mp5gren", 5),
		("ammo_mp5grenadebox", "MP5 Grenade Box", "argrenades", 5, "mp5gren", 6),
		("ammo_buckshotshells", "Loose Shotgun Shells", "buckshot", 3, "sshells", 7),
		("ammo_buckshot", "Shotgun Shells", "buckshot", 12, "shotgun", 8),
		("ammo_buckshotbox", "Shotgun Shell Box", "buckshot", 60, "shotgun", 9),
		("ammo_crossbow", "Crossbow Bolts", "bolts", 5, "crossbow", 10),
		("ammo_rpgclip", "RPG Rocket", "rockets", 1, "rpg", 11),
		("ammo_rpgrockets", "RPG Rocket Bundle", "rockets", 3, "rpg", 12),
		("ammo_gaussclip", "Uranium", "uranium", 20, "uranium", 13),
		("ammo_egonclip", "Uranium Box", "uranium", 60, "uranium", 14),
	];

	internal static string CanonicalClass( string name ) => name switch
	{
		"ammo_glockclip" => "ammo_9mmclip",
		"ammo_mp5clip" => "ammo_9mmar",
		"ammo_mp5grenades" => "ammo_argrenades",
		_ => name
	};

	internal static void Mount( MountContext context, Dictionary<string, string> models )
	{
		if ( !models.TryGetValue( StackModel, out var path ) ) return;
		foreach ( var (name, title, pool, amount, sound, body) in Definitions )
		{
			var item = new AmmoPickupLoader( title, path, pool, amount, pickupSound: $"weapons/weapon_pickupammo_{sound}.wav", studioBody: body );
			item.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, $"entities/items/{name}.prefab", item );
		}
	}
}
