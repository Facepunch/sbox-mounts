using System;

namespace Source1.R5;

/// <summary>Ensures all 1:1 Apex Legends gameplay systems (movement, vitals, Legends, HUD) are attached to the local player.</summary>
public static class ApexPlayerSystems
{
	public static void EnsureForPlayer( PlayerController player )
	{
		if ( !player.IsValid() || player.IsProxy ) return;
		if ( player.Components.Get<ApexPlayerMovement>() is null )
			player.AddComponent<ApexPlayerMovement>();
		if ( player.Components.Get<ApexPlayerVitals>() is null )
			player.AddComponent<ApexPlayerVitals>();
		if ( player.Components.Get<ApexLegendController>() is null )
			player.AddComponent<ApexLegendController>();
		if ( player.Components.Get<ApexLegendBody>() is null )
			player.AddComponent<ApexLegendBody>();
		if ( player.Components.Get<ApexPlayerHud>() is null )
			player.AddComponent<ApexPlayerHud>();
		if ( player.Components.Get<ApexMenuComponent>() is null )
			player.AddComponent<ApexMenuComponent>();
	}
}

/// <summary>Attached to every Apex Legends map so players automatically receive 1:1 Apex movement, vitals, Legends, and HUD on spawn.</summary>
[Title( "Apex Map Player Bootstrap" ), Category( "Source 1" )]
public sealed class ApexMapBootstrap : Component
{
	private TimeSince _nextCheck = 1f;
	private TimeSince _nextTrim = 10f;

	protected override void OnUpdate()
	{
		// Apex 3D skybox vistas live directly in world space (for true 32-bit Reversed-Z depth against the playable map),
		// spanning up to ~12.5M units (Olympus). Raise camera ZFar so distant mountains/planets never clip.
		if ( Scene?.Camera is { IsValid: true } mainCam && mainCam.ZFar < 25_000_000f )
			mainCam.ZFar = 25_000_000f;

		if ( _nextTrim >= 10f )
		{
			_nextTrim = 0;
			(Sandbox.Mounting.Directory.Get( "r5" ) as ApexMount)?.Assets?.TrimIdlePaks();
		}
		if ( _nextCheck < 0.75f ) return;
		_nextCheck = 0;
		foreach ( var cam in Scene.GetAllComponents<CameraComponent>() )
		{
			if ( cam.IsValid() && cam.ZFar < 25_000_000f )
				cam.ZFar = 25_000_000f;
		}
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( player.IsValid() && !player.IsProxy )
				ApexPlayerSystems.EnsureForPlayer( player );
		}
	}
}

public enum ApexLootKind { Armor, Helmet, Consumable }

public sealed record ApexLootDef(
	string Id,
	string Title,
	ApexLootKind Kind,
	ApexLootRarity Rarity,
	string ModelPath,
	ApexArmorTier Armor = ApexArmorTier.None,
	ApexHelmetTier Helmet = ApexHelmetTier.None,
	ApexConsumableKind Consumable = ApexConsumableKind.ShieldCell,
	int Count = 1
);

/// <summary>
/// Full Apex Legends tiered loot catalog (Evo/Body Shields Lv. 1–5, Helmets Lv. 1–4, Syringe, Med Kit,
/// Shield Cell, Shield Battery, Phoenix Kit, Ultimate Accelerant) + weighted tiered world spawner
/// for Supply Bins, Extended Bins, Care Packages, Death Boxes, Flyers, Loot Ticks, and MRVNs.
/// </summary>
[Library]
public static class ApexLoot
{
	private static readonly Dictionary<string, ApexLootDef> _byId;

	public static readonly ApexLootDef[] Catalog =
	[
		// Body Shields (Lv. 1 - 5)
		new( "armor_lv1", "Body Shield (Lv. 1 White)", ApexLootKind.Armor, ApexLootRarity.Common,
			"mdl/weapons_r5/loot/_master/w_loot_cha_shield_upgrade_body.rmdl", Armor: ApexArmorTier.Common ),
		new( "armor_lv2", "Body Shield (Lv. 2 Blue)", ApexLootKind.Armor, ApexLootRarity.Rare,
			"mdl/weapons_r5/loot/_master/w_loot_cha_shield_upgrade_body.rmdl", Armor: ApexArmorTier.Rare ),
		new( "armor_lv3", "Body Shield (Lv. 3 Purple)", ApexLootKind.Armor, ApexLootRarity.Epic,
			"mdl/weapons_r5/loot/_master/w_loot_cha_shield_upgrade_body.rmdl", Armor: ApexArmorTier.Epic ),
		new( "armor_lv4", "Body Shield (Lv. 4 Gold)", ApexLootKind.Armor, ApexLootRarity.Legendary,
			"mdl/weapons_r5/loot/_master/w_loot_cha_shield_upgrade_body.rmdl", Armor: ApexArmorTier.Legendary ),
		new( "armor_lv5", "Evo Shield (Lv. 5 Mythic Red)", ApexLootKind.Armor, ApexLootRarity.Mythic,
			"mdl/weapons_r5/loot/_master/w_loot_cha_shield_upgrade_body.rmdl", Armor: ApexArmorTier.Mythic ),

		// Helmets (Lv. 1 - 4)
		new( "helmet_lv1", "Helmet (Lv. 1 White)", ApexLootKind.Helmet, ApexLootRarity.Common,
			"mdl/weapons_r5/loot/_master/w_loot_cha_shield_upgrade_head.rmdl", Helmet: ApexHelmetTier.Common ),
		new( "helmet_lv2", "Helmet (Lv. 2 Blue)", ApexLootKind.Helmet, ApexLootRarity.Rare,
			"mdl/weapons_r5/loot/_master/w_loot_cha_shield_upgrade_head.rmdl", Helmet: ApexHelmetTier.Rare ),
		new( "helmet_lv3", "Helmet (Lv. 3 Purple)", ApexLootKind.Helmet, ApexLootRarity.Epic,
			"mdl/weapons_r5/loot/_master/w_loot_cha_shield_upgrade_head.rmdl", Helmet: ApexHelmetTier.Epic ),
		new( "helmet_lv4", "Helmet (Lv. 4 Gold)", ApexLootKind.Helmet, ApexLootRarity.Legendary,
			"mdl/weapons_r5/loot/_master/w_loot_cha_shield_upgrade_head.rmdl", Helmet: ApexHelmetTier.Legendary ),

		// Consumables
		new( "cons_syringe", "Syringe (x2)", ApexLootKind.Consumable, ApexLootRarity.Common,
			"mdl/weapons_r5/loot/w_loot_wep_iso_health_main_small.rmdl", Consumable: ApexConsumableKind.Syringe, Count: 2 ),
		new( "cons_medkit", "Med Kit", ApexLootKind.Consumable, ApexLootRarity.Rare,
			"mdl/weapons_r5/loot/w_loot_wep_iso_health_main_large.rmdl", Consumable: ApexConsumableKind.MedKit, Count: 1 ),
		new( "cons_cell", "Shield Cell (x2)", ApexLootKind.Consumable, ApexLootRarity.Common,
			"mdl/weapons_r5/loot/w_loot_wep_iso_shield_battery_small.rmdl", Consumable: ApexConsumableKind.ShieldCell, Count: 2 ),
		new( "cons_battery", "Shield Battery", ApexLootKind.Consumable, ApexLootRarity.Rare,
			"mdl/weapons_r5/loot/w_loot_wep_iso_shield_battery_large.rmdl", Consumable: ApexConsumableKind.ShieldBattery, Count: 1 ),
		new( "cons_phoenix", "Phoenix Kit", ApexLootKind.Consumable, ApexLootRarity.Epic,
			"mdl/weapons_r5/loot/w_loot_wep_iso_phoenix_kit_v1.rmdl", Consumable: ApexConsumableKind.PhoenixKit, Count: 1 ),
		new( "cons_ult_accel", "Ultimate Accelerant", ApexLootKind.Consumable, ApexLootRarity.Rare,
			"mdl/weapons_r5/loot/w_loot_wep_iso_ultimate_accelerant.rmdl", Consumable: ApexConsumableKind.UltAccelerant, Count: 1 ),
	];

	static ApexLoot()
	{
		_byId = Catalog.ToDictionary( d => d.Id, StringComparer.OrdinalIgnoreCase );
	}

	public static ApexLootDef Get( string id ) =>
		!string.IsNullOrEmpty( id ) && _byId.TryGetValue( id, out var def ) ? def : null;

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All()
	{
		foreach ( var def in Catalog )
		{
			var captured = def;
			yield return new( "r5", EntityKind.Pickup, $"r5_loot_{captured.Id}", captured.Title, captured.ModelPath, null )
			{
				Description = $"Apex Legends {captured.Rarity} {captured.Kind} — Press E to pick up",
				Build = p =>
				{
					p.AddModel( p.Root, bones: true );
					var col = p.Root.AddComponent<BoxCollider>();
					col.Center = new Vector3( 0, 0, 6 );
					col.Scale = new Vector3( 16, 16, 12 );
					p.Root.AddComponent<Rigidbody>();
					var pickup = p.Root.AddComponent<ApexLootPickup>();
					pickup.LootId = captured.Id;
					if ( p.Root.Components.GetInDescendantsOrSelf<SkinnedModelRenderer>() is { IsValid: true } sr )
						ApexLootPickup.ApplyTierVisuals( sr, captured );
				}
			};
		}
	}

	public static GameObject SpawnItem( Scene scene, string lootId, Vector3 position, Rotation rotation )
	{
		if ( !scene.IsValid() || Get( lootId ) is not { } def ) return null;

		var go = new GameObject( scene, false, $"r5_loot_{def.Id}" );
		go.WorldPosition = position;
		go.WorldRotation = rotation;

		var renderer = go.AddComponent<SkinnedModelRenderer>();
		ApexLootPickup.ApplyTierVisuals( renderer, def );
		var mounted = go.AddComponent<MountedModel>();
		mounted.MountName = "r5";
		mounted.ModelPath = def.ModelPath;
		mounted.Renderer = renderer;

		var col = go.AddComponent<BoxCollider>();
		col.Center = new Vector3( 0, 0, 6 );
		col.Scale = new Vector3( 16, 16, 12 );
		var rb = go.AddComponent<Rigidbody>();
		rb.Velocity = rotation.Forward * 65f + Vector3.Up * 85f;

		var pickup = go.AddComponent<ApexLootPickup>();
		pickup.LootId = def.Id;
		go.Enabled = true;
		return go;
	}

	/// <summary>Spawns a rarity-weighted Apex loot drop (gear, consumable, or weapon attachment) at a world location.</summary>
	public static GameObject SpawnTieredLoot( Scene scene, Vector3 pos, Rotation rot, ApexLootRarity minRarity = ApexLootRarity.Common, bool forceSupportItem = false )
	{
		if ( !scene.IsValid() ) return null;

		if ( forceSupportItem )
		{
			var supportPool = Catalog.Where( d => d.Kind == ApexLootKind.Consumable && d.Rarity >= minRarity ).ToArray();
			if ( supportPool.Length == 0 ) supportPool = Catalog.Where( d => d.Kind == ApexLootKind.Consumable ).ToArray();
			return SpawnItem( scene, supportPool[Random.Shared.Next( supportPool.Length )].Id, pos, rot );
		}

		// 55% gear / consumables, 45% weapon attachments
		if ( Random.Shared.Float() < 0.55f )
		{
			var pool = Catalog.Where( d => d.Rarity >= minRarity ).ToArray();
			if ( pool.Length == 0 ) pool = Catalog;
			return SpawnItem( scene, pool[Random.Shared.Next( pool.Length )].Id, pos, rot );
		}
		else
		{
			var attachPool = ApexAttachments.Catalog.Where( d => d.Rarity >= minRarity ).ToArray();
			if ( attachPool.Length == 0 ) attachPool = ApexAttachments.Catalog;
			return ApexAttachments.SpawnDrop( scene, attachPool[Random.Shared.Next( attachPool.Length )].Id, pos, rot );
		}
	}
}

/// <summary>Interactive pickup component for Apex Shields, Helmets, and Consumables with rarity glow &amp; swap drops.</summary>
[Title( "Apex Loot Pickup" ), Category( "Source 1" )]
public sealed class ApexLootPickup : Component, Component.IPressable
{
	[Property] public string LootId { get; set; } = "armor_lv2";
	private PointLight _glow;
	private SkinnedModelRenderer _renderer;
	private bool _materialsStyled;

	protected override void OnStart()
	{
		_renderer = Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
		if ( ApexLoot.Get( LootId ) is { } def )
		{
			ApplyTierVisuals( _renderer, def );
			_glow = AddComponent<PointLight>();
			_glow.LightColor = ApexAttachments.RarityColor( def.Rarity ) * 1.8f;
			_glow.Radius = 52f;
			_glow.Shadows = false;
		}
	}

	protected override void OnUpdate()
	{
		if ( _materialsStyled || !_renderer.IsValid() || _renderer.Model is not { IsValid: true } )
			return;

		if ( ApexLoot.Get( LootId ) is { } def )
			ApplyTierVisuals( _renderer, def );
		_materialsStyled = true;
	}

	/// <summary>
	/// Applies authentic Apex Legends tier coloring (White / Blue / Purple / Gold / Mythic Red)
	/// to Body/Evo Shield and Helmet ground drop models so every tier is unmistakably distinct.
	/// </summary>
	public static void ApplyTierVisuals( SkinnedModelRenderer renderer, ApexLootDef def )
	{
		if ( !renderer.IsValid() || def is null ) return;
		if ( def.Kind != ApexLootKind.Armor && def.Kind != ApexLootKind.Helmet ) return;

		var tierColor = def.Rarity switch
		{
			ApexLootRarity.Common => new Color( 0.94f, 0.96f, 1.00f ),
			ApexLootRarity.Rare => new Color( 0.16f, 0.56f, 1.00f ),
			ApexLootRarity.Epic => new Color( 0.72f, 0.24f, 1.00f ),
			ApexLootRarity.Legendary => new Color( 1.00f, 0.78f, 0.14f ),
			ApexLootRarity.Mythic => new Color( 1.00f, 0.16f, 0.14f ),
			_ => Color.White
		};

		// Keep solid armor skin (Skin 0) across all tiers; Skin 1 on w_loot_cha_shield_upgrade_body is a translucent holo material.
		if ( def.Kind == ApexLootKind.Armor && renderer.Model is { IsValid: true } mdl && mdl.MaterialGroupCount > 0 )
			renderer.MaterialGroup = "Skin 0";

		// Tint the model cleanly (r5_model.shader multiplies both albedo and emissive by VertexTint)
		// and also push matching R2EmissiveTint on the SceneObject for vivid tier trim glow.
		renderer.Tint = tierColor;
		if ( renderer.SceneObject is { } so && so.IsValid() )
		{
			var emissiveBoost = def.Rarity == ApexLootRarity.Common ? 1.8f : 3.2f;
			so.Attributes.Set( "R2EmissiveTint", new Vector4( tierColor.r * emissiveBoost, tierColor.g * emissiveBoost, tierColor.b * emissiveBoost, 1f ) );
		}
	}

	bool IPressable.CanPress( IPressable.Event e ) => ApexLoot.Get( LootId ) is not null;

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) =>
		ApexLoot.Get( LootId ) is { } def ? new( $"Pick up {def.Title}", "backpack", null ) : null;

	bool IPressable.Press( IPressable.Event e )
	{
		if ( ApexLoot.Get( LootId ) is not { } def ) return false;
		var player = e.Source.GameObject.Components.GetInAncestorsOrSelf<PlayerController>();
		if ( !player.IsValid() ) return false;

		ApexPlayerSystems.EnsureForPlayer( player );
		var vitals = player.Components.Get<ApexPlayerVitals>();
		if ( vitals is null ) return false;

		var dropPos = WorldPosition + Vector3.Up * 8f;
		var dropRot = WorldRotation;
		var scene = Scene;

		switch ( def.Kind )
		{
			case ApexLootKind.Armor:
				if ( !vitals.TryEquipArmor( def.Armor, out var prevArmor ) ) return false;
				GameObject.Destroy();
				if ( prevArmor != ApexArmorTier.None )
					ApexLoot.SpawnItem( scene, $"armor_lv{(int)prevArmor}", dropPos, dropRot );
				return true;

			case ApexLootKind.Helmet:
				if ( !vitals.TryEquipHelmet( def.Helmet, out var prevHelmet ) ) return false;
				GameObject.Destroy();
				if ( prevHelmet != ApexHelmetTier.None )
					ApexLoot.SpawnItem( scene, $"helmet_lv{(int)prevHelmet}", dropPos, dropRot );
				return true;

			case ApexLootKind.Consumable:
				vitals.AddConsumable( def.Consumable, def.Count );
				ApexMilesPlayer.Play( "FiringRangeMu1_UI_Box_PickUp_End_1P", player.GameObject, world: false, volume: 0.7f );
				GameObject.Destroy();
				return true;

			default:
				return false;
		}
	}
}
