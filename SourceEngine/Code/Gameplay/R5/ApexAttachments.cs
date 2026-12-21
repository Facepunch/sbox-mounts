using System;

namespace Source1.R5;

public enum ApexAttachmentSlot { Optic, Barrel, Laser, Mag, Bolt, Stock, HopUp }
public enum ApexLootRarity { Common = 1, Rare = 2, Epic = 3, Legendary = 4, Mythic = 5 }
public enum ApexOpticReticle
{
	None,
	Classic1x,
	Bruiser2x,
	Holo1x,
	VarHolo1x2x,
	DigiThreat1x,
	Ranger3x,
	Aog2x4x,
	Sniper6x,
	Sniper4x8x,
	DigiSniper4x10x,
}
public enum ApexHopUpKind { None, Turbocharger, Skullpiercer, Hammerpoint, Disruptor, Selectfire, AnvilReceiver, DoubleTap }

/// <summary>Definition of a real Apex Legends weapon attachment (loot model, weapon bodygroup, optic RUI, and gameplay modifiers).</summary>
public sealed record ApexAttachmentDef(
	string Id,
	string Title,
	ApexAttachmentSlot Slot,
	ApexLootRarity Rarity,
	string LootModel,
	string[] BodyGroups,
	string[] RuiMeshHints = null,
	ApexOpticReticle Reticle = ApexOpticReticle.None,
	float ZoomFov = 0f,
	float AltZoomFov = 0f,
	float RecoilScale = 1f,
	float HipSpreadScale = 1f,
	float ClipBonusPct = 0f,
	float ReloadScale = 1f,
	ApexAmmoTheme? AmmoFilter = null,
	ApexHopUpKind HopUp = ApexHopUpKind.None,
	float FireRateScale = 1f,
	float AdsScale = 1f,
	float DeployScale = 1f,
	bool IsSniperStock = false,
	bool AutoReloadHolstered = false,
	bool SlideReloadShell = false
);

/// <summary>Catalog, strict 1:1 per-weapon compatibility validator, and pickup entity definitions for all Apex Legends weapon attachments.</summary>
[Library]
public static class ApexAttachments
{
	private static readonly Dictionary<string, ApexAttachmentDef> _byId;

	public static readonly ApexAttachmentDef[] Catalog =
	[
		// Optics (10 authentic Apex Legends sights)
		new( "optic_1x_hcog", "1x HCOG \"Classic\"", ApexAttachmentSlot.Optic, ApexLootRarity.Common,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_optic_cq_hcog_r1.rmdl",
			["sight_hcog_og", "sight_hcog_classic", "optic_cq_hcog_classic"],
			["hcog_classic_sights", "hcog_classic"],
			ApexOpticReticle.Classic1x, ZoomFov: 60f ),
		new( "optic_2x_hcog", "2x HCOG \"Bruiser\"", ApexAttachmentSlot.Optic, ApexLootRarity.Rare,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_optic_cq_hcog_r2.rmdl",
			["sight_hcog", "sight_hcog_bruiser", "optic_cq_hcog_bruiser"],
			["hcog2_rui_upper", "hcog_bruiser"],
			ApexOpticReticle.Bruiser2x, ZoomFov: 38.6f ),
		new( "optic_1x_holo", "1x Holo", ApexAttachmentSlot.Optic, ApexLootRarity.Common,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_optic_cq_holo_var.rmdl",
			["sight_holo", "optic_cq_holosight"],
			["holo_rui_upper", "holosight"],
			ApexOpticReticle.Holo1x, ZoomFov: 60f ),
		new( "optic_1x2x_holo", "1x-2x Variable Holo", ApexAttachmentSlot.Optic, ApexLootRarity.Rare,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_optic_cq_holo_var_2x.rmdl",
			["sight_holo_mag", "sight_holo_var", "optic_cq_holosight_variable"],
			["holosight_variable", "holo_variable_sights"],
			ApexOpticReticle.VarHolo1x2x, ZoomFov: 60f, AltZoomFov: 38.6f ),
		new( "optic_1x_threat", "1x Digital Threat", ApexAttachmentSlot.Optic, ApexLootRarity.Legendary,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_optic_cq_threat.rmdl",
			["sight_cro", "sight_threat", "sight_cq_threat"],
			["cro_rui_upper", "cq_threat", "threat", "thermal"],
			ApexOpticReticle.DigiThreat1x, ZoomFov: 60f ),
		new( "optic_3x_hcog", "3x HCOG \"Ranger\"", ApexAttachmentSlot.Optic, ApexLootRarity.Epic,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_optic_rng_hcog_acgs.rmdl",
			["sight_acgs", "sight_hcog_ranged", "optic_ranged_hcog"],
			["acgs_rui_upper", "hcog_ranged"],
			ApexOpticReticle.Ranger3x, ZoomFov: 26.3f ),
		new( "optic_2x4x_aog", "2x-4x Variable AOG", ApexAttachmentSlot.Optic, ApexLootRarity.Epic,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_optic_rng_aog_var_r1.rmdl",
			["sight_aog", "optic_ranged_aog_variable"],
			["aog_rui_upper", "aog_variable_sights"],
			ApexOpticReticle.Aog2x4x, ZoomFov: 38.6f, AltZoomFov: 19.9f ),
		new( "optic_6x_sniper", "6x Sniper", ApexAttachmentSlot.Optic, ApexLootRarity.Rare,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_optic_sni_dcom.rmdl",
			["scope_dcom", "sight_sniper", "sight_dcom", "sight_sni_dcom"],
			["sniper", "dcom"],
			ApexOpticReticle.Sniper6x, ZoomFov: 13.5f ),
		new( "optic_4x8x_sniper", "4x-8x Variable Sniper", ApexAttachmentSlot.Optic, ApexLootRarity.Epic,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_optic_sni_var_talon.rmdl",
			["scope_talon", "sight_sniper_var", "sight_talon", "sight_sniper"],
			["talon", "sniper"],
			ApexOpticReticle.Sniper4x8x, ZoomFov: 19.9f, AltZoomFov: 10.1f ),
		new( "optic_4x10x_threat", "4x-10x Digital Sniper Threat", ApexAttachmentSlot.Optic, ApexLootRarity.Legendary,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_optic_sni_threat_wyeon.rmdl",
			["scope_zoom", "sight_sniper_threat", "sight_wyeon", "sight_sniper"],
			["wyeon", "sniper_threat", "thermal"],
			ApexOpticReticle.DigiSniper4x10x, ZoomFov: 19.9f, AltZoomFov: 8.2f ),

		// Barrel Stabilizers (Lv. 1 - 3)
		new( "barrel_lv1", "Barrel Stabilizer (Lv. 1)", ApexAttachmentSlot.Barrel, ApexLootRarity.Common,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_suppr_v2b.rmdl",
			["suppressor_round_small", "suppressor_square_small"],
			RecoilScale: 0.88f ),
		new( "barrel_lv2", "Barrel Stabilizer (Lv. 2)", ApexAttachmentSlot.Barrel, ApexLootRarity.Rare,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_suppr_v2b.rmdl",
			["suppressor_round_medium", "suppressor_square_medium"],
			RecoilScale: 0.78f ),
		new( "barrel_lv3", "Barrel Stabilizer (Lv. 3)", ApexAttachmentSlot.Barrel, ApexLootRarity.Epic,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_suppr_v2b.rmdl",
			["suppressor_round_large", "suppressor_square_large"],
			RecoilScale: 0.66f ),

		// Laser Sights (Lv. 1 - 3, SMGs & Pistols)
		new( "laser_lv1", "Laser Sight (Lv. 1)", ApexAttachmentSlot.Laser, ApexLootRarity.Common,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_lasersight_v1.rmdl",
			["lasersight_sml", "lasersight_lrg"],
			HipSpreadScale: 0.80f ),
		new( "laser_lv2", "Laser Sight (Lv. 2)", ApexAttachmentSlot.Laser, ApexLootRarity.Rare,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_lasersight_v1.rmdl",
			["lasersight_sml", "lasersight_lrg"],
			HipSpreadScale: 0.62f ),
		new( "laser_lv3", "Laser Sight (Lv. 3)", ApexAttachmentSlot.Laser, ApexLootRarity.Epic,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_lasersight_v1.rmdl",
			["lasersight_lrg", "lasersight_sml"],
			HipSpreadScale: 0.44f ),

		// Extended Light Mags (Lv. 1 - 4 Gold Auto-Reload)
		new( "mag_light_lv1", "Extended Light Mag (Lv. 1)", ApexAttachmentSlot.Mag, ApexLootRarity.Common,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_mag_v3b.rmdl", [],
			ClipBonusPct: 0.17f, ReloadScale: 0.96f, AmmoFilter: ApexAmmoTheme.Light ),
		new( "mag_light_lv2", "Extended Light Mag (Lv. 2)", ApexAttachmentSlot.Mag, ApexLootRarity.Rare,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_mag_v3b.rmdl", [],
			ClipBonusPct: 0.34f, ReloadScale: 0.90f, AmmoFilter: ApexAmmoTheme.Light ),
		new( "mag_light_lv3", "Extended Light Mag (Lv. 3)", ApexAttachmentSlot.Mag, ApexLootRarity.Epic,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_mag_v3b.rmdl", [],
			ClipBonusPct: 0.50f, ReloadScale: 0.84f, AmmoFilter: ApexAmmoTheme.Light ),
		new( "mag_light_lv4", "Extended Light Mag (Lv. 4)", ApexAttachmentSlot.Mag, ApexLootRarity.Legendary,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_mag_v3b.rmdl", [],
			ClipBonusPct: 0.50f, ReloadScale: 0.84f, AmmoFilter: ApexAmmoTheme.Light, AutoReloadHolstered: true ),

		// Extended Heavy Mags (Lv. 1 - 4 Gold Auto-Reload)
		new( "mag_heavy_lv1", "Extended Heavy Mag (Lv. 1)", ApexAttachmentSlot.Mag, ApexLootRarity.Common,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_mag_v2b.rmdl", [],
			ClipBonusPct: 0.17f, ReloadScale: 0.96f, AmmoFilter: ApexAmmoTheme.Heavy ),
		new( "mag_heavy_lv2", "Extended Heavy Mag (Lv. 2)", ApexAttachmentSlot.Mag, ApexLootRarity.Rare,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_mag_v2b.rmdl", [],
			ClipBonusPct: 0.34f, ReloadScale: 0.90f, AmmoFilter: ApexAmmoTheme.Heavy ),
		new( "mag_heavy_lv3", "Extended Heavy Mag (Lv. 3)", ApexAttachmentSlot.Mag, ApexLootRarity.Epic,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_mag_v2b.rmdl", [],
			ClipBonusPct: 0.50f, ReloadScale: 0.84f, AmmoFilter: ApexAmmoTheme.Heavy ),
		new( "mag_heavy_lv4", "Extended Heavy Mag (Lv. 4)", ApexAttachmentSlot.Mag, ApexLootRarity.Legendary,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_mag_v2b.rmdl", [],
			ClipBonusPct: 0.50f, ReloadScale: 0.84f, AmmoFilter: ApexAmmoTheme.Heavy, AutoReloadHolstered: true ),

		// Extended Energy Mags (Lv. 1 - 4 Gold Auto-Reload)
		new( "mag_energy_lv1", "Extended Energy Mag (Lv. 1)", ApexAttachmentSlot.Mag, ApexLootRarity.Common,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_mag_energy_v1.rmdl", [],
			ClipBonusPct: 0.16f, ReloadScale: 0.96f, AmmoFilter: ApexAmmoTheme.Energy ),
		new( "mag_energy_lv2", "Extended Energy Mag (Lv. 2)", ApexAttachmentSlot.Mag, ApexLootRarity.Rare,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_mag_energy_v1.rmdl", [],
			ClipBonusPct: 0.32f, ReloadScale: 0.90f, AmmoFilter: ApexAmmoTheme.Energy ),
		new( "mag_energy_lv3", "Extended Energy Mag (Lv. 3)", ApexAttachmentSlot.Mag, ApexLootRarity.Epic,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_mag_energy_v1.rmdl", [],
			ClipBonusPct: 0.45f, ReloadScale: 0.85f, AmmoFilter: ApexAmmoTheme.Energy ),
		new( "mag_energy_lv4", "Extended Energy Mag (Lv. 4)", ApexAttachmentSlot.Mag, ApexLootRarity.Legendary,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_mag_energy_v1.rmdl", [],
			ClipBonusPct: 0.45f, ReloadScale: 0.85f, AmmoFilter: ApexAmmoTheme.Energy, AutoReloadHolstered: true ),

		// Extended Sniper Mags (Lv. 1 - 4 Gold Auto-Reload)
		new( "mag_sniper_lv1", "Extended Sniper Mag (Lv. 1)", ApexAttachmentSlot.Mag, ApexLootRarity.Common,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_mag_sniper_v1.rmdl", [],
			ClipBonusPct: 0.25f, ReloadScale: 0.96f, AmmoFilter: ApexAmmoTheme.Sniper ),
		new( "mag_sniper_lv2", "Extended Sniper Mag (Lv. 2)", ApexAttachmentSlot.Mag, ApexLootRarity.Rare,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_mag_sniper_v1.rmdl", [],
			ClipBonusPct: 0.45f, ReloadScale: 0.90f, AmmoFilter: ApexAmmoTheme.Sniper ),
		new( "mag_sniper_lv3", "Extended Sniper Mag (Lv. 3)", ApexAttachmentSlot.Mag, ApexLootRarity.Epic,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_mag_sniper_v1.rmdl", [],
			ClipBonusPct: 0.65f, ReloadScale: 0.84f, AmmoFilter: ApexAmmoTheme.Sniper ),
		new( "mag_sniper_lv4", "Extended Sniper Mag (Lv. 4)", ApexAttachmentSlot.Mag, ApexLootRarity.Legendary,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_mag_sniper_v1.rmdl", [],
			ClipBonusPct: 0.65f, ReloadScale: 0.84f, AmmoFilter: ApexAmmoTheme.Sniper, AutoReloadHolstered: true ),

		// Shotgun Bolts (Lv. 1 - 4 Gold Slide-Reload)
		new( "bolt_lv1", "Shotgun Bolt (Lv. 1)", ApexAttachmentSlot.Bolt, ApexLootRarity.Common,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_mag_v1b.rmdl", [],
			FireRateScale: 0.88f ),
		new( "bolt_lv2", "Shotgun Bolt (Lv. 2)", ApexAttachmentSlot.Bolt, ApexLootRarity.Rare,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_mag_v1b.rmdl", [],
			FireRateScale: 0.78f ),
		new( "bolt_lv3", "Shotgun Bolt (Lv. 3)", ApexAttachmentSlot.Bolt, ApexLootRarity.Epic,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_mag_v1b.rmdl", [],
			FireRateScale: 0.68f ),
		new( "bolt_lv4", "Shotgun Bolt (Lv. 4)", ApexAttachmentSlot.Bolt, ApexLootRarity.Legendary,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_mag_v1b.rmdl", [],
			FireRateScale: 0.68f, SlideReloadShell: true ),

		// Standard Stocks (Lv. 1 - 3: faster reload, ADS, weapon draw)
		new( "stock_std_lv1", "Standard Stock (Lv. 1)", ApexAttachmentSlot.Stock, ApexLootRarity.Common,
			"mdl/weapons_r5/loot/w_loot_wep_iso_stock_folded_regular.rmdl", [],
			ReloadScale: 0.94f, AdsScale: 0.92f, DeployScale: 0.88f, IsSniperStock: false ),
		new( "stock_std_lv2", "Standard Stock (Lv. 2)", ApexAttachmentSlot.Stock, ApexLootRarity.Rare,
			"mdl/weapons_r5/loot/w_loot_wep_iso_stock_folded_regular.rmdl", [],
			ReloadScale: 0.88f, AdsScale: 0.84f, DeployScale: 0.78f, IsSniperStock: false ),
		new( "stock_std_lv3", "Standard Stock (Lv. 3)", ApexAttachmentSlot.Stock, ApexLootRarity.Epic,
			"mdl/weapons_r5/loot/w_loot_wep_iso_stock_folded_regular.rmdl", [],
			ReloadScale: 0.82f, AdsScale: 0.76f, DeployScale: 0.68f, IsSniperStock: false ),

		// Sniper Stocks (Lv. 1 - 3: Snipers & Marksman rifles)
		new( "stock_sniper_lv1", "Sniper Stock (Lv. 1)", ApexAttachmentSlot.Stock, ApexLootRarity.Common,
			"mdl/weapons_r5/loot/w_loot_wep_iso_stock_folded_sniper.rmdl", [],
			ReloadScale: 0.94f, AdsScale: 0.90f, DeployScale: 0.86f, IsSniperStock: true ),
		new( "stock_sniper_lv2", "Sniper Stock (Lv. 2)", ApexAttachmentSlot.Stock, ApexLootRarity.Rare,
			"mdl/weapons_r5/loot/w_loot_wep_iso_stock_folded_sniper.rmdl", [],
			ReloadScale: 0.88f, AdsScale: 0.82f, DeployScale: 0.76f, IsSniperStock: true ),
		new( "stock_sniper_lv3", "Sniper Stock (Lv. 3)", ApexAttachmentSlot.Stock, ApexLootRarity.Epic,
			"mdl/weapons_r5/loot/w_loot_wep_iso_stock_folded_sniper.rmdl", [],
			ReloadScale: 0.82f, AdsScale: 0.74f, DeployScale: 0.66f, IsSniperStock: true ),

		// Iconic Hop-Ups (7 authentic Apex Legends hop-ups)
		new( "hopup_turbocharger", "Turbocharger", ApexAttachmentSlot.HopUp, ApexLootRarity.Legendary,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_chip.rmdl", [],
			HopUp: ApexHopUpKind.Turbocharger ),
		new( "hopup_skullpiercer", "Skullpiercer Rifling", ApexAttachmentSlot.HopUp, ApexLootRarity.Legendary,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_chip.rmdl", [],
			HopUp: ApexHopUpKind.Skullpiercer ),
		new( "hopup_hammerpoint", "Hammerpoint Rounds", ApexAttachmentSlot.HopUp, ApexLootRarity.Epic,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_chip.rmdl", [],
			HopUp: ApexHopUpKind.Hammerpoint ),
		new( "hopup_disruptor", "Disruptor Rounds", ApexAttachmentSlot.HopUp, ApexLootRarity.Legendary,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_chip.rmdl", [],
			HopUp: ApexHopUpKind.Disruptor ),
		new( "hopup_selectfire", "Selectfire Receiver", ApexAttachmentSlot.HopUp, ApexLootRarity.Epic,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_chip.rmdl", [],
			HopUp: ApexHopUpKind.Selectfire ),
		new( "hopup_anvil", "Anvil Receiver", ApexAttachmentSlot.HopUp, ApexLootRarity.Legendary,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_chip.rmdl", [],
			HopUp: ApexHopUpKind.AnvilReceiver ),
		new( "hopup_doubletap", "Double Tap Trigger", ApexAttachmentSlot.HopUp, ApexLootRarity.Epic,
			"mdl/weapons_r5/loot/_master/w_loot_wep_mods_chip.rmdl", [],
			HopUp: ApexHopUpKind.DoubleTap ),
	];

	static ApexAttachments()
	{
		_byId = Catalog.ToDictionary( d => d.Id, StringComparer.OrdinalIgnoreCase );
	}

	public static ApexAttachmentDef Get( string id ) =>
		!string.IsNullOrEmpty( id ) && _byId.TryGetValue( id, out var def ) ? def : null;

	public static Color RarityColor( ApexLootRarity rarity ) => rarity switch
	{
		ApexLootRarity.Common => new( 0.86f, 0.88f, 0.92f ),
		ApexLootRarity.Rare => new( 0.22f, 0.64f, 1.0f ),
		ApexLootRarity.Epic => new( 0.72f, 0.28f, 1.0f ),
		ApexLootRarity.Legendary => new( 1.0f, 0.78f, 0.18f ),
		ApexLootRarity.Mythic => new( 1.0f, 0.20f, 0.20f ),
		_ => Color.White,
	};

	/// <summary>
	/// Strict 1:1 Apex Legends per-weapon attachment compatibility matrix. Ensures ONLY attachments that can
	/// legitimately mount on a specific Apex firearm (exact optic class, barrel vs laser, shotgun bolt,
	/// standard vs sniper stock, ammo-matched magazine including C.A.R. dual-mag, and exact hop-up allowlist)
	/// can be equipped.
	/// </summary>
	public static bool IsWeaponCompatible( string scriptName, ApexAttachmentDef def, out string reason )
	{
		reason = "";
		if ( def is null || string.IsNullOrEmpty( scriptName ) )
		{
			reason = "Incompatible";
			return false;
		}

		// Care package / special weapons with locked kits
		if ( scriptName is "mp_weapon_sniper" or "mp_weapon_sheila" or "mp_weapon_epg" or "mp_weapon_throwingknife" )
		{
			reason = "This weapon cannot take attachments";
			return false;
		}

		switch ( def.Slot )
		{
			case ApexAttachmentSlot.Optic:
			{
				var isSniperScope = def.Reticle is ApexOpticReticle.Sniper6x or ApexOpticReticle.Sniper4x8x or ApexOpticReticle.DigiSniper4x10x;
				var isMidRange = def.Reticle is ApexOpticReticle.Ranger3x or ApexOpticReticle.Aog2x4x;
				var isCloseDigi = def.Reticle == ApexOpticReticle.DigiThreat1x;

				// Snipers: all optics EXCEPT 1x Digi Threat
				if ( scriptName is "mp_weapon_dmr" or "mp_weapon_sentinel" or "mp_weapon_defender" )
				{
					if ( isCloseDigi ) { reason = "1x Digital Threat is for SMGs, Shotguns, and Pistols"; return false; }
					return true;
				}
				// Bocek Bow: 1x HCOG, 1x Holo, 2x Bruiser, 1x-2x Holo, 3x Ranger (no 2x-4x, no Digi, no sniper scopes)
				if ( scriptName == "mp_weapon_bow" )
				{
					if ( isSniperScope || isCloseDigi || def.Reticle == ApexOpticReticle.Aog2x4x )
					{
						reason = "Bocek Bow accepts 1x, 2x, 1x-2x, and 3x optics";
						return false;
					}
					return true;
				}
				// Assault Rifles, LMGs, Marksman: 1x..2x-4x (NO sniper scopes, NO 1x Digi Threat)
				if ( scriptName is "mp_weapon_rspn101" or "mp_weapon_vinson" or "mp_weapon_hemlok"
					or "mp_weapon_energy_ar" or "mp_weapon_nemesis" or "mp_weapon_g2" or "mp_weapon_3030"
					or "mp_weapon_lmg" or "mp_weapon_esaw" or "mp_weapon_lstar" or "mp_weapon_dragon_lmg"
					or "mp_weapon_doubletake" )
				{
					if ( isSniperScope ) { reason = "Sniper optics require a Sniper Rifle"; return false; }
					if ( isCloseDigi ) { reason = "1x Digital Threat is for SMGs, Shotguns, and Pistols"; return false; }
					return true;
				}
				// SMGs, Shotguns, Pistols: 1x, 2x, 1x-2x, 1x Digi Threat ONLY
				if ( isSniperScope || isMidRange )
				{
					reason = "This weapon only accepts close-range optics (1x / 2x / 1x Digi)";
					return false;
				}
				return true;
			}

			case ApexAttachmentSlot.Barrel:
				if ( scriptName is "mp_weapon_rspn101" or "mp_weapon_hemlok" or "mp_weapon_g2"
					or "mp_weapon_lmg" or "mp_weapon_esaw" or "mp_weapon_lstar" or "mp_weapon_dmr" )
					return true;
				reason = "No Barrel Stabilizer slot on this weapon";
				return false;

			case ApexAttachmentSlot.Laser:
				if ( scriptName is "mp_weapon_r97" or "mp_weapon_car" or "mp_weapon_volt_smg"
					or "mp_weapon_alternator_smg" or "mp_weapon_pdw"
					or "mp_weapon_autopistol" or "mp_weapon_semipistol" )
					return true;
				reason = "Laser Sights fit SMGs, RE-45, and P2020";
				return false;

			case ApexAttachmentSlot.Bolt:
				if ( scriptName is "mp_weapon_energy_shotgun" or "mp_weapon_mastiff"
					or "mp_weapon_shotgun" or "mp_weapon_shotgun_pistol" )
					return true;
				reason = "Shotgun Bolts only fit Shotguns";
				return false;

			case ApexAttachmentSlot.Stock:
				if ( def.IsSniperStock )
				{
					if ( scriptName is "mp_weapon_g2" or "mp_weapon_3030" or "mp_weapon_doubletake"
						or "mp_weapon_dmr" or "mp_weapon_sentinel" or "mp_weapon_defender" )
						return true;
					reason = "Sniper Stock fits Snipers and Marksman Rifles";
					return false;
				}
				else
				{
					if ( scriptName is "mp_weapon_rspn101" or "mp_weapon_vinson" or "mp_weapon_hemlok"
						or "mp_weapon_energy_ar" or "mp_weapon_nemesis"
						or "mp_weapon_r97" or "mp_weapon_car" or "mp_weapon_volt_smg"
						or "mp_weapon_alternator_smg" or "mp_weapon_pdw"
						or "mp_weapon_lmg" or "mp_weapon_esaw" or "mp_weapon_lstar" or "mp_weapon_dragon_lmg"
						or "mp_weapon_energy_shotgun" or "mp_weapon_mastiff" or "mp_weapon_shotgun" )
						return true;
					reason = "Standard Stock does not fit this weapon";
					return false;
				}

			case ApexAttachmentSlot.Mag:
				return def.AmmoFilter switch
				{
					ApexAmmoTheme.Light => scriptName is "mp_weapon_rspn101" or "mp_weapon_g2"
						or "mp_weapon_r97" or "mp_weapon_alternator_smg" or "mp_weapon_car"
						or "mp_weapon_lmg" or "mp_weapon_autopistol" or "mp_weapon_semipistol"
						? true
						: Reject( "Requires a Light Ammo magazine weapon", out reason ),
					ApexAmmoTheme.Heavy => scriptName is "mp_weapon_vinson" or "mp_weapon_hemlok"
						or "mp_weapon_3030" or "mp_weapon_car" or "mp_weapon_pdw" or "mp_weapon_dragon_lmg"
						? true
						: Reject( "Requires a Heavy Ammo magazine weapon", out reason ),
					ApexAmmoTheme.Energy => scriptName is "mp_weapon_energy_ar" or "mp_weapon_nemesis"
						or "mp_weapon_volt_smg" or "mp_weapon_esaw" or "mp_weapon_doubletake"
						? true
						: Reject( "Requires an Energy Ammo magazine weapon", out reason ),
					ApexAmmoTheme.Sniper => scriptName is "mp_weapon_dmr" or "mp_weapon_sentinel"
						or "mp_weapon_defender" or "mp_weapon_wingman"
						? true
						: Reject( "Requires a Sniper Ammo magazine weapon", out reason ),
					_ => Reject( "No extended magazine slot", out reason )
				};

			case ApexAttachmentSlot.HopUp:
				return def.HopUp switch
				{
					ApexHopUpKind.Turbocharger => scriptName is "mp_weapon_energy_ar" or "mp_weapon_esaw"
						? true : Reject( "Turbocharger fits HAVOC and Devotion", out reason ),
					ApexHopUpKind.Skullpiercer => scriptName is "mp_weapon_wingman" or "mp_weapon_dmr" or "mp_weapon_3030"
						? true : Reject( "Skullpiercer fits Wingman, Longbow, and 30-30", out reason ),
					ApexHopUpKind.Hammerpoint => scriptName is "mp_weapon_semipistol" or "mp_weapon_autopistol" or "mp_weapon_shotgun_pistol"
						? true : Reject( "Hammerpoint fits P2020, RE-45, and Mozambique", out reason ),
					ApexHopUpKind.Disruptor => scriptName is "mp_weapon_alternator_smg" or "mp_weapon_energy_shotgun"
						? true : Reject( "Disruptor Rounds fit Alternator and Peacekeeper", out reason ),
					ApexHopUpKind.Selectfire => scriptName is "mp_weapon_pdw" or "mp_weapon_energy_ar"
						? true : Reject( "Selectfire Receiver fits Prowler and HAVOC", out reason ),
					ApexHopUpKind.AnvilReceiver => scriptName is "mp_weapon_rspn101" or "mp_weapon_vinson"
						? true : Reject( "Anvil Receiver fits R-301 and Flatline", out reason ),
					ApexHopUpKind.DoubleTap => scriptName is "mp_weapon_g2" or "mp_weapon_shotgun"
						? true : Reject( "Double Tap Trigger fits G7 Scout and EVA-8", out reason ),
					_ => Reject( "Incompatible Hop-Up", out reason )
				};

			default:
				return false;
		}

		static bool Reject( string msg, out string r )
		{
			r = msg;
			return false;
		}
	}

	/// <summary>
	/// Configures a weapon ModelRenderer's bodygroups cleanly: hides all optional optic/barrel/laser groups,
	/// enables the gun's magazine &amp; iron sights (unless an optic is equipped), and activates the equipped attachments' groups.
	/// </summary>
	public static void ApplyBodyGroups( ModelRenderer renderer, ApexAttachmentDef optic, ApexAttachmentDef barrel, ApexAttachmentDef laser )
	{
		if ( !renderer.IsValid() || renderer.Model is not { IsError: false } model )
			return;

		var hasOptic = false;
		var allParts = model.Parts.All;
		var activeGroups = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

		// First check if the equipped optic matches a real bodygroup on this weapon model.
		if ( optic?.BodyGroups is { Length: > 0 } opticGroups )
		{
			foreach ( var bg in opticGroups )
			{
				if ( model.Parts.Get( bg ) is not null )
				{
					activeGroups.Add( bg );
					hasOptic = true;
					break;
				}
			}
		}
		if ( barrel?.BodyGroups is { Length: > 0 } barrelGroups )
		{
			foreach ( var bg in barrelGroups )
			{
				if ( model.Parts.Get( bg ) is not null )
				{
					activeGroups.Add( bg );
					break;
				}
			}
		}
		if ( laser?.BodyGroups is { Length: > 0 } laserGroups )
		{
			foreach ( var bg in laserGroups )
			{
				if ( model.Parts.Get( bg ) is not null )
				{
					activeGroups.Add( bg );
					break;
				}
			}
		}

		foreach ( var part in allParts )
		{
			var name = part.Name;
			if ( string.IsNullOrEmpty( name ) || name.Equals( "body", StringComparison.OrdinalIgnoreCase ) )
				continue;

			if ( activeGroups.Contains( name ) )
			{
				renderer.SetBodyGroup( name, 1 );
				continue;
			}

			// Iron sights stay visible ONLY when no optic is equipped on the rail.
			if ( name.Equals( "sight_front", StringComparison.OrdinalIgnoreCase )
				|| name.Equals( "sight_rear", StringComparison.OrdinalIgnoreCase )
				|| name.Equals( "iron_sights", StringComparison.OrdinalIgnoreCase )
				|| name.Equals( "sight_on", StringComparison.OrdinalIgnoreCase )
				|| name.Contains( "ironsight", StringComparison.OrdinalIgnoreCase ) )
			{
				renderer.SetBodyGroup( name, hasOptic ? 0 : 1 );
				continue;
			}

			// Magazines and built-in rails/screens stay visible.
			if ( name.Contains( "magazine", StringComparison.OrdinalIgnoreCase )
				|| name.Equals( "mag", StringComparison.OrdinalIgnoreCase )
				|| name.Contains( "proscreen", StringComparison.OrdinalIgnoreCase ) )
			{
				renderer.SetBodyGroup( name, 1 );
				continue;
			}

			// Hide all unequipped optic, suppressor, laser, charm, ads_scopes, and ranked trophy bodygroups.
			if ( name.Equals( "ads_scopes", StringComparison.OrdinalIgnoreCase )
				|| name.StartsWith( "sight_", StringComparison.OrdinalIgnoreCase )
				|| name.StartsWith( "optic_", StringComparison.OrdinalIgnoreCase )
				|| name.StartsWith( "scope_", StringComparison.OrdinalIgnoreCase )
				|| name.StartsWith( "suppressor_", StringComparison.OrdinalIgnoreCase )
				|| name.StartsWith( "lasersight_", StringComparison.OrdinalIgnoreCase )
				|| name.StartsWith( "barrel_", StringComparison.OrdinalIgnoreCase )
				|| name.Contains( "ranked", StringComparison.OrdinalIgnoreCase )
				|| name.Contains( "trophy", StringComparison.OrdinalIgnoreCase ) )
			{
				renderer.SetBodyGroup( name, 0 );
			}
		}
	}

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All()
	{
		foreach ( var def in Catalog )
		{
			var captured = def;
			yield return new( "r5", EntityKind.Pickup, $"r5_attach_{captured.Id}", captured.Title, captured.LootModel, null )
			{
				Description = $"Apex Legends {captured.Rarity} {captured.Slot} attachment — Press E while holding an Apex weapon to equip",
				Build = p =>
				{
					p.AddModel( p.Root, bones: true );
					var col = p.Root.AddComponent<BoxCollider>();
					col.Center = new Vector3( 0, 0, 5 );
					col.Scale = new Vector3( 14, 14, 10 );
					p.Root.AddComponent<Rigidbody>();
					var pickup = p.Root.AddComponent<ApexAttachmentPickup>();
					pickup.AttachmentId = captured.Id;
				}
			};
		}
	}

	/// <summary>Spawns a dropped attachment pickup entity in the world (used when swapping out an equipped attachment).</summary>
	public static GameObject SpawnDrop( Scene scene, string attachmentId, Vector3 position, Rotation rotation )
	{
		if ( !scene.IsValid() || Get( attachmentId ) is not { } def )
			return null;

		var go = new GameObject( scene, false, $"r5_attach_{def.Id}" );
		go.WorldPosition = position;
		go.WorldRotation = rotation;

		var renderer = go.AddComponent<SkinnedModelRenderer>();
		var mounted = go.AddComponent<MountedModel>();
		mounted.MountName = "r5";
		mounted.ModelPath = def.LootModel;
		mounted.Renderer = renderer;

		var col = go.AddComponent<BoxCollider>();
		col.Center = new Vector3( 0, 0, 5 );
		col.Scale = new Vector3( 14, 14, 10 );
		var body = go.AddComponent<Rigidbody>();
		body.Velocity = rotation.Forward * 85f + Vector3.Up * 95f;

		var pickup = go.AddComponent<ApexAttachmentPickup>();
		pickup.AttachmentId = def.Id;
		go.Enabled = true;
		return go;
	}
}

/// <summary>
/// Pickupable Apex Legends weapon attachment entity. Shows rarity-colored loot glow and equips directly onto
/// the player's currently held <see cref="ApexFirearm"/> when pressed with Use (E), swapping out the previous attachment.
/// </summary>
[Title( "Apex Weapon Attachment Pickup" ), Category( "Source 1" )]
public sealed class ApexAttachmentPickup : Component, Component.IPressable
{
	[Property] public string AttachmentId { get; set; } = "optic_1x_hcog";

	private PointLight _glow;

	protected override void OnStart()
	{
		if ( ApexAttachments.Get( AttachmentId ) is { } def )
		{
			_glow = AddComponent<PointLight>();
			_glow.LightColor = ApexAttachments.RarityColor( def.Rarity ) * 1.4f;
			_glow.Radius = 42f;
			_glow.Shadows = false;
		}
	}

	private ApexFirearm FindHeldApexWeapon( GameObject source )
	{
		var player = source?.Components.GetInAncestorsOrSelf<PlayerController>();
		if ( !player.IsValid() ) return null;
		return player.Components.GetAll<ApexFirearm>( FindMode.EverythingInSelfAndDescendants )
			.FirstOrDefault( w => w.IsValid() && w.IsActive );
	}

	bool IPressable.CanPress( IPressable.Event e ) =>
		ApexAttachments.Get( AttachmentId ) is not null && FindHeldApexWeapon( e.Source.GameObject ) is not null;

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
	{
		if ( ApexAttachments.Get( AttachmentId ) is not { } def )
			return null;
		var weapon = FindHeldApexWeapon( e.Source.GameObject );
		if ( weapon is null )
			return new( $"{def.Title} (Hold an Apex weapon)", "extension", null );
		var compatible = weapon.CanEquipAttachment( def, out var reason );
		return new( compatible ? $"Equip {def.Title}" : $"{def.Title} ({reason})", "extension", null );
	}

	bool IPressable.Press( IPressable.Event e )
	{
		if ( ApexAttachments.Get( AttachmentId ) is not { } def )
			return false;
		var weapon = FindHeldApexWeapon( e.Source.GameObject );
		if ( weapon is null )
			return false;

		if ( !weapon.TryEquipAttachment( def, out var previous ) )
			return false;

		var dropPos = WorldPosition + Vector3.Up * 10f;
		var dropRot = WorldRotation;
		var scene = Scene;
		ApexMilesPlayer.Play( "FiringRangeMu1_UI_Box_PickUp_End_1P", weapon.GameObject, world: false, volume: 0.7f );
		GameObject.Destroy();

		if ( previous is not null )
			ApexAttachments.SpawnDrop( scene, previous.Id, dropPos, dropRot );

		return true;
	}
}
