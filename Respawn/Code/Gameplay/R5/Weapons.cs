using System;

namespace Respawn.R5;

public enum ApexWeaponMechanic
{
	Standard,
	Windup,        // HAVOC, Sheila, Charge Rifle: charge windup before firing
	RampFireRate,  // Devotion: ramps fire rate up over sustained fire
	HeatGauge,     // L-STAR: continuous fire builds heat, cools down on release, overheats at 100%
	AdsChoke,      // Peacekeeper, Triple Take: tightens spread while ADS
	BowDraw,       // Bocek: hold primary fire to draw for full damage & accuracy
	BurstRamp,     // Nemesis: sustained bursts build charge that accelerates burst cadence
	AdsCharge,     // 30-30 Repeater: holding ADS charges shot for up to +40% bonus damage
}

/// <summary>
/// Apex Legends arsenal: core firearms, special/ultimate weapons, non-heirloom melee weapons, and ordnance.
/// </summary>
[Library]
public static class Weapons
{
	private const string ArmsModel = ApexLegendCatalog.DefaultArmsModel;

	private readonly record struct GunDef(
		string Name,
		string Title,
		string ViewPath,
		string WorldPath,
		WeaponBucket Bucket,
		string HoldType,
		ApexAmmoTheme Theme,
		ApexCrosshairStyle Crosshair,
		string FireSound1p,
		string FireSound3p,
		float Damage,
		float CycleTime,
		int ClipSize,
		int ReserveAmmo,
		bool FullAuto,
		float ReloadTime,
		float EmptyReloadTime,
		float ZoomFov,
		float AdsTimeIn,
		float RecoilPitch,
		float RecoilYaw,
		int Pellets = 1,
		float Spread = 0.015f,
		float AdsSpreadScale = 0.12f,
		int BurstCount = 0,
		float BurstDelay = 0f,
		bool SegmentedReload = false,
		ApexWeaponMechanic Mechanic = ApexWeaponMechanic.Standard,
		float HeadshotScale = 1.5f,
		float DeployTime = 0.5f,
		float ChargeTime = 0.42f,
		float RampStartCycle = 0.20f,
		float RampSpeedupTime = 1.5f );

	private static GunDef BaseGun(
		string name, string title, string prefix, WeaponBucket bucket, string holdType,
		ApexAmmoTheme theme, ApexCrosshairStyle crosshair, string fire1p, string fire3p,
		float dmg, float cycle, int clip, int reserve, bool fullAuto, float reload, float emptyReload,
		float zoomFov, float adsIn, float recoilPitch, float recoilYaw,
		int pellets = 1, float spread = 0.015f, float adsSpreadScale = 0.12f,
		int burstCount = 0, float burstDelay = 0f, bool segmentedReload = false,
		ApexWeaponMechanic mechanic = ApexWeaponMechanic.Standard ) =>
		new( name, title, $"{prefix}_base_v.rmdl", $"{prefix}_base_w.rmdl", bucket, holdType, theme, crosshair,
			fire1p, fire3p, dmg, cycle, clip, reserve, fullAuto, reload, emptyReload, zoomFov, adsIn,
			recoilPitch, recoilYaw, pellets, spread, adsSpreadScale, burstCount, burstDelay, segmentedReload, mechanic );

	private static readonly GunDef[] Guns =
	[
		// Assault Rifles & Marksman
		BaseGun( "mp_weapon_rspn101", "R-301 Carbine", "mdl/techart/mshop/weapons/class/assault/r301/r301",
			WeaponBucket.Primary, "rifle", ApexAmmoTheme.Light, ApexCrosshairStyle.Assault,
			"weapon_r101_firstshot_1p", "weapon_r101_firstshot_3p",
			dmg: 14, cycle: 0.074f, clip: 18, reserve: 180, fullAuto: true, reload: 2.4f, emptyReload: 3.2f,
			zoomFov: 52f, adsIn: 0.20f, recoilPitch: 0.52f, recoilYaw: 0.22f, spread: 0.018f, adsSpreadScale: 0.08f ),
		BaseGun( "mp_weapon_vinson", "VK-47 Flatline", "mdl/techart/mshop/weapons/class/assault/flatline/flatline",
			WeaponBucket.Primary, "rifle", ApexAmmoTheme.Heavy, ApexCrosshairStyle.Assault,
			"weapon_vinson_firstshot_1p", "weapon_vinson_firstshot_3p",
			dmg: 18, cycle: 0.100f, clip: 20, reserve: 180, fullAuto: true, reload: 2.4f, emptyReload: 3.1f,
			zoomFov: 52f, adsIn: 0.22f, recoilPitch: 0.78f, recoilYaw: 0.45f, spread: 0.022f, adsSpreadScale: 0.10f ),
		BaseGun( "mp_weapon_hemlok", "Hemlok Burst AR", "mdl/techart/mshop/weapons/class/assault/hemlok/hemlock_v18",
			WeaponBucket.Primary, "rifle", ApexAmmoTheme.Heavy, ApexCrosshairStyle.Assault,
			"weapon_hemlok_firstshot_1p", "weapon_hemlok_firstshot_3p",
			dmg: 20, cycle: 0.065f, clip: 18, reserve: 180, fullAuto: false, reload: 2.4f, emptyReload: 2.85f,
			zoomFov: 50f, adsIn: 0.22f, recoilPitch: 0.62f, recoilYaw: 0.18f, spread: 0.016f, adsSpreadScale: 0.07f,
			burstCount: 3, burstDelay: 0.28f ),
		BaseGun( "mp_weapon_energy_ar", "HAVOC Rifle", "mdl/techart/mshop/weapons/class/assault/havoc/havoc",
			WeaponBucket.Primary, "rifle", ApexAmmoTheme.Energy, ApexCrosshairStyle.Assault,
			"weapon_havoc_firstshot_1p", "weapon_havoc_firstshot_3p",
			dmg: 18, cycle: 0.089f, clip: 24, reserve: 180, fullAuto: true, reload: 3.2f, emptyReload: 3.2f,
			zoomFov: 52f, adsIn: 0.24f, recoilPitch: 0.85f, recoilYaw: 0.32f, spread: 0.022f, adsSpreadScale: 0.09f,
			mechanic: ApexWeaponMechanic.Windup ),
		BaseGun( "mp_weapon_nemesis", "Nemesis Burst AR", "mdl/techart/mshop/weapons/class/assault/nemesis/nemesis",
			WeaponBucket.Primary, "rifle", ApexAmmoTheme.Energy, ApexCrosshairStyle.Assault,
			"weapon_nemesis_burst_1p", "weapon_nemesis_burst_3p",
			dmg: 16, cycle: 0.055f, clip: 20, reserve: 180, fullAuto: true, reload: 2.6f, emptyReload: 3.0f,
			zoomFov: 50f, adsIn: 0.22f, recoilPitch: 0.56f, recoilYaw: 0.18f, spread: 0.018f, adsSpreadScale: 0.08f,
			burstCount: 4, burstDelay: 0.26f, mechanic: ApexWeaponMechanic.BurstRamp ),
		BaseGun( "mp_weapon_g2", "G7 Scout", "mdl/techart/mshop/weapons/class/assault/g7/g7",
			WeaponBucket.ShotgunOrPrecision, "rifle", ApexAmmoTheme.Light, ApexCrosshairStyle.Assault,
			"weapon_g2a4_fire_1p", "weapon_g2a4_fire_3p",
			dmg: 33, cycle: 0.25f, clip: 10, reserve: 120, fullAuto: false, reload: 2.4f, emptyReload: 3.0f,
			zoomFov: 38f, adsIn: 0.24f, recoilPitch: 1.35f, recoilYaw: 0.25f, spread: 0.014f, adsSpreadScale: 0.05f ),
		BaseGun( "mp_weapon_3030", "30-30 Repeater", "mdl/techart/mshop/weapons/class/assault/repeater3030/repeater3030",
			WeaponBucket.ShotgunOrPrecision, "rifle", ApexAmmoTheme.Heavy, ApexCrosshairStyle.Assault,
			"weapon_3030_fire_1p", "weapon_3030_fire_3p",
			dmg: 43, cycle: 0.685f, clip: 6, reserve: 60, fullAuto: false, reload: 0.40f, emptyReload: 0.60f,
			zoomFov: 55f, adsIn: 0.31f, recoilPitch: 1.65f, recoilYaw: 0.25f, spread: 0.014f, adsSpreadScale: 0.02f,
			segmentedReload: true, mechanic: ApexWeaponMechanic.AdsCharge ),

		// SMGs
		BaseGun( "mp_weapon_r97", "R-99 SMG", "mdl/techart/mshop/weapons/class/smg/r99/r99",
			WeaponBucket.Primary, "rifle", ApexAmmoTheme.Light, ApexCrosshairStyle.Smg,
			"weapon_r97_fire_loop_1p", "weapon_r97_fire_loop_3p",
			dmg: 12, cycle: 0.055f, clip: 20, reserve: 200, fullAuto: true, reload: 1.8f, emptyReload: 2.45f,
			zoomFov: 56f, adsIn: 0.16f, recoilPitch: 0.48f, recoilYaw: 0.24f, spread: 0.026f, adsSpreadScale: 0.12f ),
		BaseGun( "mp_weapon_car", "C.A.R. SMG", "mdl/techart/mshop/weapons/class/smg/car/car",
			WeaponBucket.Primary, "rifle", ApexAmmoTheme.Heavy, ApexCrosshairStyle.Smg,
			"weapon_car_firstshot_1p", "weapon_car_firstshot_3p_enemy",
			dmg: 13, cycle: 0.064f, clip: 20, reserve: 200, fullAuto: true, reload: 1.7f, emptyReload: 2.13f,
			zoomFov: 56f, adsIn: 0.16f, recoilPitch: 0.55f, recoilYaw: 0.34f, spread: 0.025f, adsSpreadScale: 0.12f ),
		BaseGun( "mp_weapon_volt_smg", "Volt SMG", "mdl/techart/mshop/weapons/class/smg/volt/volt",
			WeaponBucket.Primary, "rifle", ApexAmmoTheme.Energy, ApexCrosshairStyle.Smg,
			"weapon_hemloksmg_single_1p", "weapon_hemloksmg_single_3p",
			dmg: 15, cycle: 0.083f, clip: 19, reserve: 180, fullAuto: true, reload: 1.6f, emptyReload: 2.25f,
			zoomFov: 56f, adsIn: 0.16f, recoilPitch: 0.44f, recoilYaw: 0.16f, spread: 0.018f, adsSpreadScale: 0.09f ),
		BaseGun( "mp_weapon_alternator_smg", "Alternator SMG", "mdl/techart/mshop/weapons/class/smg/alternator/alternator",
			WeaponBucket.Primary, "rifle", ApexAmmoTheme.Light, ApexCrosshairStyle.Smg,
			"weapon_alternator_firstshot_1p", "weapon_alternator_firstshot_3p",
			dmg: 16, cycle: 0.100f, clip: 19, reserve: 180, fullAuto: true, reload: 1.9f, emptyReload: 2.23f,
			zoomFov: 56f, adsIn: 0.15f, recoilPitch: 0.42f, recoilYaw: 0.28f, spread: 0.018f, adsSpreadScale: 0.10f ),
		BaseGun( "mp_weapon_pdw", "Prowler Burst PDW", "mdl/techart/mshop/weapons/class/smg/prowler/prowler",
			WeaponBucket.Primary, "rifle", ApexAmmoTheme.Heavy, ApexCrosshairStyle.Smg,
			"weapon_prowler_burst_firstshot_1p", "weapon_prowler_burst_firstshot_3p",
			dmg: 15, cycle: 0.048f, clip: 20, reserve: 200, fullAuto: false, reload: 2.0f, emptyReload: 2.6f,
			zoomFov: 56f, adsIn: 0.17f, recoilPitch: 0.46f, recoilYaw: 0.22f, spread: 0.022f, adsSpreadScale: 0.12f,
			burstCount: 5, burstDelay: 0.22f ),

		// LMGs
		BaseGun( "mp_weapon_lmg", "M600 Spitfire", "mdl/techart/mshop/weapons/class/lmg/spitfire/spitfire",
			WeaponBucket.Primary, "rifle", ApexAmmoTheme.Light, ApexCrosshairStyle.Lmg,
			"weapon_lmg_firstshot_1p", "weapon_lmg_firstshot_3p",
			dmg: 18, cycle: 0.111f, clip: 35, reserve: 240, fullAuto: true, reload: 3.2f, emptyReload: 3.8f,
			zoomFov: 50f, adsIn: 0.30f, recoilPitch: 0.68f, recoilYaw: 0.36f, spread: 0.028f, adsSpreadScale: 0.14f ),
		BaseGun( "mp_weapon_esaw", "Devotion LMG", "mdl/techart/mshop/weapons/class/lmg/devotion/devotion",
			WeaponBucket.Primary, "rifle", ApexAmmoTheme.Energy, ApexCrosshairStyle.Lmg,
			"weapon_devotion_firstshot_1p", "weapon_devotion_firstshot_3p",
			dmg: 15, cycle: 0.070f, clip: 36, reserve: 240, fullAuto: true, reload: 2.8f, emptyReload: 3.63f,
			zoomFov: 50f, adsIn: 0.30f, recoilPitch: 0.62f, recoilYaw: 0.38f, spread: 0.030f, adsSpreadScale: 0.14f,
			mechanic: ApexWeaponMechanic.RampFireRate ),
		BaseGun( "mp_weapon_lstar", "L-STAR EMG", "mdl/techart/mshop/weapons/class/lmg/lstar/lstar",
			WeaponBucket.Primary, "rifle", ApexAmmoTheme.Plasma, ApexCrosshairStyle.LStar,
			"weapon_lstar_fire_1p", "weapon_lstar_fire_3p",
			dmg: 17, cycle: 0.100f, clip: 40, reserve: 240, fullAuto: true, reload: 2.45f, emptyReload: 2.45f,
			zoomFov: 52f, adsIn: 0.28f, recoilPitch: 0.66f, recoilYaw: 0.42f, spread: 0.026f, adsSpreadScale: 0.15f,
			mechanic: ApexWeaponMechanic.HeatGauge ),
		BaseGun( "mp_weapon_dragon_lmg", "Rampage LMG", "mdl/techart/mshop/weapons/class/lmg/dragon/dragon",
			WeaponBucket.Primary, "rifle", ApexAmmoTheme.Heavy, ApexCrosshairStyle.Lmg,
			"weapon_rampage_lmg_firstshot_1p", "weapon_rampage_lmg_firstshot_3p",
			dmg: 26, cycle: 0.200f, clip: 28, reserve: 240, fullAuto: true, reload: 3.2f, emptyReload: 4.1f,
			zoomFov: 48f, adsIn: 0.32f, recoilPitch: 0.95f, recoilYaw: 0.24f, spread: 0.024f, adsSpreadScale: 0.10f ),

		// Snipers & Bow
		BaseGun( "mp_weapon_sniper", "Kraber .50-Cal Sniper", "mdl/techart/mshop/weapons/class/sniper/kraber/kraber",
			WeaponBucket.ShotgunOrPrecision, "rifle", ApexAmmoTheme.Sniper, ApexCrosshairStyle.Sniper,
			"weapon_kraber_fire_1p", "weapon_kraber_fire_3p",
			dmg: 140, cycle: 1.65f, clip: 4, reserve: 12, fullAuto: false, reload: 3.2f, emptyReload: 4.3f,
			zoomFov: 12f, adsIn: 0.36f, recoilPitch: 4.2f, recoilYaw: 0.4f, spread: 0.035f, adsSpreadScale: 0.01f ),
		BaseGun( "mp_weapon_dmr", "Longbow DMR", "mdl/techart/mshop/weapons/class/sniper/longbow/longbow",
			WeaponBucket.ShotgunOrPrecision, "rifle", ApexAmmoTheme.Sniper, ApexCrosshairStyle.Sniper,
			"weapon_dmr_fire_1p", "weapon_dmr_fire_3p",
			dmg: 55, cycle: 0.77f, clip: 6, reserve: 48, fullAuto: false, reload: 2.66f, emptyReload: 3.66f,
			zoomFov: 22f, adsIn: 0.30f, recoilPitch: 2.2f, recoilYaw: 0.25f, spread: 0.028f, adsSpreadScale: 0.02f ),
		BaseGun( "mp_weapon_sentinel", "Sentinel", "mdl/techart/mshop/weapons/class/sniper/sentinel/sentinel",
			WeaponBucket.ShotgunOrPrecision, "rifle", ApexAmmoTheme.Sniper, ApexCrosshairStyle.Sniper,
			"weapon_sentinel_fire_1p", "weapon_sentinel_fire_3p",
			dmg: 70, cycle: 1.60f, clip: 4, reserve: 32, fullAuto: false, reload: 2.5f, emptyReload: 3.6f,
			zoomFov: 20f, adsIn: 0.32f, recoilPitch: 2.8f, recoilYaw: 0.30f, spread: 0.030f, adsSpreadScale: 0.015f ),
		BaseGun( "mp_weapon_defender", "Charge Rifle", "mdl/techart/mshop/weapons/class/sniper/chargerifle/chargerifle",
			WeaponBucket.ShotgunOrPrecision, "rifle", ApexAmmoTheme.Sniper, ApexCrosshairStyle.Sniper,
			"weapon_chargerifle_fire_1p", "weapon_chargerifle_fire_3p",
			dmg: 75, cycle: 1.45f, clip: 4, reserve: 32, fullAuto: false, reload: 3.6f, emptyReload: 4.6f,
			zoomFov: 22f, adsIn: 0.34f, recoilPitch: 2.5f, recoilYaw: 0.2f, spread: 0.020f, adsSpreadScale: 0.01f,
			mechanic: ApexWeaponMechanic.Windup ),
		BaseGun( "mp_weapon_doubletake", "Triple Take", "mdl/techart/mshop/weapons/class/sniper/tripletake/tripletake",
			WeaponBucket.ShotgunOrPrecision, "rifle", ApexAmmoTheme.Energy, ApexCrosshairStyle.TripleTake,
			"weapon_doubletake_fire_1p", "weapon_doubletake_fire_3p",
			dmg: 21, cycle: 0.83f, clip: 6, reserve: 48, fullAuto: false, reload: 2.6f, emptyReload: 3.4f,
			zoomFov: 32f, adsIn: 0.28f, recoilPitch: 1.8f, recoilYaw: 0.2f, pellets: 3, spread: 0.028f, adsSpreadScale: 0.45f,
			mechanic: ApexWeaponMechanic.AdsChoke ),
		BaseGun( "mp_weapon_bow", "Bocek Compound Bow", "mdl/techart/mshop/weapons/class/bow/compound/compound",
			WeaponBucket.ShotgunOrPrecision, "rifle", ApexAmmoTheme.Arrows, ApexCrosshairStyle.Bow,
			"weapon_bow_fire_LV2_1p_ExtBase", "weapon_bow2_fire_3p",
			dmg: 60, cycle: 0.50f, clip: 16, reserve: 48, fullAuto: false, reload: 0.8f, emptyReload: 0.8f,
			zoomFov: 46f, adsIn: 0.22f, recoilPitch: 0.9f, recoilYaw: 0.1f, spread: 0.022f, adsSpreadScale: 0.08f,
			mechanic: ApexWeaponMechanic.BowDraw ),

		// Shotguns
		BaseGun( "mp_weapon_energy_shotgun", "Peacekeeper", "mdl/techart/mshop/weapons/class/shotgun/peacekeeper/peacekeeper",
			WeaponBucket.ShotgunOrPrecision, "shotgun", ApexAmmoTheme.Shotgun, ApexCrosshairStyle.Peacekeeper,
			"weapon_peacekeeper_fire_1p", "weapon_peacekeeper_fire_3p",
			dmg: 9, cycle: 1.10f, clip: 5, reserve: 32, fullAuto: false, reload: 2.5f, emptyReload: 3.5f,
			zoomFov: 56f, adsIn: 0.20f, recoilPitch: 2.8f, recoilYaw: 0.4f, pellets: 11, spread: 0.068f, adsSpreadScale: 0.78f,
			mechanic: ApexWeaponMechanic.AdsChoke ),
		BaseGun( "mp_weapon_mastiff", "Mastiff Shotgun", "mdl/techart/mshop/weapons/class/shotgun/mastiff/mastiff",
			WeaponBucket.ShotgunOrPrecision, "shotgun", ApexAmmoTheme.Shotgun, ApexCrosshairStyle.Mastiff,
			"weapon_mastiff_fire_1p", "weapon_mastiff_fire_3p",
			dmg: 11, cycle: 0.90f, clip: 5, reserve: 32, fullAuto: false, reload: 0.51f, emptyReload: 0.51f,
			zoomFov: 56f, adsIn: 0.20f, recoilPitch: 3.0f, recoilYaw: 0.35f, pellets: 8, spread: 0.075f, adsSpreadScale: 0.55f,
			segmentedReload: true ),
		BaseGun( "mp_weapon_shotgun", "EVA-8 Auto", "mdl/techart/mshop/weapons/class/shotgun/eva8/eva8",
			WeaponBucket.ShotgunOrPrecision, "shotgun", ApexAmmoTheme.Shotgun, ApexCrosshairStyle.ShotgunBox,
			"weapon_eva8_fire_1p", "weapon_eva8_fire_3p",
			dmg: 7, cycle: 0.45f, clip: 8, reserve: 48, fullAuto: true, reload: 2.75f, emptyReload: 3.0f,
			zoomFov: 58f, adsIn: 0.18f, recoilPitch: 2.1f, recoilYaw: 0.35f, pellets: 8, spread: 0.070f, adsSpreadScale: 0.85f ),

		// Pistols
		BaseGun( "mp_weapon_wingman", "Wingman", "mdl/techart/mshop/weapons/class/pistol/wingman/wingman",
			WeaponBucket.Sidearm, "pistol", ApexAmmoTheme.Sniper, ApexCrosshairStyle.Smg,
			"weapon_wingman_fire_1p", "weapon_wingman_fire_3p",
			dmg: 45, cycle: 0.38f, clip: 6, reserve: 48, fullAuto: false, reload: 2.1f, emptyReload: 2.1f,
			zoomFov: 54f, adsIn: 0.15f, recoilPitch: 2.1f, recoilYaw: 0.30f, spread: 0.016f, adsSpreadScale: 0.06f ),
		BaseGun( "mp_weapon_autopistol", "RE-45 Auto", "mdl/techart/mshop/weapons/class/pistol/re45/re45",
			WeaponBucket.Sidearm, "pistol", ApexAmmoTheme.Light, ApexCrosshairStyle.Pistol,
			"weapon_re45auto_firstshot_1p", "weapon_re45auto_firstshot_3p",
			dmg: 12, cycle: 0.077f, clip: 16, reserve: 160, fullAuto: true, reload: 1.5f, emptyReload: 1.95f,
			zoomFov: 58f, adsIn: 0.14f, recoilPitch: 0.50f, recoilYaw: 0.25f, spread: 0.022f, adsSpreadScale: 0.12f ),
		BaseGun( "mp_weapon_semipistol", "P2020", "mdl/techart/mshop/weapons/class/pistol/p2020/p2020",
			WeaponBucket.Sidearm, "pistol", ApexAmmoTheme.Light, ApexCrosshairStyle.Pistol,
			"weapon_p2011_fire_1p", "weapon_p2011_fire_3p",
			dmg: 18, cycle: 0.140f, clip: 14, reserve: 120, fullAuto: false, reload: 1.25f, emptyReload: 1.25f,
			zoomFov: 58f, adsIn: 0.13f, recoilPitch: 0.65f, recoilYaw: 0.15f, spread: 0.015f, adsSpreadScale: 0.08f ),
		BaseGun( "mp_weapon_shotgun_pistol", "Mozambique Shotgun", "mdl/techart/mshop/weapons/class/pistol/mozambique/mozambique",
			WeaponBucket.Sidearm, "pistol", ApexAmmoTheme.Shotgun, ApexCrosshairStyle.Mozambique,
			"weapon_shotgunpistol_fire_1p", "weapon_shotgunpistol_fire_3p",
			dmg: 15, cycle: 0.45f, clip: 6, reserve: 48, fullAuto: true, reload: 2.1f, emptyReload: 2.6f,
			zoomFov: 58f, adsIn: 0.16f, recoilPitch: 1.9f, recoilYaw: 0.25f, pellets: 3, spread: 0.048f, adsSpreadScale: 0.55f ),

		// Special / Ultimate / Care Package Weapons
		new( "mp_weapon_sheila", "Sheila Mobile Minigun",
			"mdl/weapons/rampart_turret/ptpov_rampart_turret_mobile.rmdl", "mdl/Weapons/rampart_turret/w_rampart_turret.rmdl",
			WeaponBucket.Equipment, "rifle", ApexAmmoTheme.Heavy, ApexCrosshairStyle.Lmg,
			"weapon_sheilaturret_firstshot_1p", "weapon_sheilaturret_firstshot_3p",
			Damage: 14, CycleTime: 0.050f, ClipSize: 173, ReserveAmmo: 346, FullAuto: true, ReloadTime: 4.0f, EmptyReloadTime: 4.5f,
			ZoomFov: 48f, AdsTimeIn: 1.25f, RecoilPitch: 0.45f, RecoilYaw: 0.35f, Spread: 0.032f, AdsSpreadScale: 0.30f,
			Mechanic: ApexWeaponMechanic.Windup, ChargeTime: 1.25f ),
		new( "mp_weapon_epg", "EPG-1 Launcher",
			"mdl/weapons/epg/ptpov_epg.rmdl", "mdl/weapons/epg/w_epg.rmdl",
			WeaponBucket.Explosive, "rifle", ApexAmmoTheme.Energy, ApexCrosshairStyle.ShotgunBox,
			"weapon_epg_fire_1p", "weapon_epg_fire_3p",
			Damage: 110, CycleTime: 1.10f, ClipSize: 4, ReserveAmmo: 24, FullAuto: false, ReloadTime: 3.7f, EmptyReloadTime: 4.0f,
			ZoomFov: 55f, AdsTimeIn: 0.20f, RecoilPitch: 2.8f, RecoilYaw: 0.2f, Spread: 0.008f, AdsSpreadScale: 0.20f ),
		new( "mp_weapon_shotgun_pistol_epg", "Mozam-EPG (Exotic)",
			"mdl/techart/mshop/weapons/class/pistol/mozambique/mozambique_base_v.rmdl", "mdl/techart/mshop/weapons/class/pistol/mozambique/mozambique_base_w.rmdl",
			WeaponBucket.Explosive, "pistol", ApexAmmoTheme.Energy, ApexCrosshairStyle.Mozambique,
			"weapon_epg_fire_1p", "weapon_epg_fire_3p",
			Damage: 85, CycleTime: 1.05f, ClipSize: 3, ReserveAmmo: 24, FullAuto: false, ReloadTime: 1.9f, EmptyReloadTime: 2.3f,
			ZoomFov: 60f, AdsTimeIn: 0.18f, RecoilPitch: 2.4f, RecoilYaw: 0.25f, Spread: 0.014f, AdsSpreadScale: 0.20f ),
		new( "mp_ability_sniper_ult", "Vantage Sniper's Mark",
			"mdl/weapons/misc_vantage_ultimate/ptpov_misc_vantage_ultimate.rmdl", "mdl/weapons/misc_vantage_ultimate/w_misc_vantage_ultimate.rmdl",
			WeaponBucket.ShotgunOrPrecision, "rifle", ApexAmmoTheme.Sniper, ApexCrosshairStyle.Sniper,
			"weapon_sentinel_fire_1p", "weapon_sentinel_fire_3p",
			Damage: 65, CycleTime: 0.85f, ClipSize: 5, ReserveAmmo: 25, FullAuto: false, ReloadTime: 2.5f, EmptyReloadTime: 3.2f,
			ZoomFov: 18f, AdsTimeIn: 0.28f, RecoilPitch: 2.4f, RecoilYaw: 0.2f, Spread: 0.018f, AdsSpreadScale: 0.01f ),
		new( "mp_ability_ammosteal", "Ballistic Whistler Pistol",
			"mdl/Weapons/ballistic_pistol/ptpov_ballistic_pistol.rmdl", "mdl/Weapons/ballistic_pistol/w_ballistic_pistol.rmdl",
			WeaponBucket.Sidearm, "pistol", ApexAmmoTheme.Energy, ApexCrosshairStyle.Pistol,
			"Ballistic_Tac_Fire_1p", "Ballistic_Tac_Fire_3p",
			Damage: 50, CycleTime: 0.65f, ClipSize: 2, ReserveAmmo: 32, FullAuto: false, ReloadTime: 1.5f, EmptyReloadTime: 1.8f,
			ZoomFov: 56f, AdsTimeIn: 0.16f, RecoilPitch: 0.9f, RecoilYaw: 0.15f, Spread: 0.012f, AdsSpreadScale: 0.05f ),
		new( "mp_weapon_mortar_ring", "Fuse Motherlode Launcher",
			"mdl/Weapons/fuse_launcher/ptpov_fuse_launcher.rmdl", "mdl/Weapons/fuse_launcher/w_fuse_launcher.rmdl",
			WeaponBucket.Explosive, "rifle", ApexAmmoTheme.Shotgun, ApexCrosshairStyle.ShotgunBox,
			"Fuse_Ultimate_BreachMode_Mortar_Fire_1p", "Fuse_Ultimate_BreachMode_Mortar_Fire_3p",
			Damage: 95, CycleTime: 1.60f, ClipSize: 3, ReserveAmmo: 18, FullAuto: false, ReloadTime: 2.2f, EmptyReloadTime: 2.4f,
			ZoomFov: 24f, AdsTimeIn: 0.26f, RecoilPitch: 3.0f, RecoilYaw: 0.25f, Spread: 0.010f, AdsSpreadScale: 0.15f ),
		new( "mp_weapon_charge_gauntlet_alt_mode", "Sparrow Stinger Bow",
			"mdl/Weapons/sparrow_ult/ptpov_sparrow_ult.rmdl", "mdl/props/sparrow_ult_arrow/w_sparrow_ult_prop.rmdl",
			WeaponBucket.ShotgunOrPrecision, "rifle", ApexAmmoTheme.Arrows, ApexCrosshairStyle.Bow,
			"Sparrow_Ult_Bow_Fire_1P_ExtBase", "Sparrow_Ult_Bow_Fire_3P",
			Damage: 45, CycleTime: 0.85f, ClipSize: 3, ReserveAmmo: 24, FullAuto: false, ReloadTime: 1.5f, EmptyReloadTime: 1.8f,
			ZoomFov: 45f, AdsTimeIn: 0.24f, RecoilPitch: 1.2f, RecoilYaw: 0.12f, Spread: 0.016f, AdsSpreadScale: 0.04f,
			Mechanic: ApexWeaponMechanic.BowDraw, ChargeTime: 0.55f ),
		BaseGun( "mp_weapon_throwingknife", "Throwing Knife", "mdl/techart/mshop/weapons/class/cqc/throwingknife/throwingknife",
			WeaponBucket.Sidearm, "pistol", ApexAmmoTheme.Arrows, ApexCrosshairStyle.DotOnly,
			"weapon_ThrowingKnife_throw_1P", "weapon_ThrowingKnife_throw_1P",
			dmg: 100, cycle: 0.65f, clip: 1, reserve: 30, fullAuto: false, reload: 0.35f, emptyReload: 0.35f,
			zoomFov: 58f, adsIn: 0.16f, recoilPitch: 0.6f, recoilYaw: 0.1f, spread: 0.002f, adsSpreadScale: 0.1f ),
	];

	private readonly record struct MeleeDef( string Name, string Title, string ViewPath, string WorldPath, float Damage, float SwingDelay, string SwingSound );

	private static readonly MeleeDef[] Melees =
	[
		new( "r5_melee_bolo_sword", "Ash's Bolo Sword", "mdl/weapons/bolo_sword/ptpov_bolo_sword_ash.rmdl", "mdl/weapons/bolo_sword/w_bolo_sword.rmdl", 48, 0.48f, "Bat_Gameplay_Mvmt_Melee_Idle_Swing_Right_1P" ),
		new( "r5_melee_data_knife", "Ash Data Knife", "mdl/weapons/ash_dataknife/ash_dataknife_v21_base_v.rmdl", "mdl/weapons/ash_dataknife/ash_dataknife_v21_base_w.rmdl", 38, 0.55f, "Ash_Passive_Draw_KnifeMvmt" ),
		new( "r5_melee_shadow_claws", "Shadow Royale Claws", "mdl/Weapons/empty_handed/ptpov_shadowhand.rmdl", "mdl/weapons/empty_handed/w_empty_handed_human.rmdl", 50, 0.42f, "Bat_Gameplay_Mvmt_Melee_Idle_Swing_Left_1P" ),
	];

	private static GunDef Configure( GunDef gun, ApexWeaponData data )
	{
		if ( data == null ) return gun;

		var rate = data.Number( "fire_rate", 0 );
		var rateMax = data.Number( "fire_rate_max", 0 );
		var rechamber = data.Number( "rechamber_time", 0 );
		var burstCount = (int)data.Number( "burst_fire_count", gun.BurstCount );
		var burstDelay = data.Number( "burst_fire_delay", gun.BurstDelay );
		var clip = (int)data.Number( "ammo_clip_size", 0 );
		var pellets = (int)data.Number( "projectiles_per_shot", gun.Pellets );
		var semiAutoRaw = data.Number( "is_semi_auto", -1f );
		var fullAuto = semiAutoRaw >= 0f ? semiAutoRaw < 0.5f : gun.FullAuto;
		var segReload = data.Number( "reload_is_segmented", gun.SegmentedReload ? 1f : 0f ) > 0.5f;
		var headshotScale = data.Number( "critical_hit_damage_scale", gun.HeadshotScale );
		var deploy = data.Number( "deploy_time", gun.DeployTime );
		var chargeTime = data.Number( "charge_time", gun.ChargeTime );
		var rampSpeedup = data.Number( "fire_rate_max_time_speedup", gun.RampSpeedupTime );

		// Real cycle time: respect rechamber_time on bolt/lever/pump guns (Peacekeeper 1.1s, Sentinel 1.6s, Kraber 1.6s, 30-30 0.685s)
		// and fire_rate_max on ramping guns (Devotion 5 -> 15 rps over 1.5s)!
		float cycle;
		float rampStartCycle = gun.RampStartCycle;
		if ( rateMax > rate && rate > 0f )
		{
			cycle = 1f / rateMax;
			rampStartCycle = 1f / rate;
		}
		else
		{
			cycle = rate > 0f ? 1f / rate : gun.CycleTime;
			if ( rechamber > cycle )
				cycle = rechamber;
		}

		var reload = segReload
			? data.Number( "reloadsegment_time_loop", data.Number( "reload_time", gun.ReloadTime ) )
			: data.Number( "reload_time", gun.ReloadTime );
		var emptyReload = data.Number( "reloadempty_time", gun.EmptyReloadTime );
		if ( emptyReload <= 0f ) emptyReload = reload;

		// Real hipfire & ADS spread from RPak degrees (keep shotgun pellet spread intact!)
		var hipDeg = data.Number( "spread_stand_hip", -1f );
		var adsDeg = data.Number( "spread_stand_ads", -1f );
		var spread = gun.Spread;
		var adsSpreadScale = gun.AdsSpreadScale;
		if ( pellets <= 1 && hipDeg > 0.05f )
		{
			spread = Math.Clamp( MathF.Tan( hipDeg * (MathF.PI / 180f) ) * 0.45f, 0.004f, 0.065f );
			if ( adsDeg >= 0f )
				adsSpreadScale = adsDeg <= 0.02f ? 0.02f : Math.Clamp( adsDeg / hipDeg, 0.02f, 0.65f );
		}

		string Shot( string side, string fallback ) =>
			data.Text( "burst_or_looping_fire_sound_start_" + side,
			data.Text( "fire_sound_2_player_" + side, data.Text( "fire_sound_1_player_" + side, fallback ) ) );

		var isAbilityWeapon = gun.Name is "mp_ability_ammosteal" or "mp_weapon_mortar_ring" or "mp_weapon_charge_gauntlet_alt_mode" or "mp_weapon_throwingknife";
		return gun with
		{
			FireSound1p = isAbilityWeapon ? gun.FireSound1p : Shot( "1p", gun.FireSound1p ),
			FireSound3p = isAbilityWeapon ? gun.FireSound3p : Shot( "3p", gun.FireSound3p ),
			ClipSize = !isAbilityWeapon && clip > 0 ? clip : gun.ClipSize,
			CycleTime = isAbilityWeapon ? gun.CycleTime : cycle,
			FullAuto = isAbilityWeapon ? gun.FullAuto : fullAuto,
			BurstCount = burstCount,
			BurstDelay = burstDelay,
			Pellets = Math.Max( 1, pellets ),
			SegmentedReload = segReload,
			ReloadTime = reload > 0.05f ? reload : gun.ReloadTime,
			EmptyReloadTime = emptyReload > 0.05f ? emptyReload : gun.EmptyReloadTime,
			ZoomFov = isAbilityWeapon ? gun.ZoomFov : data.Number( "zoom_fov", gun.ZoomFov ),
			AdsTimeIn = data.Number( "zoom_time_in", gun.AdsTimeIn ),
			Damage = data.Number( "damage_near_value", gun.Damage ),
			Spread = spread,
			AdsSpreadScale = adsSpreadScale,
			HeadshotScale = headshotScale > 0.5f ? headshotScale : gun.HeadshotScale,
			DeployTime = deploy > 0.05f ? deploy : gun.DeployTime,
			ChargeTime = isAbilityWeapon ? gun.ChargeTime : (chargeTime > 0.05f ? chargeTime : gun.ChargeTime),
			RampStartCycle = rampStartCycle,
			RampSpeedupTime = rampSpeedup > 0.1f ? rampSpeedup : gun.RampSpeedupTime,
		};
	}

	internal static IEnumerable<(string Name, string Row)> RangeGuns( ApexAssets assets )
	{
		foreach ( var gun in Guns )
		{
			var pool = assets.WeaponData( gun.Name )?.Text( "ammo_pool_type" );
			yield return (gun.Name, pool is "bullet" or "highcal" or "special" or "shotgun" or "sniper" ? pool : "_none");
		}
	}

	private static IEnumerable<EntityDefinition> MakeGunSet( GunDef gun )
	{
		return EntityPrefab.WeaponSet<ApexFirearm>( "r5", gun.Bucket, gun.Name, gun.Title, gun.WorldPath, gun.ViewPath, w =>
		{
			var data = (Sandbox.Mounting.Directory.Get( "r5" ) as ApexMount)?.Assets?.WeaponData( gun.Name );
			var config = Configure( gun, data );
			w.ScriptName = gun.Name;
			w.DisplayName = gun.Title;
			w.CanCancelReload = config.SegmentedReload;
			w.ClipMaxSize = config.ClipSize;
			w.StartingAmmo = config.ClipSize + config.ReserveAmmo;
			w.PrimaryDelay = config.CycleTime;
			w.BaseCycleTime = config.CycleTime;
			w.PrimaryAutomatic = config.FullAuto;
			w.PartialReloadTime = config.ReloadTime;
			w.EmptyReloadTime = config.EmptyReloadTime;
			w.ReloadTime = config.ReloadTime;
			w.DeployTime = Math.Clamp( config.DeployTime, 0.22f, 1.2f );
			w.HoldType = config.HoldType;

			w.AmmoTheme = config.Theme;
			w.CrosshairStyle = config.Crosshair;
			w.FireSound1p = config.FireSound1p;
			w.FireSound3p = config.FireSound3p;
			w.ZoomFov = config.ZoomFov;
			w.AdsTimeIn = config.AdsTimeIn;
			w.AdsTimeOut = data?.Number( "zoom_time_out", config.AdsTimeIn * 0.85f ) ?? config.AdsTimeIn * 0.85f;
			w.ApexRecoilPitch = config.RecoilPitch;
			w.ApexRecoilYaw = config.RecoilYaw;
			w.HipSpread = config.Spread;
			w.AdsSpreadScale = config.AdsSpreadScale;
			w.Mechanic = config.Mechanic;
			w.BaseDamage = config.Damage;
			w.HeadshotMultiplier = config.HeadshotScale;
			w.ChargeDuration = config.ChargeTime;
			w.RampStartCycle = config.RampStartCycle;
			w.RampSpeedupTime = config.RampSpeedupTime;
			w.BaseBurstDelay = config.BurstDelay;
			w.IsExplosiveRounds = config.Name is "mp_weapon_epg" or "mp_weapon_shotgun_pistol_epg";

			w.Ballistics = w.Ballistics with
			{
				Damage = config.Damage,
				Pellets = Math.Max( 1, config.Pellets ),
				Range = 56755.84f,
				Radius = 0,
				Force = 667.973f,
				SpreadBase = new Vector2( config.Spread, config.Spread ),
				SpreadGrowth = Vector2.Zero,
				SpreadRecovery = 0,
			};

			w.Npc = w.Npc with
			{
				MinRange = 64,
				MaxRange = config.HoldType == "shotgun" ? 900 : 3200,
				BurstMin = config.FullAuto ? 3 : 1,
				BurstMax = config.FullAuto ? 7 : 2,
				RestMin = 0.45f,
				RestMax = 1.1f,
				SpreadScale = 1.4f,
			};

			if ( config.BurstCount > 1 )
			{
				w.Burst = new( config.BurstCount, config.CycleTime, (config.BurstCount - 1) * config.CycleTime + config.BurstDelay );
				w.DefaultBurstMode = true;
				w.BurstMode = true;
			}
		}, v =>
		{
			v.WeaponClass = gun.Name;
			v.Idle = gun.Name switch
			{
				"mp_ability_ammosteal" => "ptpov_ballistic_pistol_idle",
				"mp_weapon_mortar_ring" => "idle_aim_refresh",
				"mp_weapon_throwingknife" => "idle_seq_knife",
				_ => "idle",
			};
			v.Draw = gun.Name switch
			{
				"mp_ability_ammosteal" => "ptpov_ballistic_pistol_pullout",
				"mp_weapon_mortar_ring" => "raise_refresh",
				"mp_weapon_charge_gauntlet_alt_mode" => "raise",
				"mp_weapon_throwingknife" => "draw_seq_knife",
				_ => "draw",
			};
			v.Fire = gun.Name switch
			{
				"mp_ability_ammosteal" => "ptpov_ballistic_pistol_fire_onehanded",
				"mp_weapon_mortar_ring" => "fire_blend_refresh",
				"mp_weapon_charge_gauntlet_alt_mode" => "fire_preCharge",
				"mp_weapon_throwingknife" => "toss_seq_knife",
				_ => "fire",
			};
			v.Reload = "reload";
			v.UseEmptyReload = !gun.SegmentedReload;
			if ( gun.SegmentedReload )
			{
				v.Reload = "reload_segStart";
				v.ReloadInsert = "reload_segLoop";
				v.ReloadEnd = "reload_segEnd";
				v.IsIncremental = true;
			}
			v.DryFire = null;
			v.ReplaceHands = true;
			v.FieldOfView = 55f;
			AddArms( v );
		}, worldEffects: true );
	}

	private static IEnumerable<EntityDefinition> MakeMeleeSet( MeleeDef m )
	{
		return EntityPrefab.WeaponSet<ApexMeleeWeapon>( "r5", WeaponBucket.Melee, m.Name, m.Title, m.WorldPath, m.ViewPath, w =>
		{
			w.DisplayName = m.Title;
			w.Damage = m.Damage;
			w.Range = 92f;
			w.SwingDelay = m.SwingDelay;
			w.MissSwingDelay = m.SwingDelay + 0.08f;
			w.DeployTime = 0.30f;
			w.HoldType = "melee";
			w.SwingSoundEvent = m.SwingSound;
		}, v =>
		{
			v.WeaponClass = m.Name;
			v.Idle = m.Name switch
			{
				"r5_melee_bolo_sword" => "idle_seq",
				"r5_melee_data_knife" => "draw",
				_ => "idle",
			};
			v.Draw = m.Name switch
			{
				"r5_melee_bolo_sword" => "draw_seq",
				"r5_melee_data_knife" => "draw",
				_ => "draw",
			};
			v.Fire = m.Name switch
			{
				"r5_melee_bolo_sword" => "melee_dash_seq",
				"r5_melee_data_knife" => "retrieve_success",
				_ => "melee_idle",
			};
			v.ReplaceHands = !m.Name.Contains( "shadow", StringComparison.OrdinalIgnoreCase );
			v.FieldOfView = 55f;
			AddArms( v );
		} );
	}

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All()
	{
		// 1. All Apex Firearms & Special Weapons
		foreach ( var gun in Guns )
		{
			foreach ( var def in MakeGunSet( gun ) )
				yield return def;
		}

		// 2. Non-heirloom Melee Weapons (Bolo Sword, Data Knife, Shadow Royale Claws)
		foreach ( var m in Melees )
		{
			foreach ( var def in MakeMeleeSet( m ) )
				yield return def;
		}

		// 3. Apex Ordnance (Frag Grenade, Arc Star, Thermite Grenade)
		foreach ( var def in EntityPrefab.WeaponSet<ApexOrdnance>( "r5", WeaponBucket.Explosive, "r5_frag_grenade", "Frag Grenade",
			"mdl/weapons/grenades/m20_f_grenade.rmdl", "mdl/weapons/grenades/ptpov_frag_grenade_held.rmdl", w =>
			{
				w.DisplayName = "Frag Grenade";
				w.Kind = ApexOrdnanceKind.Frag;
				w.ProjectileModel = "mdl/Weapons/grenades/m20_f_grenade_projectile.rmdl";
				w.HoldType = "grenade";
				w.PrimaryDelay = 0.85f;
			}, v =>
			{
				v.WeaponClass = "r5_frag_grenade";
				v.Idle = "idle_seq";
				v.Draw = "draw_seq";
				v.Fire = "atk_toss_seq";
				v.ReplaceHands = true;
				v.FieldOfView = 55f;
				AddArms( v );
			} ) )
			yield return def;

		foreach ( var def in EntityPrefab.WeaponSet<ApexOrdnance>( "r5", WeaponBucket.Explosive, "r5_arc_star", "Arc Star",
			"mdl/weapons_r5/loot/w_loot_wep_iso_shuriken.rmdl", "mdl/weapons/shuriken/ptpov_shuriken_held.rmdl", w =>
			{
				w.DisplayName = "Arc Star";
				w.Kind = ApexOrdnanceKind.ArcStar;
				w.ProjectileModel = "mdl/weapons_r5/loot/w_loot_wep_iso_shuriken.rmdl";
				w.HoldType = "grenade";
				w.PrimaryDelay = 0.80f;
			}, v =>
			{
				v.WeaponClass = "r5_arc_star";
				v.Idle = "idle_seq";
				v.Draw = "draw_seq";
				v.Fire = "atk_seq";
				v.ReplaceHands = true;
				v.FieldOfView = 55f;
				AddArms( v );
			} ) )
			yield return def;

		foreach ( var def in EntityPrefab.WeaponSet<ApexOrdnance>( "r5", WeaponBucket.Explosive, "r5_thermite_grenade", "Thermite Grenade",
			"mdl/Weapons/grenades/w_thermite_grenade.rmdl", "mdl/Weapons/grenades/ptpov_thermite_grenade_held.rmdl", w =>
			{
				w.DisplayName = "Thermite Grenade";
				w.Kind = ApexOrdnanceKind.Thermite;
				w.ProjectileModel = "mdl/Weapons/grenades/w_thermite_grenade_projectile.rmdl";
				w.HoldType = "grenade";
				w.PrimaryDelay = 0.85f;
			}, v =>
			{
				v.WeaponClass = "r5_thermite_grenade";
				v.Idle = "idle_seq";
				v.Draw = "draw_seq";
				v.Fire = "toss_seq";
				v.ReplaceHands = true;
				v.FieldOfView = 55f;
				AddArms( v );
			} ) )
			yield return def;

		// 4. Lifeline Care Package Ult Caller (interactive hologram placement + sky drop pod!)
		foreach ( var def in EntityPrefab.WeaponSet<ApexCarePackageCaller>( "r5", WeaponBucket.Explosive, "r5_lifeline_care_package", "Lifeline Care Package",
			"mdl/vehicle/droppod_loot/droppod_loot_LL_holo.rmdl", "mdl/weapons/empty_handed/ptpov_emptyhand.rmdl", w =>
			{
				w.DisplayName = "Lifeline Care Package";
				w.HoldType = "grenade";
				w.PrimaryDelay = 2.0f;
			}, v =>
			{
				v.WeaponClass = "r5_lifeline_care_package";
				v.Idle = "idle";
				v.Draw = "draw";
				v.Fire = "melee_idle";
				v.ReplaceHands = true;
				v.FieldOfView = 55f;
				AddArms( v );
			} ) )
			yield return def;
	}

	public sealed record MenuWeaponEntry( string PrefabName, string ScriptName, string Title, string Category, ApexAmmoTheme Theme, string BaseViewPath, string Subtitle );

	private static string ClassifyGunCategory( GunDef g ) => g.Name switch
	{
		"mp_weapon_rspn101" or "mp_weapon_vinson" or "mp_weapon_hemlok" or "mp_weapon_energy_ar" or "mp_weapon_nemesis" => "Assault",
		"mp_weapon_r97" or "mp_weapon_car" or "mp_weapon_volt_smg" or "mp_weapon_alternator_smg" or "mp_weapon_pdw" => "SMG",
		"mp_weapon_lmg" or "mp_weapon_esaw" or "mp_weapon_lstar" or "mp_weapon_dragon_lmg" or "mp_weapon_mounted_turret_weapon" => "LMG",
		"mp_weapon_g2" or "mp_weapon_3030" or "mp_weapon_doubletake" or "mp_weapon_bow" => "Marksman",
		"mp_weapon_dmr" or "mp_weapon_sentinel" or "mp_weapon_defender" or "mp_weapon_sniper" => "Sniper",
		"mp_weapon_shotgun" or "mp_weapon_mastiff" or "mp_weapon_energy_shotgun" or "mp_weapon_shotgun_pistol" => "Shotgun",
		"mp_weapon_wingman" or "mp_weapon_semipistol" or "mp_weapon_autopistol" => "Pistol",
		_ => "Exotic"
	};

	/// <summary>Returns the catalog of Apex firearms, melee weapons, and ordnance for the Q-menu.</summary>
	public static List<MenuWeaponEntry> GetMenuWeaponCatalog()
	{
		var list = new List<MenuWeaponEntry>( Guns.Length + Melees.Length + 4 );
		foreach ( var g in Guns )
			list.Add( new MenuWeaponEntry( g.Name, g.Name, g.Title, ClassifyGunCategory( g ), g.Theme, g.ViewPath, $"{g.Theme}  •  {g.Damage:0} DMG  •  {g.ClipSize} MAG" ) );
		foreach ( var m in Melees )
			list.Add( new MenuWeaponEntry( m.Name, m.Name, m.Title, "Melee", ApexAmmoTheme.Plasma, m.ViewPath, "Melee Weapon" ) );
		list.Add( new MenuWeaponEntry( "r5_frag_grenade", "r5_frag_grenade", "Frag Grenade", "Ordnance", ApexAmmoTheme.Heavy, "mdl/weapons/grenades/m20_f_grenade.rmdl", "Explosive Ordnance" ) );
		list.Add( new MenuWeaponEntry( "r5_arc_star", "r5_arc_star", "Arc Star", "Ordnance", ApexAmmoTheme.Energy, "mdl/weapons_r5/loot/w_loot_wep_iso_shuriken.rmdl", "Sticky Shock Ordnance" ) );
		list.Add( new MenuWeaponEntry( "r5_thermite_grenade", "r5_thermite_grenade", "Thermite Grenade", "Ordnance", ApexAmmoTheme.Shotgun, "mdl/Weapons/grenades/w_thermite_grenade.rmdl", "Incendiary Wall Ordnance" ) );
		list.Add( new MenuWeaponEntry( "r5_lifeline_care_package", "r5_lifeline_care_package", "Lifeline Care Package", "Exotic", ApexAmmoTheme.Energy, "mdl/vehicle/droppod_loot/droppod_loot_animated.rmdl", "Lifeline Ultimate Drop Pod" ) );
		return list;
	}

	internal static void AddArms( ViewModel view )
	{
		var arms = new GameObject( view.GameObject, false, "arms" );
		var renderer = arms.AddComponent<SkinnedModelRenderer>();
		renderer.UseAnimGraph = false;
		renderer.BoneMergeTarget = view.Renderer;
		renderer.RenderOptions.Game = false;
		renderer.RenderOptions.Overlay = true;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		var model = arms.AddComponent<MountedModel>();
		model.MountName = "r5";
		model.ModelPath = ArmsModel;
		model.Renderer = renderer;
		arms.Enabled = !view.ReplaceHands || !ApexViewModel.UseSandboxHands;
	}
}

/// <summary>
/// Authentic Apex Legends firearm: real Miles v50 multi-layer audio, smooth ADS FOV zoom &amp; sensitivity scaling,
/// spring view kick + recoil climb, jump/land view punch &amp; gestures, sprint raise/lower &amp; camera drop,
/// weapon inspect, 3D RUI gun screens, dynamic Apex crosshairs, hitmarkers, muzzle/tracer/impact FX, and
/// weapon-specific mechanics (HAVOC windup, Devotion ramp, L-STAR heat, PK/Triple Take choke, Bocek bow draw,
/// Nemesis burst ramp).
/// </summary>
[Title( "Apex Legends Firearm" )]
[Category( "Respawn" )]
public sealed class ApexFirearm : BulletWeapon, PlayerController.IEvents
{
	private bool _inspectPressed;
	void PlayerController.IEvents.PreInput()
	{
		if ( !IsActive || !HasOwner || Owner.IsProxy || !Input.Pressed( "flashlight" ) ) return;
		Input.Clear( "flashlight" );
		_inspectPressed = true;
	}


	private const float DefaultFov = 70f;
	private const float DefaultVmFov = 55f;
	private const float SprintViewOffset = -6f;

	[Property] public float PartialReloadTime { get; set; } = 2.2f;
	[Property] public float EmptyReloadTime { get; set; } = 2.8f;
	[Property] public float ZoomFov { get; set; } = 52f;
	[Property] public float AdsTimeIn { get; set; } = 0.20f;
	[Property] public float AdsTimeOut { get; set; } = 0.17f;
	[Property] public float ApexRecoilPitch { get; set; } = 0.65f;
	[Property] public float ApexRecoilYaw { get; set; } = 0.25f;
	[Property] public float HipSpread { get; set; } = 0.018f;
	[Property] public float AdsSpreadScale { get; set; } = 0.10f;
	[Property] public float BaseCycleTime { get; set; } = 0.1f;
	[Property] public float BaseDamage { get; set; } = 18f;
	[Property] public string FireSound1p { get; set; }
	[Property] public string FireSound3p { get; set; }
	[Property] public bool IsExplosiveRounds { get; set; }
	[Property] public bool DefaultBurstMode { get; set; }
	internal bool HasRechamber => (Script?.Number( "rechamber_time", 0f ) ?? 0f) > 0.05f
		|| ScriptName is "mp_weapon_sentinel" or "mp_weapon_sniper" or "mp_weapon_energy_shotgun" or "mp_weapon_3030" or "mp_ability_sniper_ult";
	[Property] public float HeadshotMultiplier { get; set; } = 1.5f;
	[Property] public float ChargeDuration { get; set; } = 0.42f;
	[Property] public float RampStartCycle { get; set; } = 0.20f;
	[Property] public float RampSpeedupTime { get; set; } = 1.5f;
	[Property] public float BaseBurstDelay { get; set; } = 0.24f;
	[Property] public ApexAmmoTheme AmmoTheme { get; set; } = ApexAmmoTheme.Light;
	[Property] public ApexCrosshairStyle CrosshairStyle { get; set; } = ApexCrosshairStyle.Assault;
	[Property] public ApexWeaponMechanic Mechanic { get; set; } = ApexWeaponMechanic.Standard;

	internal override bool UsesBurstFire => BurstMode && Burst is { Rounds: > 1 };

	private int _baseClipSize;
	private float _basePartialReload;
	private float _baseEmptyReload;
	private float _baseAdsIn;
	private float _baseAdsOut;
	private float _baseDeployTime;
	private bool _baseFullAuto;
	private BurstSettings _baseBurst;
	private bool _baseBurstMode;
	private bool _baseStatsCaptured;
	private ApexAttachmentDef _optic;
	private ApexAttachmentDef _barrel;
	private ApexAttachmentDef _laser;
	private ApexAttachmentDef _mag;
	private ApexAttachmentDef _bolt;
	private ApexAttachmentDef _stock;
	private ApexAttachmentDef _hopUp;
	private bool _altZoom;
	private float _altZoomFrac;
	private float SmoothAltZoom => _altZoomFrac * _altZoomFrac * (3f - 2f * _altZoomFrac);
	private bool _altFireMode;
	private TimeSince _sinceHolstered;
	private bool _holsteredAutoReloaded;
	private int _shotPatternIndex;
	private Color _hitmarkerColor = new( 1f, 0.25f, 0.2f );

	internal bool IsAltZoom => _altZoom;
	internal float ZoomToggleFrac => SmoothAltZoom;
	internal bool IsAltFireMode => _altFireMode;
	internal ApexAttachmentDef EquippedOptic => _optic;
	internal ApexAttachmentDef EquippedBarrel => _barrel;
	internal ApexAttachmentDef EquippedLaser => _laser;
	internal ApexAttachmentDef EquippedMag => _mag;
	internal ApexAttachmentDef EquippedBolt => _bolt;
	internal ApexAttachmentDef EquippedStock => _stock;
	internal ApexAttachmentDef EquippedHopUp => _hopUp;

	[Property] public string ScriptName { get; set; }
	private ApexWeaponData Script => (Sandbox.Mounting.Directory.Get( "r5" ) as ApexMount)?.Assets?.WeaponData( ScriptName );
	private int _audioShots;
	private bool _loopActive;
	private float _loopStopAt;
	private List<SoundHandle> _fireLoop;
	private List<SoundHandle> _chargeSoundHandles;
	private object _chargeToken;
	private bool _worldFire;
	private string _fireEnd;
	private TimeSince _audioAge;

	protected override void OnDisabled()
	{
		StopFiringSound();
		StopChargeSound();
		base.OnDisabled();
	}

	private void StartChargeSound( string soundName )
	{
		if ( string.IsNullOrEmpty( soundName ) || !GameObject.IsValid() ) return;
		StopChargeSound();
		var token = new object();
		_chargeToken = token;
		_chargeSoundHandles = ApexMilesPlayer.Play( soundName, GameObject, !LocalPlayer, volume: 0.85f,
			stillActive: () => _chargeToken == token && GameObject.IsValid() && IsActive );
	}

	private void StopChargeSound()
	{
		_chargeToken = null;
		var handles = _chargeSoundHandles;
		_chargeSoundHandles = null;
		if ( handles is null ) return;
		foreach ( var h in handles )
			if ( h.IsValid() ) h.Stop( 0.04f );
	}

	private float CurrentAmmoClipPct => ClipMaxSize > 0 ? Math.Clamp( 100f * Clip1 / ClipMaxSize, 0f, 100f ) : 100f;

	private void StopFiringSound()
	{
		var wasActive = _loopActive;
		_loopActive = false;
		_audioShots = 0;
		_loopToken = null;
		var loop = _fireLoop;
		_fireLoop = null;
		if ( loop != null )
			foreach ( var handle in loop )
				if ( handle.IsValid() ) handle.Stop( 0.03f );
		var endEvt = _fireEnd;
		_fireEnd = null;
		if ( wasActive && !string.IsNullOrEmpty( endEvt ) && GameObject.IsValid() )
			ApexMilesPlayer.Play( endEvt, GameObject, _worldFire, ammoClipPct: CurrentAmmoClipPct );
	}

	private float ShotGap => Math.Clamp( PrimaryDelay * 1.30f, 0.07f, 0.30f );

	private void PlayFiringSound()
	{
		var data = Script;
		var suffix = LocalPlayer ? "1p" : "3p";
		var fallback = LocalPlayer || string.IsNullOrEmpty( FireSound3p ) ? FireSound1p : FireSound3p;
		var mod = data?.Mod( _hopUp );
		string Event( string prefix ) => mod?.Text( prefix + suffix ) ?? data?.Text( prefix + suffix );
		var first = Event( "burst_or_looping_fire_sound_start_" );
		var middle = Event( "burst_or_looping_fire_sound_middle_" );
		var resume = Event( "burst_or_looping_fire_sound_resume_" );
		var f1 = Event( "fire_sound_1_player_" );
		var f2 = Event( "fire_sound_2_player_" );
		var f3 = Event( "fire_sound_3_player_" );
		var usesLooping = (mod is not null && mod.Values.ContainsKey( "looping_sounds" ))
			? mod.Number( "looping_sounds", 0f ) > 0.5f
			: (data?.Number( "looping_sounds", 0f ) ?? 0f) > 0.5f;

		// Custom one-shot overrides for special weapons whose base WEPN fire_sound is CodeValue-gated or missing.
		string customOverride = null;
		if ( ScriptName == "mp_weapon_bow" )
		{
			customOverride = LocalPlayer
				? (_bowReleaseCharge >= 0.65f ? "weapon_bow_fire_LV2_1p_ExtBase" : "weapon_bow_fire_Lv1_1p_ExtBase")
				: "weapon_bow2_fire_3p";
		}
		else if ( ScriptName == "mp_weapon_charge_gauntlet_alt_mode" )
		{
			customOverride = LocalPlayer ? "Sparrow_Ult_Bow_Fire_1P_ExtBase" : "Sparrow_Ult_Bow_Fire_3P";
		}
		else if ( ScriptName == "mp_ability_ammosteal" )
		{
			customOverride = LocalPlayer ? "Ballistic_Tac_Fire_1p" : "Ballistic_Tac_Fire_3p";
		}
		else if ( ScriptName == "mp_weapon_mortar_ring" )
		{
			customOverride = LocalPlayer ? "Fuse_Ultimate_BreachMode_Mortar_Fire_1p" : "Fuse_Ultimate_BreachMode_Mortar_Fire_3p";
		}

		_worldFire = !LocalPlayer;
		var volume = LocalPlayer ? 0.95f : 1f;
		var ammoPct = CurrentAmmoClipPct;

		if ( !string.IsNullOrEmpty( customOverride ) )
		{
			ApexMilesPlayer.Play( customOverride, GameObject, _worldFire, volume, ammoClipPct: ammoPct );
			return;
		}

		// Recorded multi-round burst weapons (Hemlok, Nemesis): the start event contains the full burst,
		// and the middle slot holds its one-shot environmental return (_env).
		if ( !usesLooping && middle != null && middle.EndsWith( "_env", StringComparison.OrdinalIgnoreCase ) )
		{
			if ( _audioAge > ShotGap ) _audioShots = 0;
			_audioAge = 0;
			if ( _audioShots++ == 0 )
			{
				ApexMilesPlayer.Play( first ?? f2 ?? f1 ?? fallback, GameObject, _worldFire, volume, ammoClipPct: ammoPct );
				ApexMilesPlayer.Play( middle, GameObject, _worldFire, 0.45f, ammoClipPct: ammoPct );
			}
			return;
		}

		// Looping automatic & burst weapons (R-301, Flatline, CAR, Volt, Alternator, Prowler, M600, RE-45,
		// R-99, Rampage, Devotion, L-STAR, HAVOC, Sheila):
		// Play per-shot layers (fire_sound_1/2/3) on every shot, and immediately start BOTH start/resume
		// (one-shot attack transient) AND middle (looping body) on shot 1, stopping middle + playing end when firing stops.
		if ( (usesLooping || middle != null) && !string.IsNullOrEmpty( middle ) )
		{
			if ( !string.IsNullOrEmpty( f1 ) )
				ApexMilesPlayer.Play( f1, GameObject, _worldFire, volume, ammoClipPct: ammoPct );
			if ( !string.IsNullOrEmpty( f2 ) )
				ApexMilesPlayer.Play( f2, GameObject, _worldFire, volume, ammoClipPct: ammoPct );
			if ( !string.IsNullOrEmpty( f3 ) )
				ApexMilesPlayer.Play( f3, GameObject, _worldFire, volume, ammoClipPct: ammoPct );

			_audioAge = 0;
			_audioShots++;
			_loopStopAt = Time.Now + ShotGap;
			_fireEnd = Event( "burst_or_looping_fire_sound_end_" );

			if ( !_loopActive )
			{
				_loopActive = true;
				var startEvt = Mechanic == ApexWeaponMechanic.RampFireRate && _charge > 0.15f && !string.IsNullOrEmpty( resume )
					? resume
					: first;
				if ( !string.IsNullOrEmpty( startEvt ) )
					ApexMilesPlayer.Play( startEvt, GameObject, _worldFire, volume, ammoClipPct: ammoPct );

				var token = new object();
				_loopToken = token;
				var seekSec = Mechanic == ApexWeaponMechanic.RampFireRate ? _charge * RampSpeedupTime : 0f;
				_fireLoop = ApexMilesPlayer.Play( middle, GameObject, _worldFire, volume, loop: true,
					stillActive: () => _loopActive && _loopToken == token && GameObject.IsValid() && IsActive,
					ammoClipPct: ammoPct, seekSeconds: seekSec );
			}
			else
			{
				ApexMilesPlayer.UpdateAmmoClipPct( _fireLoop, ammoPct );
			}
			return;
		}

		// Non-looping single-shot weapons (shotguns, snipers, semi-auto pistols/marksman, EPG):
		var playedAny = false;
		if ( !string.IsNullOrEmpty( f1 ) ) { ApexMilesPlayer.Play( f1, GameObject, _worldFire, volume, ammoClipPct: ammoPct ); playedAny = true; }
		if ( !string.IsNullOrEmpty( f2 ) ) { ApexMilesPlayer.Play( f2, GameObject, _worldFire, volume, ammoClipPct: ammoPct ); playedAny = true; }
		if ( !string.IsNullOrEmpty( f3 ) ) { ApexMilesPlayer.Play( f3, GameObject, _worldFire, volume, ammoClipPct: ammoPct ); playedAny = true; }
		if ( !playedAny )
			ApexMilesPlayer.Play( first ?? fallback, GameObject, _worldFire, volume, ammoClipPct: ammoPct );
	}
	private object _loopToken;

	private float BuiltInAltZoomFov => Script?.Number( "zoom_toggle_fov", 0f ) ?? 0f;

	internal float EffectiveZoomFov
	{
		get
		{
			var baseFov = _optic is { ZoomFov: > 0f } ? _optic.ZoomFov : ZoomFov;
			var altFov = _optic is { AltZoomFov: > 0f } ? _optic.AltZoomFov : (_optic is null ? BuiltInAltZoomFov : 0f);
			return altFov > 0f ? MathX.Lerp( baseFov, altFov, SmoothAltZoom ) : baseFov;
		}
	}

	private float RecoilMultiplier => _barrel?.RecoilScale ?? 1f;
	private float HipSpreadMultiplier => _laser?.HipSpreadScale ?? 1f;
	private float ReloadMultiplier => (_mag?.ReloadScale ?? 1f) * (_stock?.ReloadScale ?? 1f);
	private float AdsMultiplier => _stock?.AdsScale ?? 1f;
	private bool HasTurbocharger => _hopUp?.HopUp == ApexHopUpKind.Turbocharger;
	private bool HasSkullpiercer => _hopUp?.HopUp == ApexHopUpKind.Skullpiercer;
	private bool HasHammerpoint => _hopUp?.HopUp == ApexHopUpKind.Hammerpoint;
	private bool HasDisruptor => _hopUp?.HopUp == ApexHopUpKind.Disruptor;
	private bool HasSelectfire => _hopUp?.HopUp == ApexHopUpKind.Selectfire;
	private bool HasAnvil => _hopUp?.HopUp == ApexHopUpKind.AnvilReceiver;
	private bool HasDoubleTap => _hopUp?.HopUp == ApexHopUpKind.DoubleTap;
	private bool SupportsFireModeToggle => HasSelectfire || HasAnvil || HasDoubleTap
		|| ScriptName is "mp_weapon_rspn101" or "mp_weapon_vinson" or "mp_weapon_hemlok";

	private void CaptureBaseStats()
	{
		if ( _baseStatsCaptured ) return;
		_baseStatsCaptured = true;
		if ( DefaultBurstMode && Burst is { Rounds: > 1 } )
			BurstMode = true;
		_baseClipSize = PrimaryClipSize;
		_basePartialReload = PartialReloadTime;
		_baseEmptyReload = EmptyReloadTime;
		_baseAdsIn = AdsTimeIn;
		_baseAdsOut = AdsTimeOut;
		_baseDeployTime = DeployTime;
		_baseFullAuto = PrimaryAutomatic;
		_baseBurst = Burst;
		_baseBurstMode = BurstMode;
	}

	public string FireModeLabel
	{
		get
		{
			if ( _altFireMode )
			{
				if ( HasSelectfire && ScriptName == "mp_weapon_pdw" ) return "FULL AUTO";
				if ( HasSelectfire && ScriptName == "mp_weapon_energy_ar" ) return "SINGLE BEAM";
				if ( HasAnvil && ScriptName is "mp_weapon_rspn101" or "mp_weapon_vinson" ) return "ANVIL SINGLE";
				if ( HasDoubleTap && ScriptName is "mp_weapon_g2" or "mp_weapon_shotgun" ) return "DOUBLE TAP";
				return "SINGLE FIRE";
			}
			if ( BurstMode && Burst is { Rounds: > 1 } b )
				return $"{b.Rounds}-ROUND BURST";
			return PrimaryAutomatic ? "FULL AUTO" : "SEMI-AUTO";
		}
	}

	public bool ToggleFireMode()
	{
		if ( !SupportsFireModeToggle ) return false;
		_altFireMode = !_altFireMode;
		RecalculateAttachmentStats();
		ApexMilesPlayer.Play( "UI_InGame_Inventory_Select", GameObject, world: false, volume: 0.55f );
		return true;
	}

	private void RecalculateAttachmentStats()
	{
		CaptureBaseStats();
		var reloadScale = ReloadMultiplier;
		PartialReloadTime = _basePartialReload * reloadScale;
		EmptyReloadTime = _baseEmptyReload * reloadScale;
		DeployTime = _baseDeployTime * (_stock?.DeployScale ?? 1f);

		var adsIn = _baseAdsIn;
		var adsOut = _baseAdsOut;
		if ( _optic is not null && Script?.Mod( _optic ) is { } opticMod )
		{
			adsIn = opticMod.Number( "zoom_time_in", adsIn );
			adsOut = opticMod.Number( "zoom_time_out", adsOut );
		}
		AdsTimeIn = adsIn * AdsMultiplier;
		AdsTimeOut = adsOut * AdsMultiplier;

		var cycle = BaseCycleTime * (_bolt?.FireRateScale ?? 1f);
		var dmg = BaseDamage;
		PrimaryAutomatic = _baseFullAuto;
		Burst = _baseBurst;
		BurstMode = _baseBurstMode;

		if ( _altFireMode )
		{
			if ( HasSelectfire && ScriptName == "mp_weapon_pdw" )
			{
				PrimaryAutomatic = true;
				Burst = null;
				BurstMode = false;
				cycle = 0.075f;
			}
			else if ( HasSelectfire && ScriptName == "mp_weapon_energy_ar" )
			{
				PrimaryAutomatic = false;
				dmg = BaseDamage * 3.1f;
				cycle = 0.72f;
			}
			else if ( HasAnvil && ScriptName is "mp_weapon_rspn101" or "mp_weapon_vinson" )
			{
				PrimaryAutomatic = false;
				dmg = ScriptName == "mp_weapon_vinson" ? 43f : 35f;
				cycle = 0.30f;
			}
			else if ( HasDoubleTap && ScriptName is "mp_weapon_g2" or "mp_weapon_shotgun" )
			{
				PrimaryAutomatic = false;
				Burst = new( 2, 0.11f, cycle + 0.18f );
				BurstMode = true;
			}
			else if ( ScriptName is "mp_weapon_rspn101" or "mp_weapon_vinson" or "mp_weapon_hemlok" )
			{
				PrimaryAutomatic = false;
				Burst = null;
				BurstMode = false;
				cycle = MathF.Max( cycle, 0.13f );
			}
		}

		if ( Mechanic != ApexWeaponMechanic.RampFireRate )
			PrimaryDelay = cycle;
		Ballistics = Ballistics with { Damage = dmg };
	}

	/// <summary>Gold Shotgun Bolt (Lv. 4): automatically reloads 1 shell into the chamber when sliding.</summary>
	public void TrySlideReloadShell()
	{
		if ( _bolt?.SlideReloadShell != true || Clip1 >= PrimaryClipSize )
			return;
		Clip1 = Math.Min( PrimaryClipSize, Clip1 + 1 );
		ApexMilesPlayer.Play( "UI_InGame_Inventory_Select", GameObject, world: false, volume: 0.45f );
	}

	public bool CanEquipAttachment( ApexAttachmentDef def, out string reason )
	{
		reason = "";
		if ( def is null ) { reason = "Invalid"; return false; }

		// Strict 1:1 per-weapon Apex attachment rules (enforces optic classes, barrel vs laser, bolt, stock, mag ammo, hop-ups).
		if ( !ApexAttachments.IsWeaponCompatible( ScriptName, def, out reason ) )
			return false;

		return true;
	}

	public bool TryEquipAttachment( ApexAttachmentDef def, out ApexAttachmentDef swapped )
	{
		swapped = null;
		if ( !CanEquipAttachment( def, out _ ) )
			return false;

		CaptureBaseStats();

		switch ( def.Slot )
		{
			case ApexAttachmentSlot.Optic:
				swapped = _optic;
				_optic = def;
				if ( Script?.Mod( def ) is { } optic )
					_optic = def with { ZoomFov = optic.Number( "zoom_fov", def.ZoomFov ), AltZoomFov = optic.Number( "zoom_toggle_fov", def.AltZoomFov ) };
				_altZoom = false;
				_altZoomFrac = 0f;
				_screensBuiltFor = null; // Rebuild 3D RUI optic reticle
				break;
			case ApexAttachmentSlot.Barrel:
				swapped = _barrel;
				_barrel = def;
				break;
			case ApexAttachmentSlot.Laser:
				swapped = _laser;
				_laser = def;
				break;
			case ApexAttachmentSlot.Mag:
				swapped = _mag;
				_mag = def;
				var newClip = Math.Max( _baseClipSize + 1, (int)MathF.Round( _baseClipSize * (1f + def.ClipBonusPct) ) );
				if ( Script?.Mod( def ) is { } mag ) newClip = (int)mag.Number( "ammo_clip_size", newClip );
				ClipMaxSize = newClip;
				Clip1 = Math.Min( newClip, Clip1 );
				break;
			case ApexAttachmentSlot.Bolt:
				swapped = _bolt;
				_bolt = def;
				break;
			case ApexAttachmentSlot.Stock:
				swapped = _stock;
				_stock = def;
				break;
			case ApexAttachmentSlot.HopUp:
				swapped = _hopUp;
				_hopUp = def;
				_altFireMode = def.HopUp is ApexHopUpKind.Selectfire or ApexHopUpKind.DoubleTap;
				break;
		}

		RecalculateAttachmentStats();

		if ( WeaponModel is ApexViewModel avm )
			avm.SetAttachments( _optic, _barrel, _laser );

		return true;
	}

	/// <summary>Removes an equipped attachment from the specified slot (used by the Apex Loadout Menu).</summary>
	public ApexAttachmentDef RemoveAttachment( ApexAttachmentSlot slot )
	{
		CaptureBaseStats();
		ApexAttachmentDef removed = null;
		switch ( slot )
		{
			case ApexAttachmentSlot.Optic:
				removed = _optic;
				_optic = null;
				_altZoom = false;
				_altZoomFrac = 0f;
				_screensBuiltFor = null;
				break;
			case ApexAttachmentSlot.Barrel:
				removed = _barrel;
				_barrel = null;
				break;
			case ApexAttachmentSlot.Laser:
				removed = _laser;
				_laser = null;
				break;
			case ApexAttachmentSlot.Mag:
				removed = _mag;
				_mag = null;
				ClipMaxSize = _baseClipSize;
				Clip1 = Math.Min( _baseClipSize, Clip1 );
				break;
			case ApexAttachmentSlot.Bolt:
				removed = _bolt;
				_bolt = null;
				break;
			case ApexAttachmentSlot.Stock:
				removed = _stock;
				_stock = null;
				break;
			case ApexAttachmentSlot.HopUp:
				removed = _hopUp;
				_hopUp = null;
				_altFireMode = false;
				break;
		}
		if ( removed is not null )
		{
			RecalculateAttachmentStats();
			if ( WeaponModel is ApexViewModel avm )
				avm.SetAttachments( _optic, _barrel, _laser );
		}
		return removed;
	}

	private void SwapSheilaViewModel( string viewModelPath )
	{
		if ( string.IsNullOrEmpty( viewModelPath ) || WeaponModel is not ApexViewModel avm )
			return;
		avm.SetViewModelPath( viewModelPath );
		_screensBuiltFor = null;
		avm.SetAttachments( _optic, _barrel, _laser );
	}

	private float _zoom;
	private float _sprintFrac;
	private float _sprintView;
	private float _lookScale = 1f;
	private float _charge;
	private float _windup;
	private int _sheilaSpinStage;
	private bool IsSheila => string.Equals( ScriptName, "mp_weapon_sheila", StringComparison.OrdinalIgnoreCase );
	private bool IsCustomAbilityProjectile => ScriptName is "mp_weapon_charge_gauntlet_alt_mode" or "mp_ability_ammosteal" or "mp_weapon_mortar_ring" or "mp_weapon_throwingknife";
	private GameObject _whistlerLockTarget;
	private Vector3 _motherlodeTarget;
	private ApexLiveBeam _chargeRifleBeam;
	internal ApexMountedTurret MountedTurret { get; private set; }
	private bool _sheilaPlacing;
	private GameObject _sheilaPreviewGo;
	private SkinnedModelRenderer _sheilaPreviewRenderer;
	private int _sheilaSavedClipMax;

	internal void BindMountedTurret( ApexMountedTurret turret, int initialClip )
	{
		CancelSheilaPlacement();
		MountedTurret = turret;
		_sheilaSavedClipMax = ClipMaxSize;
		ClipMaxSize = ApexMountedTurret.MountedClipSize;
		Clip1 = Math.Clamp( initialClip, 0, ClipMaxSize );
		SwapSheilaViewModel( ApexMountedTurret.MountedViewModel );
	}

	internal void UnbindMountedTurret( int restoreClip )
	{
		MountedTurret = null;
		if ( _sheilaSavedClipMax > 0 )
			ClipMaxSize = _sheilaSavedClipMax;
		if ( restoreClip >= 0 )
			Clip1 = Math.Clamp( restoreClip, 0, ClipMaxSize );
		SwapSheilaViewModel( ApexMountedTurret.MobileViewModel );
	}

	private void CancelSheilaPlacement()
	{
		_sheilaPlacing = false;
		if ( _sheilaPreviewGo.IsValid() )
			_sheilaPreviewGo.Destroy();
		_sheilaPreviewGo = null;
		_sheilaPreviewRenderer = null;
	}

	private void UpdateSheilaPlacement()
	{
		if ( !IsSheila || MountedTurret.IsValid() || !LocalPlayer || IsReloading || IsDeploying )
		{
			if ( _sheilaPlacing ) CancelSheilaPlacement();
			return;
		}

		if ( Input.Pressed( "Spray" ) )
		{
			if ( _sheilaPlacing )
			{
				CancelSheilaPlacement();
				ApexMenuComponent.ShowGlobalToast( "SHEILA PLACEMENT CANCELLED" );
			}
			else
			{
				_sheilaPlacing = true;
				_zoom = 0f;
				_windup = 0f;
				StopChargeSound();
				ApexMenuComponent.ShowGlobalToast( "MOUNT SHEILA  //  [LMB] PLACE ON SURFACE OR TRIDENT  •  [RMB / T] CANCEL" );
			}
			return;
		}

		if ( !_sheilaPlacing )
			return;

		if ( Input.Pressed( "attack2" ) )
		{
			CancelSheilaPlacement();
			ApexMenuComponent.ShowGlobalToast( "SHEILA PLACEMENT CANCELLED" );
			return;
		}

		var placement = ApexMountedTurret.TryFindPlacement( Scene, Owner );
		if ( !_sheilaPreviewGo.IsValid() )
		{
			_sheilaPreviewGo = new GameObject( Scene, true, "r5_sheila_placement_preview" );
			_sheilaPreviewGo.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			_sheilaPreviewRenderer = _sheilaPreviewGo.AddComponent<SkinnedModelRenderer>();
			_sheilaPreviewRenderer.Model = Model.Load( $"mount://r5/{ApexMountedTurret.TurretPropModel}.vmdl" );
			_sheilaPreviewRenderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		}

		_sheilaPreviewGo.WorldPosition = placement.Position;
		_sheilaPreviewGo.WorldRotation = placement.Rotation;
		if ( _sheilaPreviewRenderer.IsValid() )
		{
			_sheilaPreviewRenderer.Tint = placement.Valid
				? new Color( 0.15f, 0.92f, 1.0f, 0.58f )
				: new Color( 1.0f, 0.22f, 0.22f, 0.52f );
		}

		if ( Input.Pressed( "attack1" ) )
		{
			if ( placement.Valid )
			{
				var placed = ApexMountedTurret.SpawnAt( Scene, placement, ApexMountedTurret.MountedClipSize );
				CancelSheilaPlacement();
				if ( placed is not null )
					ApexMenuComponent.ShowGlobalToast( $"SHEILA MOUNTED ON {placement.SurfaceLabel}  //  PRESS [E] TO OPERATE  •  [CTRL+E] PACK UP" );
			}
			else
			{
				ApexMilesPlayer.Play( "weapon_sheilaturret_dryfire", GameObject, world: false, volume: 0.7f );
				ApexMenuComponent.ShowGlobalToast( "CANNOT MOUNT SHEILA HERE — AIM AT A FLAT SURFACE, PROP, OR TRIDENT" );
			}
		}
	}
	private bool _wasCharging;
	private float _heat;
	private bool _overheated;
	private bool _wasGrounded = true;
	private float _fallSpeed;
	private bool _bowDrawing;
	private bool _bowLockPlayed;
	private bool _bowReleaseQueued;
	private float _bowReleaseCharge;
	private TimeSince _sinceBowRelease;
	private float _hitmarkerAlpha;
	private ViewModel _screensBuiltFor;
	private bool _preloadedAudio;

	// Spring recoil + jump/land view punch
	private Vector3 _kickOffset, _kickVel;
	private Vector3 _punchAngle, _punchVel;
	private float _sustainedHeat;
	private TimeSince _sinceFired;
	private Vector3 _swayPos;
	private Angles _swayAng;
	private Angles _lastEye;
	private float _walkPhase;

	internal float Aim => _zoom * _zoom * (3f - 2f * _zoom);
	internal float SinceLastShot => TimeSinceShoot;
	internal float ChargeFraction => Mechanic switch
	{
		ApexWeaponMechanic.HeatGauge => _heat,
		ApexWeaponMechanic.Windup => _windup,
		_ => _charge
	};

	private bool LocalPlayer => HasOwner && !NpcControlled && !Owner.IsProxy;

	private bool WantSprint()
	{
		if ( !LocalPlayer || IsReloading || _zoom > 0.15f || _sinceFired < 0.35f || _bowDrawing )
			return false;
		if ( !Owner.IsOnGround || Owner.IsDucking || !Input.Down( "run" ) )
			return false;
		var vel = Owner.Velocity.WithZ( 0 );
		return vel.Length > 140f && vel.Normal.Dot( Owner.EyeTransform.Forward.WithZ( 0 ).Normal ) > 0.45f;
	}

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_zoom = 0;
		_windup = 0;
		_sheilaSpinStage = 0;
		_wasCharging = false;
		_charge = 0;
		_bowDrawing = false;
		_bowLockPlayed = false;
		_bowReleaseQueued = false;
		_bowReleaseCharge = 0;
		StopChargeSound();
		_wasGrounded = Owner.IsValid() && Owner.IsOnGround;
		if ( HasOwner && !Owner.IsProxy )
			ApexPlayerSystems.EnsureForPlayer( Owner );
		_screensBuiltFor = null;
		CaptureBaseStats();
		// Gold Extended Mag (Lv. 4): auto-reloads after 5 seconds holstered!
		if ( _mag?.AutoReloadHolstered == true && !_holsteredAutoReloaded && _sinceHolstered >= 5.0f && Clip1 < PrimaryClipSize )
		{
			Clip1 = PrimaryClipSize;
			_holsteredAutoReloaded = true;
			ApexMilesPlayer.Play( "FiringRangeMu1_UI_Box_PickUp_End_1P", GameObject, world: false, volume: 0.5f );
		}
		if ( LocalPlayer )
			ApexPlayerSystems.EnsureForPlayer( Owner );
		if ( WeaponModel is ApexViewModel avm )
			avm.SetAttachments( _optic, _barrel, _laser );

		if ( !_preloadedAudio )
		{
			_preloadedAudio = true;
			ApexMilesPlayer.Preload( [FireSound1p, FireSound3p] );
			if ( ScriptName == "mp_weapon_bow" )
				ApexMilesPlayer.Preload( ["weapon_bow_fire_LV2_1p_ExtBase", "weapon_bow_fire_Lv1_1p_ExtBase", "weapon_bow2_fire_3p"] );
			else if ( ScriptName == "mp_weapon_charge_gauntlet_alt_mode" )
				ApexMilesPlayer.Preload( [
					"Sparrow_Ult_Bow_PullBack_1P", "weapon_bow_pullback_lock_1p",
					"Sparrow_Ult_Bow_Fire_1P_ExtBase", "Sparrow_Ult_Bow_Fire_3P",
					"Generic_Sparrow_Ult_Arrow_Impact_1p_vs_3p", "Sparrow_Ult_Arrow_AcquireTarget_1p", "Sparrow_Ult_Arrow_AttackZap_Friendly"
				] );
			else if ( ScriptName == "mp_ability_ammosteal" )
				ApexMilesPlayer.Preload( [
					"Ballistic_Tac_Fire_1p", "Ballistic_Tac_Fire_3p", "Ballistic_Tac_ADS_Idle_1p",
					"Ballistic_Tac_Projectile_3p", "Ballistic_Tac_AOE_Start_3P", "Ballistic_Tac_AOE_Electricity_3P", "Ballistic_Tac_AOE_End_3P"
				] );
			else if ( ScriptName == "mp_weapon_mortar_ring" )
				ApexMilesPlayer.Preload( [
					"Fuse_Ultimate_BreachMode_Mortar_Fire_1p", "Fuse_Ultimate_BreachMode_Mortar_Fire_3p",
					"Fuse_Ultimate_Breachmode_Firebomb_Explosion", "Fuse_Ultimate_BreachMode_Firebomb_Trails",
					"Firebomb_Mortar_Ring_Flame_Start", "Firebomb_Mortar_Ring_Flame_Burn"
				] );
			else if ( IsSheila )
				ApexMilesPlayer.Preload( [
					"weapon_sheilaturret_windup_1p", "weapon_sheilaturret_windup_3p",
					"weapon_sheilaturret_mobile_winddown_1p", "weapon_sheilaturret_winddown_3p",
					"weapon_sheilaturret_prefire_pt0", "weapon_sheilaturret_mobile_prefire_pt1",
					"weapon_sheilaturret_mobile_prefire_pt2", "weapon_sheilaturret_mobile_prefire_pt3",
					"weapon_sheilaturret_mobile_prefire_pt4", "weapon_sheilaturret_mobile_prefire_pt5",
					"weapon_sheilaturret_postfire_pt1",
					"weapon_sheilaturret_sightflipup", "weapon_sheilaturret_sightflipdown"
				] );
			if ( Script is { } script )
				ApexMilesPlayer.Preload( script.Values.Where( pair =>
					(pair.Key.Contains( "fire_sound" ) && (pair.Key.EndsWith( "_1p" ) || pair.Key.EndsWith( "_3p" )))
					|| pair.Key is "charge_sound_1p" or "charge_drain_sound_1p" or "charge_complete_sound_1p" )
					.Select( pair => pair.Value ) );
		}
		if ( IsSheila && LocalPlayer && !MountedTurret.IsValid() )
			ApexMenuComponent.ShowGlobalToast( "SHEILA  //  [RMB] SPIN UP  •  [SHIFT] ZOOM SIGHT  •  [T] MOUNT TO SURFACE" );
	}

	protected override void OnHolstered()
	{
		CancelSheilaPlacement();
		_zoom = 0;
		_sprintFrac = 0;
		_sprintView = 0;
		_windup = 0;
		_sheilaSpinStage = 0;
		_wasCharging = false;
		_charge = 0;
		_bowDrawing = false;
		_bowLockPlayed = false;
		_bowReleaseQueued = false;
		_bowReleaseCharge = 0;
		_lookScale = 1f;
		_sinceHolstered = 0;
		_holsteredAutoReloaded = false;
		StopFiringSound();
		StopChargeSound();
		DestroyChargeRifleBeam();
		(WeaponModel as ApexViewModel)?.CancelRechamber();
		base.OnHolstered();
	}

	protected override void OnDestroy()
	{
		StopFiringSound();
		StopChargeSound();
		DestroyChargeRifleBeam();
		CancelSheilaPlacement();
		base.OnDestroy();
	}

	private void DestroyChargeRifleBeam()
	{
		if ( _chargeRifleBeam.IsValid() )
			_chargeRifleBeam.GameObject.Destroy();
		_chargeRifleBeam = null;
	}

	private void UpdateChargeRiflePreFireBeam( bool charging )
	{
		if ( !charging || _windup <= 0.03f || !Owner.IsValid() || !Scene.IsValid() )
		{
			if ( _chargeRifleBeam.IsValid() )
				_chargeRifleBeam.SetVisible( false );
			return;
		}
		if ( !_chargeRifleBeam.IsValid() )
			_chargeRifleBeam = ApexEffects.CreateLiveBeam( Scene, "r5_charge_rifle_prefire", new Color( 1.0f, 0.50f, 0.10f ), new Color( 1.0f, 0.96f, 0.80f ), firstPerson: false );
		if ( !_chargeRifleBeam.IsValid() ) return;

		var eye = Owner.EyePosition;
		var fwd = Owner.EyeTransform.Forward;
		var tr = Scene.Trace.Ray( eye, eye + fwd * 24000f )
			.IgnoreGameObjectHierarchy( Owner.GameObject.Root )
			.WithoutTags( "trigger" )
			.Run();
		var muzzle = LocalPlayer && WeaponModel is ViewModel vm && vm.Renderer.IsValid()
			? (vm.Renderer.GetAttachment( "muzzle_flash" )?.Position ?? eye + fwd * 28f + Owner.EyeTransform.Right * 4f - Vector3.Up * 3f)
			: eye + fwd * 28f;
		var endPos = tr.Hit ? tr.HitPosition : tr.EndPosition;
		var wOuter = MathX.Lerp( 1.2f, 5.2f, _windup );
		var wCore = MathX.Lerp( 0.4f, 1.8f, _windup );
		_chargeRifleBeam.SetEndpoints( muzzle, endPos, wOuter, wCore, MathX.Lerp( 0.45f, 1.0f, _windup ) );
	}

	public override bool CanSecondaryAttack() => false;

	protected override bool WantsPrimaryAttack()
	{
		if ( !LocalPlayer || _overheated || IsReloading || IsDeploying )
			return false;

		if ( Mechanic == ApexWeaponMechanic.BowDraw )
			return _bowReleaseQueued;

		if ( IsSheila )
			return !_sheilaPlacing && Input.Down( "attack2" ) && Input.Down( "attack1" ) && Aim >= 0.85f && _windup >= 1f;

		if ( Mechanic == ApexWeaponMechanic.Windup && !HasTurbocharger )
			return Input.Down( "attack1" ) && _windup >= 1f;

		return base.WantsPrimaryAttack();
	}

	public override bool CanPrimaryAttack()
	{
		if ( _overheated ) return false;

		if ( IsSheila )
			return !_sheilaPlacing && Input.Down( "attack2" ) && Aim >= 0.85f && _windup >= 1f && base.CanPrimaryAttack();

		if ( Mechanic == ApexWeaponMechanic.Windup && !HasTurbocharger )
			return _windup >= 1f && base.CanPrimaryAttack();

		if ( Mechanic == ApexWeaponMechanic.BowDraw )
			return _bowReleaseQueued && base.CanPrimaryAttack();

		return base.CanPrimaryAttack();
	}

	public override bool CanReload()
	{
		if ( Mechanic == ApexWeaponMechanic.HeatGauge && !_overheated )
			return false;
		if ( Mechanic == ApexWeaponMechanic.BowDraw && (_bowDrawing || _bowReleaseQueued) )
			return false;
		return base.CanReload();
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();

		var inspect = _inspectPressed;
		_inspectPressed = false;
		if ( _loopActive && (Time.Now > _loopStopAt || !IsActive || IsReloading) ) StopFiringSound();
		if ( _hitmarkerAlpha > 0f )
			_hitmarkerAlpha = Math.Max( 0f, _hitmarkerAlpha - Time.Delta * 4.5f );

		if ( !IsActive || !LocalPlayer )
			return;

		ReloadTime = Clip1 == 0 && EmptyReloadTime > 0 ? EmptyReloadTime : PartialReloadTime;
		if ( IsReloading ) _zoom = 0;

		// Mounted Sheila Emplacement has unlimited reloadable 150-round mags (just like Apex Legends!)
		if ( IsSheila && MountedTurret.IsValid() && Inventory.IsValid() && Ammo1 < PrimaryClipSize )
			Inventory.GiveAmmo( PrimaryAmmoType, PrimaryClipSize );

		// Mobile Sheila interactive surface/prop/Trident mounting mode (T to toggle hologram, LMB to mount!)
		if ( IsSheila )
			UpdateSheilaPlacement();

		var dt = Math.Min( Time.Delta, 0.05f );
		var sprinting = WantSprint();
		var wantAds = EffectiveZoomFov > 0f && Input.Down( "attack2" ) && !IsReloading && !sprinting && !_sheilaPlacing;
		var hasAltZoom = (_optic is { AltZoomFov: > 0f }) || (_optic is null && BuiltInAltZoomFov > 0f);
		if ( wantAds && hasAltZoom && Input.Pressed( "run" ) )
		{
			_altZoom = !_altZoom;
			var flipSnd = IsSheila
				? (_altZoom ? "weapon_sheilaturret_sightflipup" : "weapon_sheilaturret_sightflipdown")
				: "UI_InGame_Inventory_Select";
			ApexMilesPlayer.Play( flipSnd, GameObject, world: false, volume: IsSheila ? 0.85f : 0.45f );
		}

		// Fire mode toggle on T (Spray action) — never Alt/walk so players never accidentally get stuck in single-fire!
		if ( SupportsFireModeToggle && Input.Pressed( "Spray" ) )
		{
			ToggleFireMode();
			ApexMenuComponent.ShowGlobalToast( $"{DisplayName.ToUpperInvariant()}  //  FIRE MODE: {FireModeLabel}" );
		}

		// Smooth ADS fraction & smooth variable-optic zoom toggle lerp
		var adsRate = wantAds ? 1f / Math.Max( 0.05f, AdsTimeIn ) : 1f / Math.Max( 0.05f, AdsTimeOut );
		_zoom = Math.Clamp( _zoom + (wantAds ? dt : -dt) * adsRate, 0f, 1f );
		var opticMod = _optic is not null ? Script?.Mod( _optic ) : null;
		var toggleLerp = opticMod?.Number( "zoom_toggle_lerp_time", Script?.Number( "zoom_toggle_lerp_time", 0.25f ) ?? 0.25f )
			?? Script?.Number( "zoom_toggle_lerp_time", 0.25f ) ?? 0.25f;
		var toggleTarget = _altZoom && hasAltZoom && (!IsSheila || wantAds) ? 1f : 0f;
		var toggleStep = dt / Math.Max( 0.05f, toggleLerp );
		_altZoomFrac = _altZoomFrac < toggleTarget
			? Math.Min( toggleTarget, _altZoomFrac + toggleStep )
			: Math.Max( toggleTarget, _altZoomFrac - toggleStep );

		// Smooth Sprint fraction & camera drop
		_sprintFrac = Math.Clamp( _sprintFrac + (sprinting ? dt * 6f : -dt * 8f), 0f, 1f );
		_sprintView = Math.Clamp( _sprintView + (sprinting ? dt / 0.55f : -dt / 0.15f), 0f, 1f );

		// Update weapon-specific mechanics
		UpdateMechanics( dt, wantAds );

		// Special targeting previews for Ballistic Whistler (smart lock-on) and Fuse Motherlode (ground fire ring)
		if ( ScriptName == "mp_ability_ammosteal" )
			UpdateWhistlerLockOn();
		else if ( ScriptName == "mp_weapon_mortar_ring" )
			UpdateMotherlodePreview();

		// Update dynamic spread (tightens sharply in ADS, choke, crouch, or with Laser Sight)
		var chokeTighten = Mechanic == ApexWeaponMechanic.AdsChoke ? MathX.Lerp( 1f, 0.25f, _charge ) : 1f;
		var bowTighten = Mechanic == ApexWeaponMechanic.BowDraw ? MathX.Lerp( 1.5f, 0.05f, _charge ) : 1f;
		var curSpread = HipSpread * HipSpreadMultiplier * MathX.Lerp( 1f, AdsSpreadScale, Aim ) * chokeTighten * bowTighten;
		if ( Owner.IsDucking ) curSpread *= 0.80f;
		if ( !Owner.IsOnGround ) curSpread *= 1.8f;
		Ballistics = Ballistics with { SpreadBase = new Vector2( curSpread, curSpread ) };

		// Update spring recoil & jump/land punch
		UpdateSprings( dt );
		UpdateJumpLand();
		UpdateSway( dt, sprinting );

		// Drive ApexViewModel pose parameters, sprint, gestures, inspect, and 3D RUI screens
		if ( WeaponModel is ApexViewModel view )
		{
			view.AdsFraction = Aim;
			view.ZoomToggleFraction = SmoothAltZoom;
			view.SprintFraction = _sprintFrac;
			view.Sprinting = sprinting;
			view.CrouchFraction = Owner.IsDucking ? 1f : 0f;
			view.ChargeFraction = ChargeFraction;
			view.IsCharging = (Mechanic == ApexWeaponMechanic.BowDraw && (_bowDrawing || _bowReleaseQueued))
				|| (Mechanic == ApexWeaponMechanic.Windup && !HasTurbocharger && _wasCharging && _windup > 0.02f && _windup < 0.99f);

			var vel = Owner.Velocity;
			var speed = vel.WithZ( 0 ).Length;
			view.MoveSpeed = Math.Clamp( speed / 260f, 0f, 1.5f );
			var fwd = Owner.EyeTransform.Forward.WithZ( 0 ).Normal;
			var right = Owner.EyeTransform.Right.WithZ( 0 ).Normal;
			view.LocalVelocity = new Vector3(
				Math.Clamp( Vector3.Dot( vel, fwd ) / 260f, -1f, 1f ),
				Math.Clamp( Vector3.Dot( vel, right ) / 260f, -1f, 1f ),
				Math.Clamp( vel.z / 300f, -1f, 1f ) );
			view.AimPitch = Math.Clamp( Owner.EyeAngles.pitch / 90f, -1f, 1f );

			// Ensure weapon attachment bodygroups stay synced whenever the viewmodel finishes loading.
			view.EnsureBodyGroupsApplied();

			// Weighted random inspect animation on F (flashlight) when idle
			if ( inspect && !IsReloading && _zoom < 0.1f && !sprinting )
				view.PlayInspect( Owner.IsDucking, sprinting );

			// Build 3D RUI ammo counter & active equipped optic reticle once the viewmodel's model loads
			if ( _screensBuiltFor != view && ApexGunScreen.Build( view, this, ApexEffects.ScreenAccent( AmmoTheme ), _optic ) )
				_screensBuiltFor = view;
		}
	}

	private void UpdateMechanics( float dt, bool wantAds )
	{
		if ( _sustainedHeat > 0f && _sinceFired > Math.Max( PrimaryDelay * 1.4f, 0.14f ) )
			_sustainedHeat = Math.Max( 0f, _sustainedHeat - dt * 2.8f );

		switch ( Mechanic )
		{
			case ApexWeaponMechanic.Windup:
			{
				if ( IsSheila )
				{
					// Sheila Mobile Minigun: MUST hold ADS to spin up barrels (1.25s) before firing; cannot shoot from hipfire!
					var spinUpSec = Math.Max( 0.50f, AdsTimeIn );
					var spinDownSec = Math.Max( 0.40f, AdsTimeOut );
					var spinning = wantAds && Clip1 > 0 && !IsReloading && !IsDeploying;
					if ( spinning )
					{
						if ( !_wasCharging )
						{
							_wasCharging = true;
							_sheilaSpinStage = 0;
							StartChargeSound( LocalPlayer ? "weapon_sheilaturret_windup_1p" : "weapon_sheilaturret_windup_3p" );
							ApexMilesPlayer.Play( "weapon_sheilaturret_prefire_pt0", GameObject, !LocalPlayer, volume: 0.85f );
						}
						_windup = Math.Min( 1f, _windup + dt / spinUpSec );
						if ( _sheilaSpinStage < 1 && _windup >= 0.02f ) { _sheilaSpinStage = 1; ApexMilesPlayer.Play( "weapon_sheilaturret_mobile_prefire_pt1", GameObject, !LocalPlayer, volume: 0.85f ); }
						if ( _sheilaSpinStage < 2 && _windup >= 0.28f ) { _sheilaSpinStage = 2; ApexMilesPlayer.Play( "weapon_sheilaturret_mobile_prefire_pt2", GameObject, !LocalPlayer, volume: 0.85f ); }
						if ( _sheilaSpinStage < 3 && _windup >= 0.46f ) { _sheilaSpinStage = 3; ApexMilesPlayer.Play( "weapon_sheilaturret_mobile_prefire_pt3", GameObject, !LocalPlayer, volume: 0.85f ); }
						if ( _sheilaSpinStage < 4 && _windup >= 0.70f ) { _sheilaSpinStage = 4; ApexMilesPlayer.Play( "weapon_sheilaturret_mobile_prefire_pt4", GameObject, !LocalPlayer, volume: 0.85f ); }
						if ( _sheilaSpinStage < 5 && _windup >= 0.80f ) { _sheilaSpinStage = 5; ApexMilesPlayer.Play( "weapon_sheilaturret_mobile_prefire_pt5", GameObject, !LocalPlayer, volume: 0.85f ); }
					}
					else
					{
						if ( _wasCharging || (_windup > 0.12f && _sheilaSpinStage > 0) )
						{
							_wasCharging = false;
							StopChargeSound();
							if ( _windup > 0.12f )
							{
								ApexMilesPlayer.Play( LocalPlayer ? "weapon_sheilaturret_mobile_winddown_1p" : "weapon_sheilaturret_winddown_3p", GameObject, !LocalPlayer, volume: 0.90f );
								ApexMilesPlayer.Play( "weapon_sheilaturret_postfire_pt1", GameObject, !LocalPlayer, volume: 0.75f );
							}
							_sheilaSpinStage = 0;
						}
						_windup = Math.Max( 0f, _windup - dt / spinDownSec );
					}
					break;
				}
				if ( HasTurbocharger )
				{
					_windup = 1f;
					if ( _wasCharging ) { _wasCharging = false; StopChargeSound(); }
					break;
				}
				var windupSec = Math.Max( 0.15f, ChargeDuration );
				var decaySec = Script?.Number( "charge_cooldown_time", 0.5f ) ?? 0.5f;
				if ( decaySec < 0.15f ) decaySec = 0.5f;
				var isChargeRifle = ScriptName == "mp_weapon_defender";
				var canCharge = Input.Down( "attack1" ) && Clip1 > 0 && !IsReloading && !IsDeploying
					&& (!isChargeRifle || NextPrimaryFire <= 0);
				if ( canCharge )
				{
					if ( !_wasCharging && _windup < 1f )
					{
						_wasCharging = true;
						var snd = Script?.Text( "charge_sound_1p" );
						if ( !string.IsNullOrEmpty( snd ) )
							StartChargeSound( snd );
					}
					_windup = Math.Min( 1f, _windup + dt / windupSec );
					if ( _windup >= 1f )
						StopChargeSound();
				}
				else
				{
					if ( _wasCharging )
					{
						_wasCharging = false;
						StopChargeSound();
						if ( _windup > 0.08f && _windup < 0.99f )
						{
							var drainSnd = Script?.Text( "charge_drain_sound_1p" );
							if ( !string.IsNullOrEmpty( drainSnd ) )
								ApexMilesPlayer.Play( drainSnd, GameObject, !LocalPlayer, volume: 0.75f );
						}
					}
					_windup = Math.Max( 0f, _windup - dt / decaySec );
				}
				if ( isChargeRifle )
					UpdateChargeRiflePreFireBeam( canCharge && _windup > 0.03f );
				break;
			}

			case ApexWeaponMechanic.BowDraw:
			{
				if ( _bowReleaseQueued && _sinceBowRelease > 0.25f )
					_bowReleaseQueued = false;

				if ( IsReloading || IsDeploying || Clip1 <= 0 )
				{
					if ( _bowDrawing ) StopChargeSound();
					_bowDrawing = false;
					_bowLockPlayed = false;
					_bowReleaseQueued = false;
					_charge = 0f;
					break;
				}

				// Pressing reload while drawing cancels the bow draw cleanly without firing (authentic Apex behavior).
				if ( _bowDrawing && Input.Pressed( "reload" ) )
				{
					StopChargeSound();
					_bowDrawing = false;
					_bowLockPlayed = false;
					_bowReleaseQueued = false;
					_charge = 0f;
					break;
				}

				var drawSec = Math.Max( 0.20f, ChargeDuration );
				var holding = Input.Down( "attack1" );
				var pressed = Input.Pressed( "attack1" );

				if ( (holding || pressed) && !_bowReleaseQueued && NextPrimaryFire <= 0 )
				{
					if ( !_bowDrawing )
					{
						_bowDrawing = true;
						_bowLockPlayed = false;
						_charge = 0f;
						var drawSnd = ScriptName == "mp_weapon_charge_gauntlet_alt_mode"
							? "Sparrow_Ult_Bow_PullBack_1P"
							: (Script?.Text( "charge_sound_1p" ) ?? "weapon_bow_pullback_1p");
						StartChargeSound( drawSnd );
					}
					_charge = Math.Min( 1f, _charge + dt / drawSec );
					if ( _charge >= 1f && !_bowLockPlayed )
					{
						_bowLockPlayed = true;
						StopChargeSound();
						var lockSnd = Script?.Text( "charge_complete_sound_1p" ) ?? "weapon_bow_pullback_lock_1p";
						ApexMilesPlayer.Play( lockSnd, GameObject, !LocalPlayer, volume: 0.75f );
					}
				}
				else if ( _bowDrawing && !holding )
				{
					StopChargeSound();
					_bowReleaseCharge = _charge;
					_bowDrawing = false;
					_bowLockPlayed = false;
					_bowReleaseQueued = true;
					_sinceBowRelease = 0;
				}
				break;
			}

			case ApexWeaponMechanic.RampFireRate:
				var rampSec = Math.Max( 0.4f, RampSpeedupTime );
				if ( _sinceFired < 0.30f )
					_charge = Math.Min( 1f, _charge + dt / (HasTurbocharger ? rampSec * 0.45f : rampSec) );
				else
					_charge = Math.Max( 0f, _charge - dt * 1.4f );
				var startCycle = RampStartCycle > BaseCycleTime ? RampStartCycle : 0.20f;
				PrimaryDelay = MathX.Lerp( HasTurbocharger ? MathX.Lerp( startCycle, BaseCycleTime, 0.45f ) : startCycle, BaseCycleTime, _charge );
				break;

			case ApexWeaponMechanic.HeatGauge:
				if ( _sinceFired > 0.35f )
				{
					_heat = Math.Max( 0f, _heat - dt * (_overheated ? 0.42f : 0.60f) );
					if ( _overheated && _heat <= 0.01f )
						_overheated = false;
				}
				// L-STAR refills directly while cooling down unless overheated
				if ( !_overheated && Clip1 < PrimaryClipSize && _sinceFired > 0.35f )
					Clip1 = PrimaryClipSize;
				break;

			case ApexWeaponMechanic.AdsChoke:
				if ( wantAds && _zoom > 0.7f )
					_charge = Math.Min( 1f, _charge + dt / 1.15f );
				else
					_charge = Math.Max( 0f, _charge - dt * 2.5f );
				break;

			case ApexWeaponMechanic.AdsCharge:
				if ( wantAds && _zoom > 0.75f )
					_charge = Math.Min( 1f, _charge + dt / Math.Max( 0.25f, ChargeDuration + 0.25f ) );
				else
					_charge = Math.Max( 0f, _charge - dt * 3.0f );
				break;

			case ApexWeaponMechanic.BurstRamp:
				if ( _sinceFired > 1.6f )
					_charge = Math.Max( 0f, _charge - dt * 0.45f );
				var baseGap = BaseBurstDelay > 0.05f ? BaseBurstDelay : 0.21f;
				var burstDelay = MathX.Lerp( baseGap, baseGap * 0.48f, _charge );
				if ( Burst is { Rounds: > 1 } b )
					Burst = b with { Cycle = (b.Rounds - 1) * BaseCycleTime + burstDelay };
				break;
		}
	}

	private void UpdateJumpLand()
	{
		if ( !Owner.IsValid() ) return;
		var grounded = Owner.IsOnGround;
		if ( !grounded )
			_fallSpeed = Math.Max( _fallSpeed, -Owner.Velocity.z );

		if ( _wasGrounded && !grounded && Owner.Velocity.z > 55f )
		{
			var punch = new Vector3( 2.0f + RandHalf(), RandHalf(), 0.8f + RandHalf() * 0.5f );
			_punchVel += punch * 20f;
			_kickVel += punch * 4f;
			(WeaponModel as ApexViewModel)?.PlayJump();
		}
		else if ( !_wasGrounded && grounded && _fallSpeed > 80f )
		{
			var scale = Math.Clamp( _fallSpeed / 360f, 0.3f, 3.2f );
			var punch = scale * new Vector3( 2.2f + 0.6f * RandHalf(), 0f, RandHalf() );
			_punchVel += punch * 20f;
			_kickVel += punch * 4f;
			(WeaponModel as ApexViewModel)?.PlayLand( _fallSpeed );
			_fallSpeed = 0f;
		}
		_wasGrounded = grounded;

		static float RandHalf() => Random.Shared.Float( -0.5f, 0.5f );
	}

	private void UpdateSprings( float dt )
	{
		// Recoil spring
		var k = Vector3.Lerp( new Vector3( 115, 90, 200 ), new Vector3( 170, 160, 260 ), Aim );
		var d = Vector3.Lerp( new Vector3( 13, 10, 18 ), new Vector3( 22, 22, 24 ), Aim );
		_kickVel += (-k * _kickOffset - d * _kickVel) * dt;
		_kickOffset += _kickVel * dt;
		if ( _kickOffset.LengthSquared < 1e-6f && _kickVel.LengthSquared < 1e-6f )
			_kickOffset = _kickVel = default;

		// Jump/land punch spring
		_punchAngle += _punchVel * dt;
		_punchVel *= MathF.Exp( -9f * dt );
		_punchVel -= 65f * _punchAngle * dt;
		if ( _punchAngle.LengthSquared < 1e-5f && _punchVel.LengthSquared < 1e-5f )
			_punchAngle = _punchVel = default;
	}

	private void UpdateSway( float dt, bool sprinting )
	{
		if ( !Owner.IsValid() ) return;
		var eye = Owner.EyeAngles;
		var dYaw = MathX.DeltaDegrees( _lastEye.yaw, eye.yaw );
		var dPitch = MathX.DeltaDegrees( _lastEye.pitch, eye.pitch );
		_lastEye = eye;

		// Damp walking bob & turn sway by 96% when aiming down sights so optics stay rock-steady while strafing/walking!
		var adsScale = MathX.Lerp( 1f, 0.04f, Aim );
		var speed = Owner.Velocity.WithZ( 0 ).Length;
		var moveFrac = Owner.IsOnGround ? Math.Clamp( speed / 260f, 0f, 1.35f ) : 0f;
		_walkPhase += dt * (sprinting ? 10.5f : 7.2f) * Math.Max( 0.2f, moveFrac );

		var bobY = MathF.Sin( _walkPhase ) * 0.22f * moveFrac * adsScale;
		var bobZ = MathF.Abs( MathF.Cos( _walkPhase ) ) * -0.18f * moveFrac * adsScale;
		var strafe = Vector3.Dot( Owner.Velocity, Owner.EyeTransform.Right ) / 260f;

		var targetPos = new Vector3(
			-Math.Clamp( MathF.Abs( _kickOffset.x ) * 0.10f, 0f, 1.2f ),
			bobY - strafe * 0.25f * adsScale,
			bobZ );
		var targetAng = new Angles(
			Math.Clamp( dPitch * 0.12f, -2.5f, 2.5f ) * adsScale,
			Math.Clamp( -dYaw * 0.14f, -3.2f, 3.2f ) * adsScale,
			Math.Clamp( -strafe * 1.6f - dYaw * 0.10f, -3.2f, 3.2f ) * adsScale );

		_swayPos = Vector3.Lerp( _swayPos, targetPos, Math.Clamp( dt * 14f, 0f, 1f ) );
		_swayAng = Angles.Lerp( _swayAng, targetAng, Math.Clamp( dt * 14f, 0f, 1f ) );
	}

	/// <summary>Disable HL2's heavy side-to-side ViewModelMotion bob so Apex uses its own ADS-damped sway &amp; optic alignment.</summary>
	internal override ViewModelMotion.Settings MotionSettings => base.MotionSettings with { BobCycle = 0, SwayDelay = 0 };

	private static string FallbackOpticCenterAttachment( ApexAttachmentDef optic ) => optic?.Id switch
	{
		"optic_1x_hcog" => "ADS_CENTER_SIGHT_HCOG_OG",
		"optic_2x_hcog" => "ADS_CENTER_SIGHT_HCOG",
		"optic_1x_holo" => "ADS_CENTER_SIGHT_HOLO",
		"optic_1x2x_holo" => "ADS_CENTER_SIGHT_HOLOMAG",
		"optic_1x_threat" => "ADS_CENTER_SIGHT_CRO",
		"optic_3x_hcog" => "ADS_CENTER_SIGHT_ACGS",
		"optic_2x4x_aog" => "ADS_CENTER_SIGHT_AOG",
		_ => null
	};

	private bool IsSniperOptic => _optic?.Reticle is ApexOpticReticle.Sniper6x or ApexOpticReticle.Sniper4x8x or ApexOpticReticle.DigiSniper4x10x
		|| (Script?.Number( "bodygroup_ads_scope_set", 0f ) ?? 0f) > 0f
		|| string.Equals( ScriptName, "mp_weapon_sniper", StringComparison.OrdinalIgnoreCase )
		|| string.Equals( ScriptName, "mp_ability_sniper_ult", StringComparison.OrdinalIgnoreCase );

	private float AdsFovBlend()
	{
		if ( _zoom <= 0f ) return 0f;
		var opticMod = _optic is not null ? Script?.Mod( _optic ) : null;
		var start = opticMod?.Number( "ads_fov_zoomfrac_start", Script?.Number( "ads_fov_zoomfrac_start", 0f ) ?? 0f )
			?? Script?.Number( "ads_fov_zoomfrac_start", 0f ) ?? 0f;
		var end = opticMod?.Number( "ads_fov_zoomfrac_end", Script?.Number( "ads_fov_zoomfrac_end", 1f ) ?? 1f )
			?? Script?.Number( "ads_fov_zoomfrac_end", 1f ) ?? 1f;
		var span = end - start;
		var t = span > 0.001f ? Math.Clamp( (_zoom - start) / span, 0f, 1f ) : (_zoom >= start ? 1f : 0f);
		return t * t * (3f - 2f * t);
	}

	private float AdsOffsetBlend()
	{
		if ( _zoom <= 0f ) return 0f;
		var opticMod = _optic is not null ? Script?.Mod( _optic ) : null;
		var start = opticMod?.Number( "viewmodel_offset_zoom_frac_start", Script?.Number( "viewmodel_offset_zoom_frac_start", 0f ) ?? 0f )
			?? Script?.Number( "viewmodel_offset_zoom_frac_start", 0f ) ?? 0f;
		var end = opticMod?.Number( "viewmodel_offset_zoom_frac_end", Script?.Number( "viewmodel_offset_zoom_frac_end", 1f ) ?? 1f )
			?? Script?.Number( "viewmodel_offset_zoom_frac_end", 1f ) ?? 1f;
		var span = end - start;
		var t = span > 0.001f ? Math.Clamp( (_zoom - start) / span, 0f, 1f ) : (_zoom >= start ? 1f : 0f);
		return t * t * (3f - 2f * t);
	}

	internal override float ViewModelFovOffset
	{
		get
		{
			if ( !LocalPlayer || _zoom <= 0.001f )
				return 0f;
			var hipVmFov = (WeaponModel as ViewModel)?.FieldOfView ?? DefaultVmFov;
			// Sniper 3D ads_scopes housing is authored for Respawn's 70-deg (4:3) viewmodel lens
			// so the circular lens fills the vertical viewport and reveals both glowing blue side LEDs & range dial.
			if ( IsSniperOptic )
				return (hipVmFov - DefaultFov) * AdsFovBlend();

			var opticMod = _optic is not null ? Script?.Mod( _optic ) : null;
			var explicitVmFov = opticMod?.Number( "zoom_fov_viewmodel", 0f ) ?? 0f;
			if ( explicitVmFov <= 0f )
				explicitVmFov = Script?.Number( "zoom_fov_viewmodel", 0f ) ?? 0f;

			float targetVmFov;
			if ( explicitVmFov > 1f )
			{
				// Optics like 1x Holo (20), 1x-2x Holo (35), 3x Ranger (14), 2x-4x AOG (13.5) author an exact ADS viewmodel FOV.
				targetVmFov = explicitVmFov;
			}
			else
			{
				// Iron sights, 1x HCOG Classic, 2x Bruiser, 1x Digital Threat scale the 55-deg viewmodel lens by zoom_fov / 70.
				var activeZoomFov = EffectiveZoomFov > 0f ? EffectiveZoomFov : DefaultFov;
				targetVmFov = Math.Clamp( activeZoomFov * (hipVmFov / DefaultFov), 12f, hipVmFov );
			}

			var t = AdsFovBlend();
			return (hipVmFov - targetVmFov) * t;
		}
	}

	internal override Vector3 ViewOffset( Vector3 offset )
	{
		if ( !LocalPlayer || WeaponModel?.Renderer is not { IsValid: true, Model: { IsError: false } } renderer )
			return offset;

		var ads = Aim;
		var opticMod = _optic is not null ? Script?.Mod( _optic ) : null;

		// Apply authored hipfire viewmodel_offset_hip (Respawn right, forward, up -> Source forward, left, up) when unzoomed.
		var hipVec = opticMod?.Vector( "viewmodel_offset_hip" ) ?? Script?.Vector( "viewmodel_offset_hip" );
		if ( hipVec is { } hv && ads < 0.999f )
		{
			var hipShift = new Vector3( Math.Clamp( hv.y, -4f, 4f ), Math.Clamp( -hv.x, -4f, 4f ), Math.Clamp( hv.z, -4f, 4f ) );
			offset += hipShift * (1f - ads);
		}

		if ( ads <= 0.001f )
			return offset;

		// Exact 1:1 Apex Legends optic alignment via authored ADS_CENTER_SIGHT_* attachments & viewmodel_offset_ads.
		// Applied inside ViewOffset (NOT ViewModelOffset) so ViewModel.ApplyLens scales (dy, dz) by the exact same
		// lens stretch factor as the viewmodel mesh, keeping every optic dead-center at EVERY zoom FOV (1x–4x+).
		var opticAtt = opticMod?.Text( "viewmodel_ads_centerpoint_attachment" ) ?? FallbackOpticCenterAttachment( _optic );
		var ironAtt = Script?.Text( "viewmodel_ads_centerpoint_attachment" );
		var byCenterpoint = opticMod is not null && opticMod.Number( "viewmodel_offset_ads_by_centerpoint", 0f ) > 0.5f;
		var offBlend = AdsOffsetBlend();

		if ( _optic is not null && !IsSniperOptic && !string.IsNullOrEmpty( opticAtt )
			&& renderer.GetAttachment( opticAtt, false ) is { } opticLocal )
		{
			var modOffset = opticMod?.Vector( "viewmodel_offset_ads" );
			var baseOffset = Script?.Vector( "viewmodel_offset_ads" );
			Vector3 shift;

			if ( !string.IsNullOrEmpty( ironAtt ) && renderer.GetAttachment( ironAtt, false ) is { } ironLocal )
			{
				// Both ironLocal and opticLocal ride the same receiver bone; at full ADS ironLocal sits at (x, 0, 0).
				// Shifting by (ironLocal - opticLocal) locks the optic centerpoint onto the camera ray without transition overshoot.
				var dx = 0f;
				if ( byCenterpoint && modOffset is { y: > 4f } mo )
				{
					// Respawn viewmodel_offset_ads is (right, forward, up); place optic at exact authored eye-relief (10..27.5u).
					var curFwd = opticLocal.Position.x;
					if ( curFwd > 2f && curFwd < 50f )
						dx = Math.Clamp( Math.Clamp( mo.y, 6f, 34f ) - curFwd, -14f, 20f );
				}
				else if ( baseOffset is { } bo )
				{
					dx = Math.Clamp( bo.y, -6f, 6f );
				}

				var dy = ironLocal.Position.y - opticLocal.Position.y;
				var dz = ironLocal.Position.z - opticLocal.Position.z;
				if ( byCenterpoint && modOffset is { } mo2 )
				{
					dy -= Math.Clamp( mo2.x, -1.5f, 1.5f );
					dz += Math.Clamp( mo2.z, -1.5f, 1.5f );
				}
				shift = new Vector3( dx, Math.Clamp( dy, -6f, 6f ), Math.Clamp( dz, -6f, 6f ) );
			}
			else
			{
				// Gun without a separate iron sight attachment: center opticLocal directly as ADS settles.
				var mo = modOffset ?? new Vector3( 0, 14, 0 );
				var op = opticLocal.Position;
				shift = op.Length < 50f
					? new Vector3(
						Math.Clamp( Math.Clamp( mo.y, 6f, 34f ) - op.x, -14f, 20f ),
						Math.Clamp( -Math.Clamp( mo.x, -1.5f, 1.5f ) - op.y, -6f, 6f ) * offBlend,
						Math.Clamp( Math.Clamp( mo.z, -1.5f, 1.5f ) - op.z, -6f, 6f ) * offBlend )
					: Vector3.Zero;
			}
			return offset + shift * offBlend;
		}

		var adsVec = opticMod?.Vector( "viewmodel_offset_ads" ) ?? Script?.Vector( "viewmodel_offset_ads" );
		if ( adsVec is { } ironOff )
		{
			// Respawn (right, forward, up) -> Source (forward, left, up)
			var shift = new Vector3( Math.Clamp( ironOff.y, -6f, 6f ), Math.Clamp( -ironOff.x, -3f, 3f ), Math.Clamp( ironOff.z, -3f, 3f ) );
			return offset + shift * offBlend;
		}

		return offset;
	}

	internal override global::Transform ViewModelOffset( ViewModel model )
	{
		if ( !LocalPlayer || model?.Renderer is not { IsValid: true, Model: { IsError: false } } )
			return global::Transform.Zero;

		return new global::Transform( _swayPos, Rotation.Identity );
	}

	private void UpdateWhistlerLockOn()
	{
		if ( !LocalPlayer || Scene is null ) { _whistlerLockTarget = null; return; }
		var eye = Owner.EyePosition;
		var fwd = Owner.EyeTransform.Forward;
		GameObject best = null;
		var bestScore = 0.960f; // ~16 degree smart-lock cone

		foreach ( var npc in Scene.GetAllComponents<Sandbox.Npcs.BaseNpc>() )
		{
			if ( !npc.IsValid() || npc.GameObject.Root == Owner.GameObject.Root ) continue;
			var pt = ApexWhistlerBullet.TargetAimPoint( npc.GameObject );
			var to = pt - eye;
			var dist = to.Length;
			if ( dist < 24f || dist > 1500f ) continue;
			var dot = Vector3.Dot( fwd, to / dist );
			if ( dot <= bestScore ) continue;
			var los = Scene.Trace.Ray( eye, pt ).IgnoreGameObjectHierarchy( Owner.GameObject.Root ).IgnoreGameObjectHierarchy( npc.GameObject.Root ).WithoutTags( "trigger" ).Run();
			if ( los.Hit && los.Fraction < 0.92f ) continue;
			bestScore = dot;
			best = npc.GameObject;
		}

		if ( best != _whistlerLockTarget && best.IsValid() )
			ApexMilesPlayer.Play( "Ballistic_Tac_ADS_Idle_1p", GameObject, world: false, volume: 0.45f );
		_whistlerLockTarget = best;

		if ( _whistlerLockTarget.IsValid() )
		{
			var pt = ApexWhistlerBullet.TargetAimPoint( _whistlerLockTarget );
			var r = Owner.EyeTransform.Right * 14f;
			var u = Vector3.Up * 14f;
			var col = new Color( 1.0f, 0.42f, 0.10f, 0.95f );
			DebugOverlay.Line( pt + u, pt + r, col, 0.03f );
			DebugOverlay.Line( pt + r, pt - u, col, 0.03f );
			DebugOverlay.Line( pt - u, pt - r, col, 0.03f );
			DebugOverlay.Line( pt - r, pt + u, col, 0.03f );
		}
	}

	private void UpdateMotherlodePreview()
	{
		if ( !LocalPlayer || Scene is null ) return;
		_motherlodeTarget = ApexMotherlodeMortar.FindTargetGroundPoint( Scene, Owner );
		var col = Aim > 0.35f ? new Color( 1.0f, 0.55f, 0.12f, 0.92f ) : new Color( 0.22f, 0.96f, 0.38f, 0.80f );
		const int steps = 32;
		var radius = ApexMotherlodeMortar.RingRadius;
		var prev = Vector3.Zero;
		for ( int i = 0; i <= steps; i++ )
		{
			var ang = i * (MathF.PI * 2f / steps);
			var pt = _motherlodeTarget + new Vector3( MathF.Cos( ang ), MathF.Sin( ang ), 0f ) * radius + Vector3.Up * 12f;
			if ( i > 0 ) DebugOverlay.Line( prev, pt, col, 0.03f );
			prev = pt;
		}
		DebugOverlay.Line( _motherlodeTarget + Vector3.Up * 6f, _motherlodeTarget + Vector3.Up * 95f, col, 0.03f );
		DebugOverlay.Line( _motherlodeTarget + new Vector3( -28f, 0f, 12f ), _motherlodeTarget + new Vector3( 28f, 0f, 12f ), col, 0.03f );
		DebugOverlay.Line( _motherlodeTarget + new Vector3( 0f, -28f, 12f ), _motherlodeTarget + new Vector3( 0f, 28f, 12f ), col, 0.03f );
	}

	internal override string SelectAttackClip( WeaponClips clips )
	{
		if ( Mechanic == ApexWeaponMechanic.BowDraw && ScriptName == "mp_weapon_bow"
			&& WeaponModel is ViewModel vm && vm.Renderer?.Model is { IsValid: true } mdl )
		{
			var seqs = ModelSequences.Of( mdl );
			string candidate = _bowReleaseCharge switch
			{
				>= 0.95f => "fire_fullyCharged",
				>= 0.72f => "fire_lv4",
				>= 0.48f => "fire_lv3",
				>= 0.25f => "fire_lv2",
				>= 0.08f => "fire_lv1",
				_ => "fire_preCharge",
			};
			if ( seqs.Get( candidate ) is { } seq )
				return seq.Name;
			if ( seqs.Get( "fire_fullyCharged" ) is { } full )
				return full.Name;
			if ( seqs.Get( "fire_preCharge" ) is { } pre )
				return pre.Name;
		}
		return base.SelectAttackClip( clips );
	}

	public override void PrimaryAttack()
	{
		if ( IsCustomAbilityProjectile )
		{
			var releaseCharge = _bowReleaseCharge;
			if ( Mechanic == ApexWeaponMechanic.BowDraw )
			{
				_bowReleaseQueued = false;
				_bowDrawing = false;
				if ( WeaponModel is ApexViewModel bowView )
					bowView.IsCharging = false;
			}
			// Suppress dummy hitscan damage/range while letting BulletWeapon play the real viewmodel fire anim, ammo spend, and fire sound!
			var savedBallistics = Ballistics;
			Ballistics = Ballistics with { Damage = 0f, Range = 1f };
			base.PrimaryAttack();
			Ballistics = savedBallistics;

			if ( Owner.IsValid() && Scene is not null )
			{
				var eye = Owner.EyePosition;
				var fwd = Owner.EyeTransform.Forward;
				var muzzle = LocalPlayer && WeaponModel is ViewModel vm && vm.Renderer.IsValid()
					? (vm.Renderer.GetAttachment( "muzzle_flash" )?.Position ?? eye + fwd * 28f + Owner.EyeTransform.Right * 6f - Vector3.Up * 4f)
					: eye + fwd * 28f;

				if ( ScriptName == "mp_weapon_charge_gauntlet_alt_mode" )
					ApexStingerBolt.Launch( Scene, Owner.GameObject, eye + fwd * 20f, fwd, releaseCharge );
				else if ( ScriptName == "mp_ability_ammosteal" )
					ApexWhistlerBullet.Launch( Scene, Owner.GameObject, muzzle, fwd, _whistlerLockTarget );
				else if ( ScriptName == "mp_weapon_mortar_ring" )
				{
					var target = ApexMotherlodeMortar.FindTargetGroundPoint( Scene, Owner );
					ApexMotherlodeMortar.Launch( Scene, Owner.GameObject, muzzle, target );
				}
				else if ( ScriptName == "mp_weapon_throwingknife" )
				{
					ApexThrowingKnifeProjectile.Launch( Scene, Owner.GameObject, eye + fwd * 22f, fwd );
				}
			}

			ApplyPostShotMechanicsAndRecoil();
			return;
		}

		if ( Mechanic == ApexWeaponMechanic.BowDraw )
		{
			var fullDmg = Math.Max( BaseDamage, 60f );
			Ballistics = Ballistics with { Damage = MathX.Lerp( 25f, fullDmg, _bowReleaseCharge ) };
			_bowReleaseQueued = false;
			_bowDrawing = false;
			if ( WeaponModel is ApexViewModel bowView )
				bowView.IsCharging = false;
		}
		else if ( Mechanic == ApexWeaponMechanic.AdsCharge )
		{
			Ballistics = Ballistics with { Damage = BaseDamage * (1f + 0.40f * _charge) };
		}

		base.PrimaryAttack();
		ApplyPostShotMechanicsAndRecoil();
	}

	protected override void OnBurstFollowUp()
	{
		base.OnBurstFollowUp();
		ApplyPostShotMechanicsAndRecoil();
	}

	private void ApplyPostShotMechanicsAndRecoil()
	{
		var gap = _sinceFired;
		_sinceFired = 0;

		// Mechanic post-shot updates
		if ( Mechanic == ApexWeaponMechanic.HeatGauge )
		{
			_heat = Math.Min( 1f, _heat + 0.042f );
			if ( _heat >= 0.99f )
			{
				_overheated = true;
				Clip1 = 0;
				Reload();
			}
		}
		else if ( Mechanic == ApexWeaponMechanic.BurstRamp )
		{
			_charge = Math.Min( 1f, _charge + 0.045f );
		}
		else if ( Mechanic is ApexWeaponMechanic.AdsChoke or ApexWeaponMechanic.BowDraw or ApexWeaponMechanic.AdsCharge )
		{
			_charge = 0f;
		}
		else if ( Mechanic == ApexWeaponMechanic.Windup && ScriptName == "mp_weapon_defender" )
		{
			// Charge Rifle resets its railgun charge after each beam shot
			_windup = 0f;
			_wasCharging = false;
			StopChargeSound();
		}

		// Bolt-action / lever-action rechamber animation (Sentinel, Kraber, Peacekeeper, 30-30, Vantage Sniper's Mark)
		if ( HasRechamber && Clip1 > 0 && WeaponModel is ApexViewModel rechamberVm )
			rechamberVm.QueueRechamber( 0.16f );

		// Apply authentic Apex deterministic recoil pattern + barrel stabilizer scaling
		if ( LocalPlayer )
		{
			if ( gap > Math.Max( PrimaryDelay * 2.4f, 0.30f ) )
				_shotPatternIndex = 0;

			var adsMult = MathX.Lerp( 1f, 0.65f, Aim );
			var crouchMult = Owner.IsDucking ? 0.80f : 1f;
			var scale = adsMult * crouchMult * RecoilMultiplier;
			var pIdx = _shotPatternIndex++;
			var patternYaw = pIdx switch
			{
				< 4 => 0.20f,
				< 10 => 0.72f,
				< 17 => -0.78f,
				< 23 => 0.62f,
				_ => MathF.Sin( pIdx * 0.65f ) * 0.85f,
			};
			var yawDir = patternYaw + Random.Shared.Float( -0.18f, 0.18f );
			var pitchKick = ApexRecoilPitch * scale * (pIdx < 5 ? 1.05f : 0.88f);
			var yawKick = ApexRecoilYaw * yawDir * scale;
			var rollKick = (patternYaw * 0.35f + Random.Shared.Float( -0.25f, 0.25f )) * ApexRecoilPitch * scale;

			_kickOffset += new Vector3( -pitchKick * 0.55f, yawKick * 0.5f, rollKick );
			_kickVel += new Vector3( -pitchKick * 7.5f, yawKick * 5.5f, rollKick * 9f );

			// Subtle permanent upward climb (Apex recoil control feel!)
			Owner.EyeAngles += new Angles( -pitchKick * 0.42f, yawKick * 0.25f, 0f );
			_sustainedHeat = Math.Min( 10f, _sustainedHeat + 1f );
		}
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( !shot.NoEvents ) PlayFiringSound();
		if ( IsCustomAbilityProjectile ) return;

		// Tracer + impact VFX
		var origin = shot.Origin ?? (Owner.IsValid() ? Owner.EyeTransform.Position : WorldPosition);
		var muzzlePos = LocalPlayer && WeaponModel is ViewModel vm && vm.Renderer.IsValid()
			? (vm.Renderer.GetAttachment( "muzzle_flash" )?.Position ?? origin + Owner.EyeTransform.Forward * 24f + Owner.EyeTransform.Right * 5f - Vector3.Up * 3f)
			: origin;

		// Evaluate Rampart Amped Cover one-way barrier (blocks incoming shots, amps outgoing shots +20%!)
		ApexAmpedCover.ProcessShot( Scene, origin, shot.HitPosition, Ballistics.Damage,
			out var wallBlocked, out var wallHitPos, out var wallNormal, out var wallAmped );
		if ( wallBlocked )
		{
			if ( ScriptName == "mp_weapon_defender" )
			{
				if ( _chargeRifleBeam.IsValid() ) _chargeRifleBeam.SetVisible( false );
				ApexEffects.SpawnChargeRifleBeam( Scene, muzzlePos, wallHitPos, isFullBlast: true );
			}
			else
			{
				ApexEffects.SpawnTracer( Scene, muzzlePos, wallHitPos, AmmoTheme );
			}
			ApexEffects.SpawnImpact( Scene, wallHitPos, wallNormal, ApexAmmoTheme.Energy, false );
			return;
		}

		if ( ScriptName == "mp_weapon_defender" )
		{
			if ( _chargeRifleBeam.IsValid() ) _chargeRifleBeam.SetVisible( false );
			ApexEffects.SpawnChargeRifleBeam( Scene, muzzlePos, shot.HitPosition, isFullBlast: true );
		}
		else
		{
			ApexEffects.SpawnTracer( Scene, muzzlePos, shot.HitPosition, wallAmped ? ApexAmmoTheme.Energy : AmmoTheme );
		}
		if ( shot.Hit )
		{
			if ( IsExplosiveRounds )
			{
				ApexEffects.SpawnExplosion( Scene, shot.HitPosition, ApexEffects.ThemeColor( ApexAmmoTheme.Energy ), 180f, 0.35f );
				ApplySplashDamage( shot.HitPosition, 160f, 75f );
			}
			else
			{
				var isFlesh = shot.HitObject.IsValid() && shot.HitObject.Components.GetInAncestorsOrSelf<Sandbox.Npcs.BaseNpc>() is not null;
				ApexEffects.SpawnImpact( Scene, shot.HitPosition, shot.Normal, AmmoTheme, isFlesh );
			}

			if ( LocalPlayer && shot.HitObject.IsValid() && shot.HitObject.Components.GetInAncestorsOrSelf<IDamageable>() is { } dmgTarget )
			{
				_hitmarkerAlpha = 1f;
				var npc = shot.HitObject.Components.GetInAncestorsOrSelf<Sandbox.Npcs.BaseNpc>();
				var isHeadshot = npc.IsValid() && shot.HitPosition.z >= npc.WorldPosition.z + 56f;
				var shieldComp = shot.HitObject.Components.GetInAncestorsOrSelf<ApexNpcShield>();
				var hasShield = shieldComp.IsValid() && shieldComp.Shield > 0f;

				// Apply authentic Apex per-weapon headshot multiplier from RPak + Skullpiercer, Disruptor, Hammerpoint, Rampart Amped Cover (+20%).
				var extraDmg = 0f;
				if ( wallAmped )
					extraDmg += Ballistics.Damage * 0.20f;
				if ( isHeadshot )
				{
					var hsBonus = Math.Max( 0f, HeadshotMultiplier - 1f );
					extraDmg += Ballistics.Damage * (HasSkullpiercer ? hsBonus + 0.45f : hsBonus);
				}
				if ( hasShield && HasDisruptor )
					extraDmg += Ballistics.Damage * 0.25f;
				else if ( !hasShield && HasHammerpoint )
					extraDmg += Ballistics.Damage * 0.35f;

				if ( extraDmg > 0.5f )
					dmgTarget.OnDamage( new DamageInfo( extraDmg, Owner?.GameObject ?? GameObject, GameObject ) { Position = shot.HitPosition } );

				_hitmarkerColor = isHeadshot
					? new Color( 1f, 0.85f, 0.18f )
					: hasShield
						? shieldComp.TierColor
						: new Color( 1f, 0.22f, 0.18f );
			}
		}
	}

	private void ApplySplashDamage( Vector3 center, float radius, float maxDamage )
	{
		foreach ( var go in Scene.FindInPhysics( new Sphere( center, radius ) ) )
		{
			if ( go == Owner?.GameObject ) continue;
			var dmgTarget = go.Components.GetInAncestorsOrSelf<IDamageable>();
			if ( dmgTarget is null ) continue;
			var dist = center.Distance( go.WorldPosition );
			var falloff = Math.Clamp( 1f - dist / radius, 0.15f, 1f );
			dmgTarget.OnDamage( new DamageInfo( maxDamage * falloff, Owner?.GameObject ?? GameObject, GameObject ) { Position = center } );
		}
	}

	private Angles CameraKick => LocalPlayer
		? new Angles( _kickOffset.x * 0.65f, _kickOffset.y * 0.65f, _kickOffset.z * 0.4f ) + new Angles( _punchAngle.x, _punchAngle.y, _punchAngle.z )
		: Angles.Zero;

	internal override Rotation ViewModelKick => LocalPlayer
		? Rotation.From( new Angles( _kickOffset.x * 0.5f, _kickOffset.y * 0.5f, _kickOffset.z ) + _swayAng )
		: Rotation.Identity;

	public override Ray AimRay
	{
		get
		{
			var ray = base.AimRay;
			var kick = CameraKick;
			return kick == Angles.Zero ? ray : ray with { Forward = (Rotation.LookAt( ray.Forward ) * Rotation.From( kick )).Forward };
		}
	}

	protected override void ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		var kick = CameraKick;
		if ( kick != Angles.Zero )
			view.Rotation *= Rotation.From( kick );
		if ( LocalPlayer && _sprintView > 0f )
			view.Position += Vector3.Up * (SprintViewOffset * _sprintView * _sprintView * (3f - 2f * _sprintView));

		base.ModifyCamera( camera, ref view );

		_lookScale = 1f;
		var activeZoomFov = EffectiveZoomFov;
		if ( activeZoomFov <= 0f || _zoom <= 0f )
			return;

		var t = AdsFovBlend();
		var mag = MathF.Tan( (DefaultFov * 0.5f).DegreeToRadian() ) / MathF.Tan( (activeZoomFov * 0.5f).DegreeToRadian() );
		var unzoomed = view.FieldOfView;
		var zoomed = (2f * MathF.Atan( MathF.Tan( (unzoomed * 0.5f).DegreeToRadian() ) / mag )).RadianToDegree();
		view.FieldOfView = MathX.Lerp( unzoomed, zoomed, t );
		_lookScale = view.FieldOfView / Math.Max( 1f, unzoomed );
	}

	void PlayerController.IEvents.OnEyeAngles( ref Angles angles )
	{
		if ( _lookScale < 1f )
			angles *= _lookScale;
	}

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		if ( Scene.Camera is not { } camera || !Owner.IsValid() )
		{
			base.DrawCrosshair( painter, center );
			return;
		}
		var team = ApexCrosshair.TeamColor( Scene, new Ray( camera.WorldPosition, camera.WorldRotation.Forward ), Owner.GameObject, 2200f );
		var spreadDeg = Ballistics.SpreadBase.x * 57.3f + _sustainedHeat * 0.25f;
		var spreadPx = ApexCrosshair.AdjustedSpread( spreadDeg, camera ) * 540f;
		var opticReticle = _optic?.Reticle
			?? (string.Equals( ScriptName, "mp_weapon_sniper", StringComparison.OrdinalIgnoreCase ) ? ApexOpticReticle.Sniper4x8x : ApexOpticReticle.None);
		ApexCrosshair.Draw( painter, center, CrosshairStyle, spreadPx, Aim, ChargeFraction, WantSprint(), IsReloading, team, _hitmarkerAlpha,
			opticReticle, _altZoom, _hitmarkerColor, Scene, camera, Owner.GameObject );
	}
}

/// <summary>
/// Apex Legends melee weapon (Bolo Sword, Data Knife, Shadow Royale Claws): plays melee swing, sprint,
/// jump/land, and inspect animations with Apex Miles melee swing &amp; impact audio.
/// </summary>
[Title( "Apex Legends Melee Weapon" )]
[Category( "Respawn" )]
public sealed class ApexMeleeWeapon : MeleeWeapon, PlayerController.IEvents
{
	private bool _inspectPressed;
	void PlayerController.IEvents.PreInput()
	{
		if ( !IsActive || !HasOwner || Owner.IsProxy || !Input.Pressed( "flashlight" ) ) return;
		Input.Clear( "flashlight" );
		_inspectPressed = true;
	}

	[Property] public string SwingSoundEvent { get; set; } = "Bat_Gameplay_Mvmt_Melee_Idle_Swing_Left_1P";
	internal float SinceLastShot => TimeSinceShoot;

	private bool _wasGrounded = true;
	private float _fallSpeed;
	private bool _preloaded;

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_wasGrounded = Owner.IsValid() && Owner.IsOnGround;
		if ( HasOwner && !Owner.IsProxy )
			ApexPlayerSystems.EnsureForPlayer( Owner );
		if ( !_preloaded )
		{
			_preloaded = true;
			ApexMilesPlayer.Preload( [SwingSoundEvent, "player_melee_impact_flesh_1p_vs_3p", "Player_Melee_Impact_Default_1p_vs_3p"] );
		}
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		var inspect = _inspectPressed;
		_inspectPressed = false;
		if ( !IsActive || !HasOwner || Owner.IsProxy )
			return;

		var grounded = Owner.IsOnGround;
		if ( !grounded ) _fallSpeed = Math.Max( _fallSpeed, -Owner.Velocity.z );

		var speed = Owner.Velocity.WithZ( 0 ).Length;
		var sprinting = grounded && !Owner.IsDucking && Input.Down( "run" ) && speed > 140f;

		if ( WeaponModel is ApexViewModel view )
		{
			view.Sprinting = sprinting;
			view.SprintFraction = sprinting ? 1f : 0f;
			view.CrouchFraction = Owner.IsDucking ? 1f : 0f;
			view.MoveSpeed = Math.Clamp( speed / 260f, 0f, 1.5f );

			if ( _wasGrounded && !grounded && Owner.Velocity.z > 55f )
				view.PlayJump();
			else if ( !_wasGrounded && grounded && _fallSpeed > 80f )
			{
				view.PlayLand( _fallSpeed );
				_fallSpeed = 0f;
			}

			if ( inspect )
				view.PlayInspect( Owner.IsDucking, sprinting );
		}
		_wasGrounded = grounded;
	}

	public override void PrimaryAttack()
	{
		ApexMilesPlayer.Play( SwingSoundEvent, GameObject, world: false, volume: 0.9f );
		base.PrimaryAttack();
	}

	protected override void SwingEffects( ShotEffect shot )
	{
		base.SwingEffects( shot );
		if ( shot.Hit )
		{
			var isFlesh = shot.HitObject.IsValid() && shot.HitObject.Components.GetInAncestorsOrSelf<Sandbox.Npcs.BaseNpc>() is not null;
			ApexMilesPlayer.Play( isFlesh ? "player_melee_impact_flesh_1p_vs_3p" : "Player_Melee_Impact_Default_1p_vs_3p", GameObject, world: false, volume: 0.95f );
			ApexEffects.SpawnImpact( Scene, shot.HitPosition, shot.Normal, isFlesh ? ApexAmmoTheme.Shotgun : ApexAmmoTheme.Light );
		}
	}

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		ApexCrosshair.Draw( painter, center, ApexCrosshairStyle.DotOnly, 8f, 0f, 0f, false, false, ApexCrosshair.Neutral, 0f );
	}
}

public enum ApexOrdnanceKind { Frag, ArcStar, Thermite }

/// <summary>Throwable Apex Legends ordnance: Frag Grenade, Arc Star (sticky electric), and Thermite Grenade (fire line).</summary>
[Title( "Apex Legends Ordnance" )]
[Category( "Respawn" )]
public sealed class ApexOrdnance : Weapon, PlayerController.IEvents
{
	[Property] public ApexOrdnanceKind Kind { get; set; } = ApexOrdnanceKind.Frag;
	[Property] public string ProjectileModel { get; set; }

	private bool _inspectPressed;
	private bool _wasGrounded = true;
	private float _fallSpeed;

	void PlayerController.IEvents.PreInput()
	{
		if ( !IsActive || !HasOwner || Owner.IsProxy || !Input.Pressed( "flashlight" ) ) return;
		Input.Clear( "flashlight" );
		_inspectPressed = true;
	}

	public ApexOrdnance()
	{
		UsesAmmo = false;
	}

	public override bool CanSecondaryAttack() => false;

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_wasGrounded = Owner.IsValid() && Owner.IsOnGround;
		if ( HasOwner && !Owner.IsProxy )
			ApexPlayerSystems.EnsureForPlayer( Owner );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		var inspect = _inspectPressed;
		_inspectPressed = false;
		if ( !IsActive || !HasOwner || Owner.IsProxy )
			return;

		var grounded = Owner.IsOnGround;
		if ( !grounded ) _fallSpeed = Math.Max( _fallSpeed, -Owner.Velocity.z );
		var speed = Owner.Velocity.WithZ( 0 ).Length;
		var sprinting = grounded && !Owner.IsDucking && Input.Down( "run" ) && speed > 140f;

		if ( WeaponModel is ApexViewModel view )
		{
			view.Sprinting = sprinting;
			view.SprintFraction = sprinting ? 1f : 0f;
			view.CrouchFraction = Owner.IsDucking ? 1f : 0f;
			view.MoveSpeed = Math.Clamp( speed / 260f, 0f, 1.5f );

			if ( _wasGrounded && !grounded && Owner.Velocity.z > 55f )
				view.PlayJump();
			else if ( !_wasGrounded && grounded && _fallSpeed > 80f )
			{
				view.PlayLand( _fallSpeed );
				_fallSpeed = 0f;
			}
			if ( inspect )
				view.PlayInspect( Owner.IsDucking, sprinting );
		}
		_wasGrounded = grounded;

		// Hold RMB to preview authentic Apex grenade trajectory arc!
		if ( Input.Down( "attack2" ) && Scene.IsValid() )
			DrawTrajectoryArc();
	}

	private void DrawTrajectoryArc()
	{
		var aim = AimRay;
		var pos = aim.Position + aim.Forward * 30f;
		var vel = aim.Forward * (Kind == ApexOrdnanceKind.ArcStar ? 1450f : 980f) + Vector3.Up * 160f + Owner.Velocity * 0.25f;
		var col = Kind == ApexOrdnanceKind.ArcStar ? new Color( 0.28f, 0.88f, 1.0f, 0.90f )
			: Kind == ApexOrdnanceKind.Thermite ? new Color( 1.0f, 0.45f, 0.12f, 0.90f )
			: new Color( 1.0f, 0.82f, 0.28f, 0.90f );
		const float stepDt = 0.055f;
		for ( int i = 0; i < 36; i++ )
		{
			var next = pos + vel * stepDt + Vector3.Down * (0.5f * 800f * stepDt * stepDt);
			vel += Vector3.Down * (800f * stepDt);
			var tr = Scene.Trace.Ray( pos, next ).IgnoreGameObjectHierarchy( Owner.GameObject.Root ).WithoutTags( "trigger" ).Run();
			var segEnd = tr.Hit ? tr.HitPosition : next;
			if ( i % 2 == 0 ) DebugOverlay.Line( pos, segEnd, col, 0.03f );
			if ( tr.Hit )
			{
				var r = tr.Normal.Cross( Vector3.Up );
				if ( r.LengthSquared < 0.01f ) r = Vector3.Right;
				r = r.Normal * 16f;
				var u = tr.Normal.Cross( r ).Normal * 16f;
				DebugOverlay.Line( segEnd - r, segEnd + r, col, 0.03f );
				DebugOverlay.Line( segEnd - u, segEnd + u, col, 0.03f );
				break;
			}
			pos = next;
		}
	}

	public override void PrimaryAttack()
	{
		if ( !Owner.IsValid() ) return;
		var aim = AimRay;
		var go = new GameObject( Scene, false, $"r5_thrown_{Kind}" );
		go.WorldPosition = aim.Position + aim.Forward * 32f;
		go.WorldRotation = Rotation.LookAt( aim.Forward );

		var renderer = go.AddComponent<SkinnedModelRenderer>();
		var mounted = go.AddComponent<MountedModel>();
		mounted.MountName = "r5";
		mounted.ModelPath = ProjectileModel;
		mounted.Renderer = renderer;

		var col = go.AddComponent<SphereCollider>();
		col.Radius = 4f;
		var body = go.AddComponent<Rigidbody>();
		body.Velocity = aim.Forward * (Kind == ApexOrdnanceKind.ArcStar ? 1450f : 980f) + Vector3.Up * 160f + Owner.Velocity * 0.25f;
		if ( Kind == ApexOrdnanceKind.ArcStar )
			body.AngularVelocity = aim.Forward * 4f + Vector3.Up * 26f;

		var proj = go.AddComponent<ApexGrenadeProjectile>();
		proj.Kind = Kind;
		proj.Attacker = Owner.GameObject;
		proj.Body = body;
		go.Enabled = true;

		var throwSnd = Kind switch
		{
			ApexOrdnanceKind.Thermite => "weapon_thermitegrenade_throw_1p",
			ApexOrdnanceKind.ArcStar => "Bat_Gameplay_Mvmt_Melee_Idle_Swing_Right_1P",
			_ => "Bat_Gameplay_Mvmt_Melee_Idle_Swing_Right_1P",
		};
		ApexMilesPlayer.Play( throwSnd, GameObject, world: false, volume: 0.85f );
		WeaponModel?.OnAttack();
	}

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		ApexCrosshair.Draw( painter, center, ApexCrosshairStyle.ShotgunBox, 18f, 0f, 0f, false, false, ApexCrosshair.Neutral, 0f );
	}
}

[Hide]
public sealed class ApexGrenadeProjectile : Component, Component.ICollisionListener
{
	public ApexOrdnanceKind Kind;
	public GameObject Attacker;
	public Rigidbody Body;

	private TimeSince _age = 0;
	private bool _armed;
	private TimeSince _sinceArmed;
	private bool _detonated;
	private Vector3 _hitNormal = Vector3.Up;
	private PointLight _statusLight;

	protected override void OnStart()
	{
		_statusLight = AddComponent<PointLight>();
		_statusLight.LightColor = Kind == ApexOrdnanceKind.ArcStar ? new Color( 0.25f, 0.85f, 1.0f ) * 2.2f
			: Kind == ApexOrdnanceKind.Thermite ? new Color( 1.0f, 0.45f, 0.12f ) * 2.2f
			: new Color( 1.0f, 0.35f, 0.15f ) * 1.6f;
		_statusLight.Radius = 72f;
		_statusLight.Shadows = false;
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( _detonated ) return;
		// Never collide with the thrower's own player hierarchy!
		if ( Attacker.IsValid() && collision.Other.GameObject.IsValid()
			&& collision.Other.GameObject.Root == Attacker.Root )
			return;
		_hitNormal = collision.Contact.Normal;
		if ( Kind == ApexOrdnanceKind.Thermite )
		{
			Detonate();
		}
		else if ( Kind == ApexOrdnanceKind.ArcStar && !_armed )
		{
			_armed = true;
			_sinceArmed = 0;
			if ( Body.IsValid() )
			{
				Body.Velocity = Vector3.Zero;
				Body.AngularVelocity = Vector3.Zero;
				Body.MotionEnabled = false;
			}
			if ( collision.Other.GameObject.IsValid() )
			{
				GameObject.SetParent( collision.Other.GameObject, true );
				// Authentic Arc Star stick impact damage (30 flesh / 60 shield!) + electrical spark VFX
				if ( collision.Other.GameObject.Components.GetInAncestorsOrSelf<IDamageable>() is { } stuck )
				{
					var shield = collision.Other.GameObject.Components.GetInAncestorsOrSelf<ApexNpcShield>();
					var stickDmg = shield.IsValid() && shield.Shield > 0f ? 60f : 30f;
					stuck.OnDamage( new DamageInfo( stickDmg, Attacker, GameObject ) { Position = WorldPosition } );
					ApexEffects.SpawnShieldCrack( Scene, WorldPosition, new Color( 0.30f, 0.85f, 1.0f ) );
				}
			}
			ApexEffects.SpawnImpact( Scene, WorldPosition, _hitNormal, ApexAmmoTheme.Energy );
			ApexMilesPlayer.PlayAt( "Player_Melee_Impact_Default_1p_vs_3p", WorldPosition, 0.9f );
		}
	}

	protected override void OnUpdate()
	{
		if ( _detonated ) return;

		if ( _statusLight.IsValid() )
		{
			var pulse = _armed || Kind == ApexOrdnanceKind.Frag
				? 1.2f + 1.4f * MathF.Abs( MathF.Sin( Time.Now * (_armed ? 18f : 10f) ) )
				: 1.5f;
			var baseCol = Kind == ApexOrdnanceKind.ArcStar ? new Color( 0.25f, 0.85f, 1.0f )
				: Kind == ApexOrdnanceKind.Thermite ? new Color( 1.0f, 0.45f, 0.12f )
				: new Color( 1.0f, 0.32f, 0.14f );
			_statusLight.LightColor = baseCol * pulse;
		}

		// Authentic Apex grenade fuses: Frag = 3.5s, Arc Star = 2.2s after sticking, Thermite = instant on impact.
		if ( _age >= 3.5f && Kind == ApexOrdnanceKind.Frag )
			Detonate();
		else if ( Kind == ApexOrdnanceKind.ArcStar && ((_armed && _sinceArmed >= 2.2f) || _age >= 5f) )
			Detonate();
		else if ( Kind == ApexOrdnanceKind.Thermite && _age >= 4f )
			Detonate();
	}

	private void Detonate()
	{
		if ( _detonated ) return;
		_detonated = true;
		var pos = WorldPosition;

		if ( Kind == ApexOrdnanceKind.Thermite )
		{
			var right = Vector3.Cross( Vector3.Up, (Attacker.IsValid() ? (pos - Attacker.WorldPosition).WithZ( 0 ).Normal : Vector3.Forward) ).Normal;
			if ( right.LengthSquared < 0.01f ) right = Vector3.Right;
			for ( var i = -3; i <= 3; i++ )
			{
				var flamePos = pos + right * (i * 40f);
				var fire = new GameObject( Scene, true, "r5_thermite_flame" );
				fire.WorldPosition = flamePos;
				var burn = fire.AddComponent<ApexThermiteFlame>();
				burn.Attacker = Attacker;
			}
			ApexEffects.SpawnExplosion( Scene, pos, new Color( 1f, 0.45f, 0.1f ), 180f, 0.4f );
			ApexMilesPlayer.PlayAt( "JumpPad_Explo", pos, 0.75f );
		}
		else
		{
			var color = Kind == ApexOrdnanceKind.ArcStar ? new Color( 0.3f, 0.85f, 1f ) : new Color( 1f, 0.5f, 0.15f );
			var radius = Kind == ApexOrdnanceKind.ArcStar ? 300f : 340f;
			var maxDmg = Kind == ApexOrdnanceKind.ArcStar ? 75f : 100f;
			ApexEffects.SpawnExplosion( Scene, pos, color, radius, 0.5f );
			ApexMilesPlayer.PlayAt( "JumpPad_Explo", pos, 1.0f );

			foreach ( var go in Scene.FindInPhysics( new Sphere( pos, radius ) ) )
			{
				var dmg = go.Components.GetInAncestorsOrSelf<IDamageable>();
				if ( dmg is null ) continue;
				var dist = pos.Distance( go.WorldPosition );
				var falloff = Math.Clamp( 1f - dist / radius, 0.25f, 1f );
				var finalDmg = maxDmg * falloff;
				// Arc Star deals 2x damage to shields and stuns/slows victims!
				if ( Kind == ApexOrdnanceKind.ArcStar )
				{
					var shield = go.Components.GetInAncestorsOrSelf<ApexNpcShield>();
					if ( shield.IsValid() && shield.Shield > 0f ) finalDmg *= 1.8f;
				}
				dmg.OnDamage( new DamageInfo( finalDmg, Attacker, GameObject ) { Position = pos } );
				if ( go.Components.GetInAncestorsOrSelf<Rigidbody>() is { } rb )
					rb.ApplyImpulse( (go.WorldPosition - pos + Vector3.Up * 65f).Normal * (Kind == ApexOrdnanceKind.Frag ? 560f : 280f) * falloff );
			}
		}

		GameObject.Destroy();
	}
}

[Hide]
public sealed class ApexThermiteFlame : Component
{
	public GameObject Attacker;
	public float Duration = 5.5f;
	public float ScaleBoost = 1.0f;
	private TimeSince _age = 0;
	private TimeSince _tick;
	private PointLight _light;
	private ModelRenderer _flame;

	protected override void OnStart()
	{
		_light = AddComponent<PointLight>();
		_light.LightColor = new Color( 1f, 0.42f, 0.1f ) * (3f * ScaleBoost);
		_light.Radius = 120f * ScaleBoost;
		_light.Shadows = false;

		_flame = AddComponent<ModelRenderer>();
		_flame.Model = ApexEffects.GetFlameSpriteModel();
		_flame.RenderType = ModelRenderer.ShadowRenderType.Off;
		_flame.Tint = new Color( 1f, 0.50f, 0.12f, 0.85f );
	}

	protected override void OnUpdate()
	{
		if ( _age >= Duration )
		{
			GameObject.Destroy();
			return;
		}
		var flicker = 0.75f + 0.25f * MathF.Sin( Time.Now * 24f + WorldPosition.x );
		var fade = Math.Clamp( (Duration - _age) / 0.8f, 0f, 1f );
		if ( _light.IsValid() )
			_light.LightColor = new Color( 1f, 0.42f, 0.1f ) * (3f * ScaleBoost * flicker * fade);
		if ( _flame.IsValid() )
		{
			_flame.Tint = new Color( 1f, 0.50f, 0.12f, 0.75f * fade );
			WorldScale = new Vector3( 16f * ScaleBoost * flicker * fade, 16f * ScaleBoost * flicker * fade, 22f * ScaleBoost * flicker * fade );
		}

		if ( _tick >= 0.25f )
		{
			_tick = 0;
			foreach ( var go in Scene.FindInPhysics( new Sphere( WorldPosition, 48f ) ) )
			{
				if ( go.Components.GetInAncestorsOrSelf<IDamageable>() is { } target )
					target.OnDamage( new DamageInfo( 12f, Attacker, GameObject ) { Position = WorldPosition } );
			}
		}
	}
}

/// <summary>
/// Lifeline's classic Care Package Ultimate caller weapon: projects the real blue holographic
/// <c>droppod_loot_LL_holo.rmdl</c> placement preview + sky beacon, and calls down a sky-descending
/// Lifeline Care Package on left-click!
/// </summary>
[Title( "Apex Lifeline Care Package Caller" ), Category( "Respawn" )]
public sealed class ApexCarePackageCaller : Weapon
{
	private GameObject _holoGo;
	private ModelRenderer _holoMr;
	private ApexLiveBeam _previewBeacon;
	private Vector3 _targetPos;
	private bool _validSpot;

	public ApexCarePackageCaller()
	{
		UsesAmmo = false;
	}

	public override bool CanSecondaryAttack() => false;

	protected override void OnEquipped()
	{
		base.OnEquipped();
		if ( HasOwner && !Owner.IsProxy )
		{
			ApexPlayerSystems.EnsureForPlayer( Owner );
			ApexMenuComponent.ShowGlobalToast( "CARE PACKAGE READY  //  AIM AT OPEN GROUND & CLICK [LMB] TO CALL DROP POD" );
		}
	}

	protected override void OnHolstered()
	{
		DestroyPreview();
		base.OnHolstered();
	}

	protected override void OnDisabled()
	{
		DestroyPreview();
		base.OnDisabled();
	}

	protected override void OnDestroy()
	{
		DestroyPreview();
		base.OnDestroy();
	}

	private void DestroyPreview()
	{
		if ( _holoGo.IsValid() ) _holoGo.Destroy();
		_holoGo = null;
		_holoMr = null;
		if ( _previewBeacon.IsValid() ) _previewBeacon.GameObject.Destroy();
		_previewBeacon = null;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !IsActive || !HasOwner || Owner.IsProxy || !Scene.IsValid() )
		{
			DestroyPreview();
			return;
		}

		var aim = Owner.EyeTransform;
		var tr = Scene.Trace.Ray( aim.Position, aim.Position + aim.Forward * 1400f )
			.IgnoreGameObjectHierarchy( Owner.GameObject.Root )
			.WithoutTags( "trigger" )
			.Run();
		var pos = tr.Hit ? tr.HitPosition : aim.Position + aim.Forward.WithZ( 0 ).Normal * 320f;
		var gTr = Scene.Trace.Ray( pos + Vector3.Up * 96f, pos - Vector3.Up * 380f )
			.IgnoreGameObjectHierarchy( Owner.GameObject.Root )
			.WithoutTags( "trigger" )
			.Run();
		_validSpot = gTr.Hit && gTr.Normal.z > 0.65f;
		_targetPos = gTr.Hit ? gTr.HitPosition : pos;

		if ( !_holoGo.IsValid() )
		{
			_holoGo = new GameObject( Scene, true, "r5_ll_carepkg_holo" );
			_holoGo.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			_holoMr = _holoGo.AddComponent<ModelRenderer>();
			var mdl = Model.Load( "mount://r5/mdl/vehicle/droppod_loot/droppod_loot_LL_holo.rmdl.vmdl" );
			if ( mdl is { IsValid: true, IsError: false } )
				_holoMr.Model = mdl;
			_holoMr.RenderType = ModelRenderer.ShadowRenderType.Off;
		}
		if ( !_previewBeacon.IsValid() )
			_previewBeacon = ApexEffects.CreateLiveBeam( Scene, "r5_ll_preview_beacon", new Color( 0.20f, 0.85f, 1.0f ), Color.White, firstPerson: false );

		var facing = Rotation.LookAt( -aim.Forward.WithZ( 0 ).Normal );
		_holoGo.WorldPosition = _targetPos;
		_holoGo.WorldRotation = facing;
		var col = _validSpot ? new Color( 0.22f, 0.88f, 1.0f, 0.78f ) : new Color( 1.0f, 0.22f, 0.18f, 0.78f );
		if ( _holoMr.IsValid() ) _holoMr.Tint = col;
		_previewBeacon?.SetColors( col, Color.White );
		_previewBeacon?.SetEndpoints( _targetPos, _targetPos + Vector3.Up * 1200f, outerWidth: 8f, coreWidth: 2.5f, intensity: 0.55f );
	}

	public override void PrimaryAttack()
	{
		if ( !Owner.IsValid() || !Scene.IsValid() ) return;
		var aim = Owner.EyeTransform;
		if ( !_holoGo.IsValid() )
		{
			var tr = Scene.Trace.Ray( aim.Position, aim.Position + aim.Forward * 1400f )
				.IgnoreGameObjectHierarchy( Owner.GameObject.Root )
				.WithoutTags( "trigger" )
				.Run();
			var pos = tr.Hit ? tr.HitPosition : aim.Position + aim.Forward.WithZ( 0 ).Normal * 320f;
			var gTr = Scene.Trace.Ray( pos + Vector3.Up * 96f, pos - Vector3.Up * 380f )
				.IgnoreGameObjectHierarchy( Owner.GameObject.Root )
				.WithoutTags( "trigger" )
				.Run();
			_targetPos = gTr.Hit ? gTr.HitPosition : pos;
		}
		var facing = Rotation.LookAt( -aim.Forward.WithZ( 0 ).Normal );
		ApexLootContainer.CallCarePackageFromSky( Scene, _targetPos, facing, isLifeline: true );
		ApexMenuComponent.ShowGlobalToast( "INCOMING LIFELINE CARE PACKAGE!" );
		ApexMilesPlayer.Play( "UI_InGame_Inventory_Select", GameObject, world: false, volume: 0.9f );
		WeaponModel?.OnAttack();
	}

	public override void DrawCrosshair( Painter painter, Vector2 center )
	{
		ApexCrosshair.Draw( painter, center, ApexCrosshairStyle.DotOnly, 12f, 0f, 0f, false, false, ApexCrosshair.Neutral, 0f );
	}
}
