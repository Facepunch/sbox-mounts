using System;

namespace Source1.R2;

/// <summary>
/// Titanfall 2's pilot guns, each named after its script class (mp_weapon_rspn101) so NPCs can be armed with the weapon
/// the game gives them. Stats come from the weapon script (see <see cref="WeaponScriptData"/>), the first-person model is
/// the ptpov_* viewmodel with Jack Cooper's arms merged onto its skeleton, as the campaign shows them.
/// Bolt weapons (Kraber, Double Take, L-STAR, Mastiff, Wingman Elite, Mozambique) fire <see cref="Bolt"/>s.
/// </summary>
[Library]
public static class Weapons
{
	/// <summary>The campaign's first-person arms.</summary>
	const string Arms = "models/weapons/arms/pov_mlt_hero_jack.mdl";

	/// <summary>A pilot gun's title by its script class, such as "R-201 Carbine" for mp_weapon_rspn101.</summary>
	internal static string TitleOf( string name ) => Guns.FirstOrDefault( x => x.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) ).Title;

	static readonly (string Name, string Title, string Folder, string Model)[] Guns =
	[
		("mp_weapon_rspn101", "R-201 Carbine", "rspn101", "rspn101"),
		("mp_weapon_rspn101_og", "R-101 Carbine", "r101_sfp", "r101_sfp"),
		("mp_weapon_hemlok", "Hemlok BF-R", "m1a1_hemlok", "hemlok"),
		("mp_weapon_g2", "G2A5", "g2", "g2a4"),
		("mp_weapon_vinson", "V-47 Flatline", "vinson", "vinson"),
		("mp_weapon_car", "CAR", "car101", "car101"),
		("mp_weapon_alternator_smg", "Alternator", "alternator_smg", "alternator_smg"),
		("mp_weapon_hemlok_smg", "Volt", "hemlok_smg", "hemlok_smg"),
		("mp_weapon_r97", "R-97", "r97", "r97"),
		("mp_weapon_lmg", "Spitfire", "lmg_hemlok", "lmg_hemlok"),
		("mp_weapon_lstar", "L-STAR", "lstar", "lstar"),
		("mp_weapon_esaw", "X-55 Devotion", "hemlock_br", "hemlock_br"),
		("mp_weapon_dmr", "Longbow-DMR", "rspn101_dmr", "rspn101_dmr"),
		("mp_weapon_doubletake", "D-2 Double Take", "doubletake", "doubletake"),
		("mp_weapon_sniper", "Kraber-AP Sniper", "at_rifle", "at_rifle"),
		("mp_weapon_shotgun", "EVA-8 Auto", "w1128", "w1128"),
		("mp_weapon_mastiff", "Mastiff", "mastiff_stgn", "mastiff"),
		("mp_weapon_semipistol", "Hammond P2016", "p2011", "p2011"),
		("mp_weapon_autopistol", "RE-45 Auto", "p2011_auto", "p2011_auto"),
		("mp_weapon_wingman", "B3 Wingman", "b3wing", "b3wing"),
		("mp_weapon_wingman_n", "Wingman Elite", "wingman_elite", "wingman_elite"),
		("mp_weapon_shotgun_pistol", "SA-3 Mozambique", "pstl_sa3", "pstl_sa3"),
		("mp_weapon_smart_pistol", "Smart Pistol MK6", "p2011sp", "p2011sp"),
		// Grenadiers and anti-titan guns. Their script viewmodel/playermodel keys name these folders and files directly.
		("mp_weapon_epg", "EPG-1", "epg", "epg"),
		("mp_weapon_smr", "Sidewinder SMR", "auto_rocket_launcher_arl", "arl"),
		("mp_weapon_softball", "R-6P Softball", "softball_at", "softball_at"),
		("mp_weapon_pulse_lmg", "EM-4 Cold War", "pulse_lmg", "pulse_lmg"),
		("mp_weapon_defender", "Charge Rifle", "defender", "defender"),
		("mp_weapon_mgl", "MGL Mag Launcher", "mgl_at", "mgl_at"),
		("mp_weapon_rocket_launcher", "Archer", "shoulder_rocket_sram", "law"),
		("mp_weapon_arc_launcher", "LG-97 Thunderbolt", "arc_launcher", "arc_launcher"),
	];

	static (string World, string View) Models( (string Name, string Title, string Folder, string Model) gun ) => gun.Name == "mp_weapon_rocket_launcher"
		? ("models/weapons/shoulder_rocket_sram/w_shoulder_rocket_sram_v2.mdl", "models/weapons/shoulder_rocket_sram/ptpov_law.mdl")
		: ($"models/weapons/{gun.Folder}/w_{gun.Model}.mdl", $"models/weapons/{gun.Folder}/ptpov_{gun.Model}.mdl");

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All() => Guns.SelectMany( gun =>
	{
		var (world, view) = Models( gun );
		WeaponScriptData Script() => (Sandbox.Mounting.Directory.Get( "r2" ) as SourceGameMount)?.FindWeaponScript( view, world, null, gun.Name ) as WeaponScriptData;
		return EntityPrefab.WeaponSet<Firearm>( "r2", WeaponBucket.Primary, gun.Name, gun.Title, world, view, w =>
		{
			w.DisplayName = gun.Title;
			var script = Script();
			w.CanCancelReload = script?.SegmentedReload == true;
			if ( script is not null )
				Configure( w, script );
		}, v =>
		{
			v.WeaponClass = gun.Name;
			// Respawn's activities pick the clips; these names are the fallbacks, such as the L-STAR's empty-only reload.
			v.Idle = "idle_seq";
			v.Draw = "draw_seq";
			v.Fire = "attack_seq";
			v.Reload = "reload_empty_seq";
			v.UseEmptyReload = true;
			if ( Script() is { SegmentedReload: true } )
			{
				v.Reload = "reload_segStart_seq";
				v.ReloadInsert = "reload_segLoop_seq";
				v.ReloadEnd = "reload_segEnd_seq";
				v.IsIncremental = true;
				v.UseEmptyReload = false;
			}
			v.DryFire = null;
			v.ReplaceHands = false;
			v.TracerEffect = GameObject.GetPrefab( "prefabs/effects/default_tracer.prefab" );
			AddArms( v );
		}, worldEffects: true );
	} );

	internal static void Configure( Firearm w, WeaponScriptData script )
	{
		w.PreferredSlot = script.Bucket;
		if ( script.ClipSize > 0 ) w.ClipMaxSize = script.ClipSize;
		else if ( script.ClipSize == 0 )
		{
			// Clip-less weapons such as the Charge Rifle draw directly from reserve ammo (when PrimaryAmmo is set) without a magazine.
			w.UsesClips = false;
			w.UsesAmmo = script.PrimaryAmmo is not null;
			w.AutoReload = false;
			w.ClipMaxSize = 0;
		}
		if ( script.DefaultClip is { } total ) w.StartingAmmo = total;
		if ( script.CycleTime is { } cycle ) w.PrimaryDelay = cycle;
		if ( script.FullAuto is { } automatic ) w.PrimaryAutomatic = automatic;
		w.PartialReloadTime = script.ReloadTime ?? script.ReloadEmptyTime ?? 0;
		w.EmptyReloadTime = script.ReloadEmptyTime ?? w.PartialReloadTime;
		w.EmptyReloadOnly = script.EmptyReloadOnly;
		if ( w.PartialReloadTime > 0 ) w.ReloadTime = w.PartialReloadTime;
		if ( script.DeployTime is { } deploy ) w.DeployTime = deploy;
		w.HoldType = script.Bucket == 1 ? "pistol" : script.SubClass is "shotgun" or "projectile_shotgun" ? "shotgun" : "rifle";
		if ( !string.IsNullOrWhiteSpace( script.TracerEffect ) || !string.IsNullOrWhiteSpace( script.TracerEffectView ) )
			w.TracerFrequency = 1;

		w.Ballistics = w.Ballistics with
		{
			Damage = script.PlayerDamage ?? w.Ballistics.Damage,
			Pellets = Math.Max( 1, script.Bullets ?? 1 ),
			Range = 56755.84f,
			Radius = 0,
			Force = Hl2.Prefabs.Weapons.BulletImpulse,
			SpreadBase = new( script.Spread, script.SpreadHeight ),
			SpreadGrowth = Vector2.Zero,
			SpreadRecovery = 0,
		};
		w.SpreadDecayDelay = script.SpreadDecayDelay;
		w.SpreadDecayRate = script.SpreadDecayRate;
		w.Npc = w.Npc with
		{
			MinRange = script.NpcMinRange,
			MaxRange = script.NpcMaxRange,
			BurstMin = Math.Max( 1, script.NpcBurstMin ),
			BurstMax = Math.Max( script.NpcBurstMin, script.NpcBurstMax ),
			RestMin = script.NpcRestMin,
			RestMax = Math.Max( script.NpcRestMin, script.NpcRestMax ),
			SpreadScale = script.NpcSpreadScale,
		};

		// The Hemlok fires a burst per pull: its rounds at the fire rate, then burst_fire_delay before the next.
		if ( script.BurstCount > 1 && script.CycleTime is { } interval )
		{
			w.Burst = new( script.BurstCount, interval, (script.BurstCount - 1) * interval + script.BurstDelay );
			w.BurstMode = true;
		}

		w.NearDistance = script.NearDistance;
		w.FarDistance = script.FarDistance;
		w.VeryFarDistance = script.VeryFarDistance;
		w.FarScale = Scale( script.FarDamage, script.PlayerDamage );
		w.VeryFarScale = Scale( script.VeryFarDamage ?? script.FarDamage, script.PlayerDamage );
		w.NpcFarScale = Scale( script.NpcFarDamage, script.NpcDamage );
		w.NpcVeryFarScale = Scale( script.NpcVeryFarDamage ?? script.NpcFarDamage, script.NpcDamage );

		static float Scale( float? damage, float? near ) => damage is { } d && near is > 0 ? d / near.Value : 1;
	}

	/// <summary>The arms model rides the viewmodel's skeleton; the ptpov models carry the arm bones but no arms.</summary>
	internal static void AddArms( ViewModel view, string armsModel = Arms )
	{
		var arms = new GameObject( view.GameObject, true, "arms" );
		var renderer = arms.AddComponent<SkinnedModelRenderer>();
		renderer.UseAnimGraph = false;
		renderer.BoneMergeTarget = view.Renderer;
		renderer.RenderOptions.Game = false;
		renderer.RenderOptions.Overlay = true;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		var model = arms.AddComponent<MountedModel>();
		model.MountName = "r2";
		model.ModelPath = armsModel;
		model.Renderer = renderer;
	}
}

/// <summary>
/// A Titanfall 2 bullet gun: damage falls off linearly from full at the near distance to the far damage, then to the very
/// far damage (CalcWeaponDamage), the NPC's own far values when an NPC holds it. A player's shots kick the spread up to a
/// ceiling, which decays at a rate once the delay passes; NPCs fire the base cone at their proficiency's scale.
/// </summary>
public sealed partial class Firearm : BulletWeapon, IWeaponMovementModifier
{
	[Property, Group( "Spread" )] public float SpreadDecayDelay { get; set; }
	[Property, Group( "Spread" )] public float SpreadDecayRate { get; set; }

	/// <summary>The script's reload times, which the animations are played to; 0 keeps the animation's.</summary>
	[Property, Group( "Reload" )] public float PartialReloadTime { get; set; }
	[Property, Group( "Reload" )] public float EmptyReloadTime { get; set; }
	[Property, Group( "Reload" )] public bool EmptyReloadOnly { get; set; }

	[Property, Group( "Falloff" )] public float NearDistance { get; set; }
	[Property, Group( "Falloff" )] public float FarDistance { get; set; }
	[Property, Group( "Falloff" )] public float VeryFarDistance { get; set; }
	[Property, Group( "Falloff" )] public float FarScale { get; set; } = 1;
	[Property, Group( "Falloff" )] public float VeryFarScale { get; set; } = 1;
	[Property, Group( "Falloff" )] public float NpcFarScale { get; set; } = 1;
	[Property, Group( "Falloff" )] public float NpcVeryFarScale { get; set; } = 1;

	internal override string WorldMuzzleAttachment => "muzzle_flash";

	public override bool CanReload() => (!EmptyReloadOnly || Clip1 == 0) && Script?.ClipSize != 0 && base.CanReload();

	protected override void OnReloadStarted()
	{
		OnMechanicsReloadStarted();
		if ( !IncrementalReloading && PartialReloadTime > 0 ) Setup.MagazineReloadTimes = (PartialReloadTime, EmptyReloadTime);
		if ( IncrementalReloading && Script is { ReloadSegmentLoop: > 0, ReloadTime: { } first } script )
		{
			ReloadStartTime = Math.Max( 0, first - script.ReloadSegmentLoop );
			ReloadTime = script.ReloadSegmentLoop;
		}
		base.OnReloadStarted();
	}

	internal float Falloff( float distance )
	{
		var (far, veryFar) = NpcControlled ? (NpcFarScale, NpcVeryFarScale) : (FarScale, VeryFarScale);
		if ( distance <= NearDistance || FarDistance <= NearDistance )
			return distance <= NearDistance ? 1 : far;
		if ( distance <= FarDistance )
			return float.Lerp( 1, far, (distance - NearDistance) / (FarDistance - NearDistance) );
		return VeryFarDistance > FarDistance
			? float.Lerp( far, veryFar, Math.Clamp( (distance - FarDistance) / (VeryFarDistance - FarDistance), 0, 1 ) )
			: far;
	}
}
