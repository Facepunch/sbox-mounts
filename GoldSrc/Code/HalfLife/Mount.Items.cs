using GoldSrc.HalfLife;

namespace GoldSrc;

public abstract partial class HalfLifeGameMount : GameMount
{
	internal override string BaseGame => "hl1";

	internal override void MountGameEntities( MountContext context, GameplayModels models )
	{
		context.Add( ResourceType.GameResource, Rifle.GrenadeAmmoPath, new AmmoLoader( "AR grenades", 10 ) );
		MountAmmoPickups( context, models );
		MountSuitItems( context, models );
	}

	private static void MountSuitItems( MountContext context, GameplayModels models )
	{
		(string ClassName, string Title, string Model)[] pickups =
		[
			("item_healthkit", "Health Kit", "w_medkit"),
			("item_airtank", "Air Tank", "w_oxygen"),
			("item_antidote", "Antidote", "w_antidote"),
			("item_security", "Security Card", "w_security"),
			("item_battery", "HEV Battery", "w_battery"),
			("item_suit", "HEV Suit", "w_suit"),
			("item_longjump", "Long Jump Module", "w_longjump"),
		];
		foreach ( var (className, title, model) in pickups )
		foreach ( var variant in models.Variants( $"models/{model}.mdl" ) )
		{
			var loader = new SuitItemLoader( className, variant.Title( title ), variant.Path );
			loader.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, $"entities/items/{variant.Name( className )}.prefab", loader );
		}
	}

	private static void MountAmmoPickups( MountContext context, GameplayModels models )
	{
		(string ClassName, string Title, string Model, string Pool, int Amount)[] pickups =
		[
			("ammo_9mmclip", "9mm Pistol Magazine", "w_9mmclip", "9mm", 17),
			("ammo_9mmar", "MP5 Magazine", "w_9mmarclip", "9mm", 50),
			("ammo_9mmbox", "9mm Ammo Box", "w_chainammo", "9mm", 200),
			("ammo_argrenades", "MP5 Grenades", "w_argrenade", "argrenades", 2),
			("ammo_buckshot", "Shotgun Shells", "w_shotbox", "buckshot", 12),
			("ammo_357", ".357 Rounds", "w_357ammobox", "357", 6),
			("ammo_gaussclip", "Uranium", "w_gaussammo", "uranium", 20),
			("ammo_egonclip", "Uranium Box", "w_chainammo", "uranium", 20),
			("ammo_crossbow", "Crossbow Bolts", "w_crossbow_clip", "bolts", 5),
			("ammo_rpgclip", "RPG Rocket", "w_rpgammo", "rockets", 1),
		];
		foreach ( var (className, title, model, pool, amount) in pickups )
		foreach ( var variant in models.Variants( $"models/{model}.mdl" ) )
		{
			var loader = new AmmoPickupLoader( variant.Title( title ), variant.Path, pool, amount, className == "ammo_rpgclip" ? 1 : 0 );
			loader.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, $"entities/items/{variant.Name( className )}.prefab", loader );
		}
	}
}
