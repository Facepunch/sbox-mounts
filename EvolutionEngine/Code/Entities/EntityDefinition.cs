using System;

namespace EvolutionEngine;

/// <param name="Name">The prefab's file name.</param>
/// <param name="Title">Shown in the spawn menu.</param>
/// <param name="Model">The main model's path in the game.</param>
/// <param name="Build">Adds the model and behaviour to the prefab.</param>
internal sealed record EntityDefinition( string Name, string Title, string Model, Action<EntityBuilder> Build )
{
	/// <summary>Other models it can't do without.</summary>
	public string[] OtherModels { get; init; } = [];

	public string Path => $"entities/items/{Name}.prefab";
}

/// <summary>The entities offered in the spawn menu. Health, blasts and restored amounts are the game's own.</summary>
internal static class Entities
{
	const float InchesPerMeter = 39.37008f;

	/// <summary>The game's blasts are made for enemies with far more health than anything in the Sandbox game.</summary>
	const float BlastScale = 0.2f;

	const string PickUps = "/Lotus/Types/PickUps/";
	const string Restoratives = "/Lotus/Types/Restoratives/";
	const string Gameplay = "/Lotus/Objects/Gameplay/";
	const string Fortress = "/Lotus/Objects/Grineer/GrineerFortress/";

	/// <summary>What crates and lockers can hold.</summary>
	static readonly string[] Supplies = ["health_restore", "shield_restore", "pistol_ammo", "rifle_ammo"];
	static readonly string[] RareSupplies = ["health_restore", "energy_restore", "ammo_restore"];

	static readonly EntityDefinition[] All =
	[
		Crate( "grineer_crate", "Grineer Crate", "/Lotus/Objects/Grineer/Props/GrnLootCrateA.fbx", PickUps + "MediumLootCrateGrnA", "/Lotus/Objects/Grineer/Props/GrnLootCrateADestroyed.fbx", Supplies ),
		Crate( "grineer_tall_crate", "Grineer Tall Crate", "/Lotus/Objects/Grineer/Props/GrnLootCrateB.fbx", PickUps + "MediumLootCrateGrnB", "/Lotus/Objects/Grineer/Props/GrnLootCrateBDestroyed.fbx", Supplies ),
		Crate( "orokin_rare_container", "Orokin Rare Container", "/Lotus/Objects/Orokin/Props/OroContainerRareA.fbx", PickUps + "UltraRareOrokinLootCrate", "/Lotus/Objects/Orokin/Props/OroContainerRareADamaged.fbx", RareSupplies, 3 ),
		Crate( "duviri_crate", "Duviri Crate", "/Lotus/Objects/Duviri/Gameplay/LootCrates/DUVxLootCrateA.fbx", "/Lotus/Types/Gameplay/Duviri/Resource/DuviriCrateItemContainerA", null, Supplies ),

		Barrel( "grineer_explosive_barrel", "Grineer Explosive Barrel", "/Lotus/Objects/Grineer/Props/GrnExplodingBarrel.fbx", "/Lotus/Objects/GrnExplodingBarrel", null ),
		Barrel( "corpus_explosive_barrel", "Corpus Explosive Barrel", "/Lotus/Objects/Guild/Props/CrpMegaExplodingBarrelB.fbx", "/Lotus/Objects/CrpMegaExplodingBarrel", "/Lotus/Objects/Guild/Props/CrpMegaExplodingBarrelBDestroyed.fbx" ),

		Locker( "orokin_locker", "Orokin Locker", "/Lotus/Objects/Orokin/Props/OroLocker/OrokinLockerStatic.fbx" ),
		Locker( "grineer_locker", "Grineer Locker", "/Lotus/Objects/Tau/SentientMoon/Grineer/Gameplay/STMxGrnLootLockerA.fbx" ),

		Restore( "health_restore", "Health Restore", "TeamHealRestore.fbx", "TeamHealTotem", RestorePickup.Kinds.Health ),
		Restore( "shield_restore", "Shield Restore", "TeamShieldRestore.fbx", "TeamShieldTotem", RestorePickup.Kinds.Armour ),
		// Nothing in s&box uses energy, so this recharges armour too.
		Restore( "energy_restore", "Energy Restore", "TeamEnergyRestore.fbx", "TeamEnergyTotem", RestorePickup.Kinds.Armour ),
		Restore( "ammo_restore", "Ammo Restore", "TeamAmmoRestore.fbx", "TeamAmmoTotem", RestorePickup.Kinds.AllAmmo ),
		Ammo( "pistol_ammo", "Pistol Ammo", "AmmoBoxA.fbx", "ammo/9mm.ammo", 24 ),
		Ammo( "rifle_ammo", "Rifle Ammo", "AmmoBoxC.fbx", "ammo/rifle.ammo", 60 ),

		Lamp( "ostron_lantern", "Ostron Lantern", "/Lotus/Objects/Ostron/Props/OstLanternGround.fbx", new Color( 1, 0.72f, 0.4f ), 300, 0 ),
		Lamp( "healing_lamp", "Healing Lamp", "/Lotus/Objects/Ostron/Props/ArloHealingLamp.fbx", new Color( 0.5f, 0.85f, 1 ), 200, 4 ),

		Turret( "grineer_turret", "Grineer Turret", hostile: true ),
		Turret( "hacked_grineer_turret", "Hacked Grineer Turret", hostile: false ),
		new( "grineer_shock_coil", "Grineer Shock Coil", Fortress + "GfsTurretElectric.fbx", e =>
		{
			var model = e.AddFixed();
			e.Root.AddComponent<ShockCoil>().TipHeight = model.Bounds.Maxs.z * 0.9f;
		} ),
		new( "grineer_console", "Grineer Console", "/Lotus/Objects/Grineer/Props/GrnControlConsoleAStand.fbx", e =>
		{
			e.AddFixed();
			e.Root.AddComponent<ControlConsole>();
		} )
	];

	public static void Register( MountContext context, WarframeMount mount )
	{
		foreach ( var definition in All )
		{
			if ( !definition.OtherModels.Append( definition.Model ).All( mount.ModelHeaders.Contains ) ) continue;
			var loader = new EntityPrefabLoader( definition );
			// The Sandbox game lists prefabs with this tag in its spawn menu.
			loader.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, definition.Path, loader );
		}
	}

	static EntityDefinition Crate( string name, string title, string model, string stats, string wreck, string[] contents, int count = 1 ) => new( name, title, model, e =>
	{
		e.AddLoose();
		var crate = e.Root.AddComponent<BreakableContainer>();
		crate.MaxHealth = crate.Health = e.Stats( stats ).Number( "Health" );
		crate.WreckModel = e.OptionalModel( wreck );
		crate.Contents = [.. contents];
		crate.ContentCount = count;
	} );

	static EntityDefinition Barrel( string name, string title, string model, string stats, string wreck ) => new( name, title, model, e =>
	{
		e.AddLoose();
		var values = e.Stats( stats );
		var barrel = e.Root.AddComponent<BreakableContainer>();
		barrel.MaxHealth = barrel.Health = values.Number( "Health" );
		barrel.WreckModel = e.OptionalModel( wreck );
		barrel.BlastDamage = values.Number( "DestroyDamage" ) * BlastScale;
		barrel.BlastRadius = values.Number( "DestroyDamageRadius" ) * InchesPerMeter;
	} );

	static EntityDefinition Locker( string name, string title, string model ) => new( name, title, model, e =>
	{
		e.AddFixed();
		var locker = e.Root.AddComponent<SupplyLocker>();
		locker.DisplayName = title;
		locker.Contents = [.. Supplies];
	} );

	static EntityDefinition Restore( string name, string title, string model, string stats, RestorePickup.Kinds kind ) => new( name, title, Gameplay + "Restoratives/" + model, e =>
	{
		e.AddLoose();
		var pickup = e.Root.AddComponent<RestorePickup>();
		pickup.Kind = kind;
		pickup.Amount = e.Stats( Restoratives + stats ).Number( "_amount" );
	} );

	static EntityDefinition Ammo( string name, string title, string model, string ammo, int amount ) => new( name, title, Gameplay + model, e =>
	{
		e.AddLoose();
		var pickup = e.Root.AddComponent<RestorePickup>();
		pickup.Kind = RestorePickup.Kinds.Ammo;
		pickup.AmmoPath = ammo;
		pickup.Amount = amount;
	} );

	static EntityDefinition Lamp( string name, string title, string model, Color color, float radius, float healing ) => new( name, title, model, e =>
	{
		var bounds = e.AddLoose().Bounds;
		var lamp = e.Root.AddComponent<SwitchableLamp>();
		lamp.DisplayName = title;
		lamp.HealthPerSecond = healing;
		lamp.Light = e.AddLight( bounds.Center.WithZ( bounds.Mins.z + bounds.Size.z * 0.7f ), color, radius );
	} );

	static EntityDefinition Turret( string name, string title, bool hostile ) => new( name, title, Fortress + "GfsTurretMount.fbx", e =>
	{
		var turret = e.Root.AddComponent<SentryTurret>();
		turret.Hostile = hostile;
		turret.Mount = e.AddPart( e.Root, "mount", Fortress + "GfsTurretMount.fbx", Vector3.Zero );
		// The game's own placeable version puts the gun 0.7 m above the mount.
		turret.Gun = e.AddPart( turret.Mount, "gun", Fortress + "GfsTurretGun.fbx", Vector3.Up * 0.7f * InchesPerMeter );
	} ) { OtherModels = [Fortress + "GfsTurretGun.fbx"] };
}
