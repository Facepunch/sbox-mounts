using System;
using System.Globalization;
using System.Text;

namespace Source1.R2;

/// <summary>
/// A Titanfall 2 weapon script (scripts/weapons/mp_weapon_*.txt) as multiplayer reads it: top-level #base scripts are
/// merged first, then the root keys, overridden by the MP_BASE block, "&lt;KEEP_DEFAULT&gt;" meaning the root's value;
/// the Mods blocks hold the attachments' overrides. Besides the shared weapon data it carries what Respawn's guns add:
/// damage falloff, hip spread and its kick, burst fire, charge and heat cycles, projectiles and the NPC keys.
/// </summary>
internal sealed class WeaponScriptData : SourceModelWeaponData
{
	public string SubClass { get; set; }
	/// <summary>The script's resolved hud_icon (#base + root + MP_BASE), an image path in the UI RPaks.</summary>
	public string HudIcon { get; set; }
	public float? ReloadTime { get; set; }
	public float? ReloadEmptyTime { get; set; }
	internal bool AllowEmptyClick { get; private set; } = true;
	public bool ReloadEnabled { get; set; } = true;
	/// <summary>The L-STAR only reloads once empty; the Mastiff loads a shell at a time.</summary>
	public bool EmptyReloadOnly { get; set; }
	public bool SegmentedReload { get; set; }
	public int SegmentedReloadSize { get; set; } = 1;
	/// <summary>The most a pilot gun's own stockpile holds (ammo_stockpile_max); 0 when its reserve is bottomless.</summary>
	public int StockpileMax { get; set; }
	/// <summary>A segmented reload's reload_time loads its first round; each round after takes this.</summary>
	public float ReloadSegmentLoop { get; set; }
	public float ReloadSegmentEnd { get; set; }
	public float ReloadSegmentEmptyEnd { get; set; }
	public float[] ReloadLateTimes { get; set; } = [];
	public float[] ReloadEmptyLateTimes { get; set; } = [];
	public float? DeployTime { get; set; }

	/// <summary>Full-damage range, then linear falloff to the far damage, and on to the very far damage where it has one.</summary>
	public float NearDistance { get; set; }
	public float FarDistance { get; set; }
	public float VeryFarDistance { get; set; }
	public float? FarDamage { get; set; }
	public float? VeryFarDamage { get; set; }
	public float? NpcFarDamage { get; set; }
	public float? NpcVeryFarDamage { get; set; }

	/// <summary>Standing hip-fire spread in degrees (a full cone, wide and tall), which NPCs fire at, and how the kick recovers.</summary>
	public float Spread { get; set; }
	public float SpreadHeight { get; set; }
	public float SpreadDecayDelay { get; set; }
	public float SpreadDecayRate { get; set; }

	/// <summary>The Miles events each sound role plays together, registered by the mount as <c>{class}.{role}</c>.</summary>
	public Dictionary<string, string[]> SoundEvents { get; } = new();

	/// <summary>
	/// Every sound key the script sets (fire_sound_*, burst_or_looping_fire_sound_*, low_ammo_sound_name_*, sound_*) with its
	/// Miles event, and looping_sounds; an empty value names no sound and doesn't fall back. <see cref="Firearm"/> plays them.
	/// </summary>
	public Dictionary<string, string> SoundKeys { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The viewmodel's sway and bob from the hip and aimed (the _zoomed keys), and whether aiming uses the latter.</summary>
	public ViewModelSway.Settings Sway { get; set; }
	public ViewModelSway.Settings SwayZoomed { get; set; }
	public bool SwayEnableZoomed { get; set; } = true;
	/// <summary>Seconds per sprint cycle (sprintcycle_time).</summary>
	public float SprintCycleTime { get; set; }
	/// <summary>The impact table its hits play (scripts/impacts/{name}.txt); null is the default table.</summary>
	public string ImpactTable { get; set; }

	/// <summary>An fx_ pair: the system the viewmodel plays, the world model's, and the attachment for each (the _scoped one while scoped).</summary>
	public readonly record struct Fx( string View, string World, string Attach, string AttachScoped );

	/// <summary>fx_muzzle_flash_*, played on each shot.</summary>
	public Fx MuzzleFlash { get; set; }
	/// <summary>fx_shell_eject_*, played when the viewmodel's clip calls shell_eject.</summary>
	public Fx ShellEject { get; set; }
	/// <summary>The second barrel's (fx_muzzle_flash2_*, fx_shell_eject2_*): the Alternator's and the Double Take's.</summary>
	public Fx MuzzleFlash2 { get; set; }
	public Fx ShellEject2 { get; set; }

	/// <summary>A RUI drawn on a viewmodel mesh: its asset, the mesh and its arguments (RUI argument to the client var bound to it).</summary>
	public readonly record struct UiCounter( string Ui, string Mesh, Dictionary<string, string> Args );

	/// <summary>Its viewmodel RUIs (ammo counters, iron sights): the script's enabled UiData blocks.</summary>
	public List<UiCounter> AmmoCounters { get; } = [];

	public int BurstCount { get; set; }
	public float BurstDelay { get; set; }

	public float NpcMinRange { get; set; }
	public float NpcMaxRange { get; set; }
	public int NpcBurstMin { get; set; }
	public int NpcBurstMax { get; set; }
	public float NpcRestMin { get; set; }
	public float NpcRestMax { get; set; }
	public float NpcSpreadScale { get; set; }

	/// <summary>A spread_* value by stance and aim: standing, crouched or in the air, from the hip or aimed down the sights.</summary>
	public readonly record struct Stances( float StandHip, float StandAds, float CrouchHip, float CrouchAds, float AirHip, float AirAds )
	{
		public float At( bool crouched, bool air, float ads ) => air ? MathX.Lerp( AirHip, AirAds, ads )
			: crouched ? MathX.Lerp( CrouchHip, CrouchAds, ads ) : MathX.Lerp( StandHip, StandAds, ads );
	}

	/// <summary>The spread cone in degrees by stance, and from the hip while moving (spread_stand_hip_run) and sprinting.</summary>
	public Stances Spreads { get; set; }
	public float SpreadRun { get; set; }
	public float SpreadSprint { get; set; }
	public float SpreadWallrunning { get; set; }
	/// <summary>What each shot adds to the spread by stance (spread_kick_on_fire_*), and its ceiling (spread_max_kick_*).</summary>
	public Stances SpreadKicks { get; set; }
	public Stances SpreadMaxKicks { get; set; }

	/// <summary>Aiming down the sights: the view's field of view on Titanfall's 70 degree lens, and the seconds in and out.</summary>
	internal float HolsterTime { get; private set; }
	internal Vector2 HipNearDepth { get; private set; }
	internal Vector2 AdsNearDepth { get; private set; }
	internal Angles ZoomAngleShift { get; private set; }
	public float ZoomFov { get; set; }
	public float ZoomTimeIn { get; set; }
	public float ZoomTimeOut { get; set; }
	/// <summary>The part of the aim-in over which the lens narrows (ads_fov_zoomfrac_start/end).</summary>
	public float ZoomFovStart { get; set; }
	public float ZoomFovEnd { get; set; } = 1;
	public float AdsMoveSpeed { get; set; } = 1;
	/// <summary>The viewmodel's shift in the view (forward, left, up) from the hip to aimed (viewmodel_offset_hip/_ads).</summary>
	public Vector3 ViewModelOffsetHip { get; set; }
	public Vector3 ViewModelOffsetAds { get; set; }
	/// <summary>
	/// A sniper's fullscreen scope: past zoom_scope_frac_start of the aim-in its viewmodel shows this bodygroup choice
	/// (bodygroup_ads_scope_name/_set), the scope's housing and reticle in front of the eye, with the gun hidden behind it.
	/// </summary>
	public string AdsScope { get; set; }
	public int AdsScopeSet { get; set; }
	public float ZoomScopeStart { get; set; } = 0.2f;
	public float ZoomScopeEnd { get; set; } = 0.7f;
	/// <summary>The reticle RUI the fullscreen scope shows (models/weapons/attachments/dcom_rifle_scope_crosshair).</summary>
	public string ScopeReticle { get; set; }
	internal bool ThreatScopeEnabled { get; set; }
	internal float ThreatScopeZoomStart { get; set; }
	internal float ThreatScopeZoomEnd { get; set; } = 1;
	internal string ThreatScopeBoundsTag1 { get; set; }
	internal string ThreatScopeBoundsTag2 { get; set; }
	internal float ThreatScopeBoundsWidth { get; set; }
	internal float ThreatScopeBoundsHeight { get; set; }

	public float HeadshotScale { get; set; } = 1;
	/// <summary>damage_heavyarmor_nontitan_scale: damage to heavy-armoured NPCs that aren't titans, such as the reaper.</summary>
	public float HeavyArmorScale { get; set; } = 1;
	/// <summary>
	/// Against a titan: damage_near_value_titanarmor over damage_near_value (the XO-16's 120 for 100), and whether only a
	/// critical hit gets past its shield (titanarmor_critical_hit_required, as the pilot guns have).
	/// </summary>
	public float TitanArmorScale { get; set; } = 1;
	public bool TitanArmorCritRequired { get; set; }
	public int AmmoPerShot { get; set; } = 1;
	/// <summary>Rounds the clip needs before the gun may fire (ammo_min_to_fire), such as the L-STAR's 9.</summary>
	public int AmmoMinToFire { get; set; } = 1;
	/// <summary>The script's fire_rate in shots per second, before a rechamber_time lengthens the shot cycle.</summary>
	public float BaseFireRate { get; set; }
	public float RechamberTime { get; set; }
	/// <summary>The L-STAR cools: its clip refills at this many rounds a second once it has rested for the delay.</summary>
	public float RegenRate { get; set; }
	public float RegenDelay { get; set; }
	/// <summary>The Devotion spins up from fire_rate to fire_rate_max over the speed-up time, and back down over the cooldown.</summary>
	public float FireRateMax { get; set; }
	public float FireRateSpeedup { get; set; }
	public float FireRateCooldown { get; set; }
	public bool FireRateUseAds { get; set; }

	/// <summary>The Charge Rifle's and Titan snipers' charge-up, cool-down and its presentation.</summary>
	public float ChargeTime { get; set; }
	public float ChargeCooldownTime { get; set; }
	public float ChargeCooldownDelay { get; set; }
	public bool ChargeEndForcesFire { get; set; }
	public bool ChargeRequireInputHeld { get; set; }
	public string ChargeSound1p { get; set; }
	public string ChargeSound3p { get; set; }
	public bool ChargeSoundStopWhenFull { get; set; }
	public bool ChargeSoundSeekToFraction { get; set; }
	public string ChargeDrainSound1p { get; set; }
	public string ChargeDrainSound3p { get; set; }
	public bool ChargeDrainSoundStopWhenEmpty { get; set; }
	public bool ChargeDrainSoundSeekToFraction { get; set; }
	public string ChargeEffect1p { get; set; }
	public string ChargeEffect3p { get; set; }
	public string ChargeEffectAttachment { get; set; }
	/// <summary>The L-STAR's heat cycle: how long it fires continuously and the cool-down before it may fire again.</summary>
	public float FireDuration { get; set; }
	public float CooldownTime { get; set; }
	public bool AttackPressesAds { get; set; }
	public bool RequireFullAdsToFire { get; set; }
	public bool PrimaryFireDoesNotBlockSprint { get; set; }
	public bool CrosshairForceSprintFadeDisabled { get; set; }

	/// <summary>
	/// Bolt weapons fire projectiles (FireWeaponBolt): their speed in units per second (0 fires bullets), the share of gravity
	/// they fall by, the hit size they grow to over their flight (bolt_hitsize_*: seconds, size), and how long they live.
	/// </summary>
	public float BoltSpeed { get; set; }
	public float BoltGravity { get; set; }
	public Vector2[] BoltHitSize { get; set; } = [];
	public Vector2 BoltLifetime { get; set; }
	/// <summary>A bolt fan's offsets (up, right) per bolt, scaled by a spread fraction going from hip to aimed as the vscript graphs it.</summary>
	public Vector2[] BoltOffsets { get; set; } = [];
	/// <summary>Bolt indices of a shot fired with reduced effects: no trail.</summary>
	public int[] BoltReduced { get; set; } = [];
	public Vector2 BoltSpreadFraction { get; set; }
	/// <summary>The aim fraction an NPC's fan is fired at, which the vscript fixes.</summary>
	public float NpcZoomFraction { get; set; }
	public string BoltTrail { get; set; }
	public string ScriptTrailEffect { get; set; }

	/// <summary>The script's explosions (explosionradius, explosion_inner_radius, explosion_damage[_heavy_armor]).</summary>
	public float ExplosionRadius { get; set; }
	public float ExplosionInnerRadius { get; set; }
	public float ExplosionDamage { get; set; }
	public float ExplosionHeavyArmorDamage { get; set; }
	public bool ExplosionDamagesOwner { get; set; }
	public string ProjectileModel { get; set; }
	public float ProjectileLifetime { get; set; }
	public float ProjectileRadius { get; set; }
	internal float OwnerVelocityScale { get; private set; }
	internal float PassThroughDepth { get; private set; }
	internal float PassThroughScale { get; private set; }
	internal float? TitanFarDamage { get; private set; }
	public float ProjectilePitchOffset { get; set; }
	public string ProjectileFlightSound { get; set; }
	public string TracerEffect { get; set; }
	public string TracerEffectView { get; set; }
	public string DamageType { get; set; }
	public string OnWeaponPrimaryAttack { get; set; }

	/// <summary>The EVA-8's ShotgunBlast: how many targets one shot can hit in its cone.</summary>
	public int Blasts { get; set; }

	public ViewKick Kick { get; set; }

	/// <summary>The RUI crosshair (ui/crosshair_*) and the degrees it adds to the spread it shows.</summary>
	public string Crosshair { get; set; }
	internal bool CrosshairTracksFiring { get; private set; }
	public float CrosshairSpread { get; set; }
	/// <summary>How far away an enemy under the crosshair turns it the enemy colour (red_crosshair_range).</summary>
	public float RedCrosshairRange { get; set; } = 2000f;

	/// <summary>The supported attachments' overrides from the root and MP_BASE Mods blocks (extended_ammo, pas_fast_reload, pas_fast_ads, pas_run_and_gun, hcog, redline_sight).</summary>
	public Dictionary<string, Dictionary<string, string>> ModOverrides { get; } = new( StringComparer.OrdinalIgnoreCase );
	/// <summary>The supported attachments this script defines, in canonical order.</summary>
	public List<string> AvailableMods { get; } = [];

	/// <summary>The smart_ammo_* keys of a smart weapon (the Smart Pistol), with client.dll's defaults; null for other guns.</summary>
	public SmartAmmoSettings SmartAmmo { get; set; }

	public sealed record SmartAmmoSettings( float SearchAngle, float SearchDistance, float NewTargetDelay, int MaxTargets, int MaxTargetedBurst,
		float TimeMin, float TimeMax, float NpcTimeMin, float NpcTimeMax, float NpcLockFactor, float MaxLocksNormal, float UnlockDebounce,
		bool DrawLines, string ConfirmedSound, string ConfirmingSound, string AcquiringLoop, string LockedLoop );

	/// <summary>
	/// The view kick of each shot (viewkick_*): a base and random angle, split between a spring's position (hard) and velocity
	/// (soft), the weapon's share of it, a permanent aim change, and a scale that grows with sustained fire.
	/// </summary>
	public sealed class ViewKick
	{
		public string Spring { get; set; }
		public Vector3 Base { get; set; }
		public Vector3 Random { get; set; }
		/// <summary>Roll's random is a magnitude between these, either way.</summary>
		public Vector2 Roll { get; set; }
		public float YawInner { get; set; }
		public Vector3 Soft { get; set; }
		public Vector3 Hard { get; set; }
		public Vector2 PermBase { get; set; }
		public Vector2 PermRandom { get; set; }
		public Vector2 PermInner { get; set; }
		/// <summary>The weapon's share of the kick and its scale on the viewmodel, from the hip and aimed.</summary>
		public Vector2 HipWeapon { get; set; }
		public Vector2 AdsWeapon { get; set; }
		/// <summary>The kick scale from min to max as sustained fire builds a value from LerpStart to LerpEnd.</summary>
		public Vector2 HipScale { get; set; } = Vector2.One;
		public Vector2 AdsScale { get; set; } = Vector2.One;
		public float? HipFirstShot { get; set; }
		public float? AdsFirstShot { get; set; }
		public float ValuePerShot { get; set; }
		public float ValueLerpStart { get; set; }
		public float ValueLerpEnd { get; set; }
		public float ValueDecayDelay { get; set; }
		public float ValueDecayRate { get; set; }
		public float DuckScale { get; set; } = 1;
		public float AirScaleAds { get; set; } = 1;
		public float MoveScale { get; set; } = 1;
	}

	/// <summary>
	/// Shots per trigger pull that the weapon's vscript fires rather than its script saying so: the Mastiff's and the
	/// Mozambique's bolt fans (MASTIFF_MAX_BOLTS, SHOTGUN_PISTOL_MAX_BOLTS). The EVA-8's ShotgunBlast damages each target in
	/// its cone once, so it stays one shot.
	/// </summary>
	static int? ScriptedPellets( string weapon ) => weapon switch { "mp_weapon_mastiff" => 8, "mp_weapon_shotgun_pistol" => 3, _ => null };

	/// <summary>
	/// The bolts the weapon's vscript fires itself (mp_weapon_*.nut FireWeaponBolt): the Mastiff's, Mozambique's and Double Take's
	/// fans (boltOffsets as up and right, scaled by a spreadFrac graphed from the hip to aimed; an NPC fires at a fixed aim
	/// fraction), and their speed, gravity (kv.gravity) and random lifetime, a quarter longer aimed. A zero comes from the script.
	/// </summary>
	/// <param name="Reduced">Bolts the vscript gives SetReducedEffects, which the client creates no trail for.</param>
	sealed record ScriptedBolts( Vector2[] Offsets, Vector2 SpreadFraction, float NpcZoom, float Speed, float Gravity, Vector2 Lifetime, int[] Reduced = null );

	static ScriptedBolts Bolts( string weapon ) => weapon switch
	{
		"mp_weapon_mastiff" => new( [new( 0, 0.15f ), new( 0, 0.3f ), new( 0, 0.6f ), new( 0, 1.2f ), new( 0, -0.3f ), new( 0, -0.6f ), new( 0, -1.2f ), new( 0, -0.15f )],
			new( 0.05f, 0.025f ), 0.5f, 3000, 0.09f, new( 0.65f, 0.85f ) ),
		"mp_weapon_shotgun_pistol" => new( [new( -0.2f, -0.4f ), new( -0.2f, 0.4f ), new( 0, 0 )], new( 0.05f, 0.025f ), 0.75f, 3000, 0.09f, new( 0.5f, 0.75f ) ),
		"mp_weapon_doubletake" => new( [new( 0, -0.25f ), new( 0, 0.25f ), new( 0, 0 )], default, 0.5f, 0, 0, default, [2] ),
		// Pilot launchers: the EPG, SMR and Cold War (pulse_lmg) keep their script's projectile_launch_speed and gravity;
		// Softball and MGL call FireWeaponGrenade (full gravity 1.0 by default); Archer and Thunderbolt fire at 1350 and 550.
		"mp_weapon_epg" => new( [], default, 0, 0, 0, default ),
		"mp_weapon_smr" => new( [], default, 0, 0, 0, default ),
		"mp_weapon_softball" => new( [], default, 0, 0, 1, default ),
		"mp_weapon_pulse_lmg" => new( [], default, 0, 0, 0, default ),
		"mp_weapon_mgl" => new( [], default, 0, 0, 1, default ),
		"mp_weapon_rocket_launcher" => new( [], default, 0, 1350, 0, default ),
		"mp_weapon_arc_launcher" => new( [], default, 0, 550, 0, default ),
		// Titan guns, at the speeds their vscripts give an NPC's shots: the Leadwall's fan (boltOffsets times 0.05 and a random
		// 1.2 to 1.7, halved aimed) with kv.gravity 0.4 and a 0.3 to 0.35 second life, the Splitter Rifle's TPAC_PROJECTILE_SPEED_NPC,
		// the 40mm's PROJECTILE_SPEED_40MM at the 0.6 an NPC fires it with and its 10 second life, and the railgun's
		// SNIPER_PROJECTILE_SPEED. The thermite launcher's projectile_launch_speed is in its script.
		"mp_titanweapon_leadwall" => new( [new( 0.2f, 0.8f ), new( 0.2f, -0.8f ), new( -0.2f, 0.65f ), new( -0.2f, -0.65f ), new( 0.2f, 0.2f ), new( 0.2f, -0.2f ),
			new( -0.2f, 0.2f ), new( -0.2f, -0.2f )], new( 0.0725f, 0.03625f ), 0, 4400, 0.4f, new( 0.3f, 0.35f ) ),
		"mp_titanweapon_particle_accelerator" => new( [], default, 0, 5000, 0, default ),
		"mp_titanweapon_sticky_40mm" => new( [], default, 0, 8000 * 0.6f, 0, new( 10, 10 ) ),
		"mp_titanweapon_sniper" => new( [], default, 0, 10000, 0, default ),
		// The thermite launcher's shell keeps its script's speed and drop, and bursts after METEOR_LIFE_TIME (1.2 seconds).
		"mp_titanweapon_meteor" => new( [], default, 0, 0, 0, new( 1.2f, 1.2f ) ),
		_ => null
	};

	sealed record PrimaryAttackOverride(
		bool RequireFullAdsToFire = false,
		string FireSound1P = null,
		string FireSound3P = null,
		string FlightSound = null,
		string ScriptTrailEffect = null );

	/// <summary>Declarative table for retail Squirrel primary-attack callbacks that augment WeaponData key-values.</summary>
	static readonly Dictionary<string, PrimaryAttackOverride> PrimaryAttackOverrides = new( StringComparer.OrdinalIgnoreCase )
	{
		// Retail mp_weapon_sniper.nut adds an ABSORIGIN_FOLLOW effect in addition to projectile_trail_effect_0.
		["OnWeaponPrimaryAttack_weapon_sniper"] = new( ScriptTrailEffect: "Rocket_Smoke_SMR_Glow" ),
		// Retail mp_weapon_rocket_launcher.nut requires zoomFrac >= 1 before launching.
		["OnWeaponPrimaryAttack_weapon_rocket_launcher"] = new( RequireFullAdsToFire: true ),
		// Retail mp_weapon_arc_launcher.nut requires zoomFrac >= 1 and emits fire/flight sounds in script.
		["OnWeaponPrimaryAttack_weapon_arc_launcher"] = new(
			RequireFullAdsToFire: true,
			FireSound1P: "Weapon_ArcLauncher_Fire_1P",
			FireSound3P: "Weapon_ArcLauncher_Fire_3P",
			FlightSound: "weapon_epg_projectile_loop" ),
	};

	/// <summary>
	/// Behaviour keys beyond the shared weapon data. Bolt weapons are the ones whose vscript fires bolts: the Kraber and Wingman
	/// Elite at bolt_speed with bolt_gravity_amount, the L-STAR at projectile_launch_speed with projectile_gravity_scale, and
	/// the fans above. The EVA-8's ShotgunBlast hits eight targets in its cone.
	/// </summary>
	static void ReadBehaviour( WeaponScriptData data, ScriptBlock block, Func<string, string> text, Func<string, float?> number, ScriptedBolts bolts, PrimaryAttackOverride primaryOverride )
	{
		float N( string key, float fallback = 0 ) => number( key ) ?? fallback;
		// Retail spread descriptors treat negative values (e.g. -1) as inherit fallback; explicit 0 remains 0.
		float S( string key, float fallback ) => number( key ) is { } v && v >= 0 ? Math.Clamp( v, 0, 180 ) : fallback;
		var hip = S( "spread_stand_hip", 5 );
		var airHip = S( "spread_air_hip", hip );
		data.Spreads = new( hip, S( "spread_stand_ads", hip ), S( "spread_crouch_hip", hip ), S( "spread_crouch_ads", hip ), airHip, S( "spread_air_ads", hip ) );
		data.SpreadRun = S( "spread_stand_hip_run", hip );
		data.SpreadSprint = S( "spread_stand_hip_sprint", data.SpreadRun );
		data.SpreadWallrunning = S( "spread_wallrunning", airHip * 0.9f );
		Stances Stance( string prefix ) => new( S( prefix + "stand_hip", 0 ), S( prefix + "stand_ads", 0 ), S( prefix + "crouch_hip", 0 ), S( prefix + "crouch_ads", 0 ),
			S( prefix + "air_hip", 0 ), S( prefix + "air_ads", 0 ) );
		data.SpreadKicks = Stance( "spread_kick_on_fire_" );
		data.SpreadMaxKicks = Stance( "spread_max_kick_" );
		data.Spread = hip;
		data.SpreadHeight = hip;
		data.SpreadDecayDelay = S( "spread_decay_delay", 0.1f );
		data.SpreadDecayRate = S( "spread_decay_rate", 5 );

		data.ZoomAngleShift = new Angles( N( "zoom_angle_shift_pitch" ), N( "zoom_angle_shift_yaw" ), 0 );
		data.HolsterTime = N( "holster_time" );
		data.HipNearDepth = new( N( "dof_nearDepthStart" ), N( "dof_nearDepthEnd" ) );
		data.AdsNearDepth = new( N( "dof_zoom_nearDepthStart", data.HipNearDepth.x ), N( "dof_zoom_nearDepthEnd", data.HipNearDepth.y ) );
		data.ZoomFov = N( "zoom_fov" );
		data.ZoomTimeIn = N( "zoom_time_in" );
		data.ZoomTimeOut = N( "zoom_time_out" );
		data.ZoomFovStart = N( "ads_fov_zoomfrac_start" );
		data.ZoomFovEnd = N( "ads_fov_zoomfrac_end", 1 );
		data.AdsMoveSpeed = N( "ads_move_speed_scale", 1 );
		static float F( string x ) => float.TryParse( x, NumberStyles.Float, CultureInfo.InvariantCulture, out var f ) && float.IsFinite( f ) ? f : 0;
		// Retail viewmodel_offset_* triplets are view-local (right, forward, up); engine view space is (forward, left, up).
		Vector3 V( string key ) => text( key )?.Split( ' ', StringSplitOptions.RemoveEmptyEntries ) is { Length: 3 } v ? new( F( v[1] ), -F( v[0] ), F( v[2] ) ) : default;
		data.ViewModelOffsetHip = V( "viewmodel_offset_hip" );
		data.ViewModelOffsetAds = V( "viewmodel_offset_ads" );
		data.AdsScope = text( "bodygroup_ads_scope_name" );
		data.AdsScopeSet = (int)N( "bodygroup_ads_scope_set" );
		data.AlternateAttackAnimation = Math.Clamp( (int)N( "anim_alt_idleAttack" ), 0, 2 );
		data.ZoomScopeStart = N( "zoom_scope_frac_start", 0.2f );
		data.ZoomScopeEnd = N( "zoom_scope_frac_end", 0.7f );
		data.ScopeReticle = ReadScopeReticle( text, number );
		data.ThreatScopeEnabled = N( "threat_scope_enabled" ) == 1;
		data.ThreatScopeZoomStart = N( "threat_scope_zoomfrac_start", 0 );
		data.ThreatScopeZoomEnd = N( "threat_scope_zoomfrac_end", 1 );
		data.ThreatScopeBoundsTag1 = text( "threat_scope_bounds_tagname1" );
		data.ThreatScopeBoundsTag2 = text( "threat_scope_bounds_tagname2" );
		data.ThreatScopeBoundsWidth = N( "threat_scope_bounds_width" );
		data.ThreatScopeBoundsHeight = N( "threat_scope_bounds_height" );
		// damage_headshot_scale is 1.5 where a script leaves it out, as client.dll's weapon settings table defaults it.
		data.HeadshotScale = N( "allow_headshots", 1 ) > 0 ? N( "damage_headshot_scale", 1.5f ) : 1;
		data.HeavyArmorScale = N( "damage_heavyarmor_nontitan_scale", 1 );
		if ( number( "damage_near_value_titanarmor" ) is float titan && number( "damage_near_value" ) is float near && near > 0 )
			data.TitanArmorScale = titan / near;
		data.TitanArmorCritRequired = N( "titanarmor_critical_hit_required" ) == 1;
		data.AmmoPerShot = Math.Max( 1, (int)N( "ammo_per_shot", 1 ) );
		data.RegenRate = N( "regen_ammo_refill_rate" );
		data.RegenDelay = N( "regen_ammo_refill_start_delay" );
		data.FireRateMax = N( "fire_rate_max" );
		data.FireRateSpeedup = N( "fire_rate_max_time_speedup" );
		data.FireRateCooldown = N( "fire_rate_max_time_cooldown" );
		data.FireRateUseAds = N( "fire_rate_max_use_ads" ) != 0;
		data.ChargeTime = N( "charge_time" );
		data.ChargeCooldownTime = N( "charge_cooldown_time" );
		data.ChargeCooldownDelay = N( "charge_cooldown_delay" );
		data.ChargeEndForcesFire = N( "charge_end_forces_fire" ) == 1;
		data.ChargeRequireInputHeld = N( "charge_require_input", 1 ) != 0;
		data.ChargeSound1p = text( "charge_sound_1p" );
		data.ChargeSound3p = text( "charge_sound_3p" );
		data.ChargeSoundStopWhenFull = N( "charge_sound_stop_when_full" ) == 1;
		data.ChargeSoundSeekToFraction = N( "charge_sound_seek_to_charge_fraction" ) == 1;
		data.ChargeDrainSound1p = text( "charge_drain_sound_1p" );
		data.ChargeDrainSound3p = text( "charge_drain_sound_3p" );
		data.ChargeDrainSoundStopWhenEmpty = N( "charge_drain_sound_stop_when_empty" ) == 1;
		data.ChargeDrainSoundSeekToFraction = N( "charge_drain_sound_seek_to_charge_fraction" ) == 1;
		data.ChargeEffect1p = text( "charge_effect_1p" );
		data.ChargeEffect3p = text( "charge_effect_3p" );
		data.ChargeEffectAttachment = text( "charge_effect_attachment" );
		data.FireDuration = N( "fire_duration" );
		data.CooldownTime = N( "cooldown_time" );
		data.AttackPressesAds = N( "attack_button_presses_ads" ) == 1;
		data.RequireFullAdsToFire = data.AttackPressesAds && primaryOverride?.RequireFullAdsToFire == true;
		data.PrimaryFireDoesNotBlockSprint = N( "primary_fire_does_not_block_sprint" ) == 1 || N( "allow_sprint_fire" ) == 1;
		data.CrosshairForceSprintFadeDisabled = N( "crosshair_force_sprint_fade_disabled" ) == 1;
		data.ExplosionRadius = N( "explosionradius" );
		data.ExplosionInnerRadius = N( "explosion_inner_radius" );
		data.ExplosionDamage = N( "explosion_damage" );
		data.ExplosionHeavyArmorDamage = N( "explosion_damage_heavy_armor" );
		data.ExplosionDamagesOwner = N( "explosion_damages_owner" ) == 1;
		data.ProjectileLifetime = N( "projectile_lifetime" );
		data.ProjectileRadius = N( "projectile_radius" );
		data.OwnerVelocityScale = N( "projectile_inherit_owner_velocity_scale" );
		data.PassThroughDepth = N( "pass_through_depth" );
		data.PassThroughScale = N( "pass_through_damage_preserved_scale" );
		data.TitanFarDamage = number( "damage_far_value_titanarmor" );
		data.ProjectilePitchOffset = N( "projectile_launch_pitch_offset" );
		data.ProjectileFlightSound = text( "projectile_flight_sound" ) is { Length: > 0 } flightSound ? flightSound : primaryOverride?.FlightSound;
		data.TracerEffect = text( "tracer_effect" );
		data.TracerEffectView = text( "tracer_effect_first_person" );
		data.DamageType = text( "damage_type" );
		data.OnWeaponPrimaryAttack = text( "OnWeaponPrimaryAttack" );
		// rechamber_time holds the Kraber's next shot past what its fire rate allows; BaseFireRate keeps the script's rate.
		data.RechamberTime = N( "rechamber_time" );
		if ( data.RechamberTime > 0 && data.CycleTime is { } cycle ) data.CycleTime = Math.Max( cycle, data.RechamberTime );

		data.BoltSpeed = bolts is { Speed: > 0 } ? bolts.Speed : number( "projectile_launch_speed" ) ?? number( "bolt_speed" ) ?? 0;
		data.BoltGravity = bolts is { Gravity: > 0 } ? bolts.Gravity
			: N( "bolt_gravity_enabled", 1 ) <= 0 ? 0
			: number( "projectile_gravity_scale" ) ?? number( "bolt_gravity_amount" ) ?? 0;
		data.BoltLifetime = bolts?.Lifetime ?? default;
		data.BoltOffsets = bolts?.Offsets ?? [];
		data.BoltReduced = bolts?.Reduced ?? [];
		data.BoltSpreadFraction = bolts is { SpreadFraction: var fraction } && fraction != default ? fraction : new( N( "bolt_spread_max" ), N( "bolt_spread_min" ) );
		data.NpcZoomFraction = bolts?.NpcZoom ?? 0;
		data.BoltTrail = text( "projectile_trail_effect_0" );
		data.ScriptTrailEffect = primaryOverride?.ScriptTrailEffect;
		var sizes = new List<Vector2> { new( 0, N( "bolt_hitsize" ) ) };
		foreach ( var stage in new[] { "grow1", "grow2" } )
			if ( number( $"bolt_hitsize_{stage}_time" ) is { } time ) sizes.Add( new( time, N( $"bolt_hitsize_{stage}_size" ) ) );
		if ( number( "bolt_hitsize_growfinal_size" ) is { } final ) sizes.Add( new( sizes[^1].x + N( "bolt_hitsize_growfinal_lerptime" ), final ) );
		data.BoltHitSize = [.. sizes];
		data.Blasts = data.ClassName == "mp_weapon_shotgun" ? 8 : 0;

		float K( string key, float fallback = 0 ) => N( "viewkick_" + key, fallback );
		if ( text( "viewkick_spring" ) is { Length: > 0 } spring )
			data.Kick = new ViewKick
			{
				Spring = spring,
				Base = new( K( "pitch_base" ), K( "yaw_base" ), K( "roll_base" ) ),
				Random = new( K( "pitch_random" ) * 0.5f, K( "yaw_random" ) * 0.5f, 0 ),
				Roll = new( K( "roll_randomMin" ), K( "roll_randomMax" ) ),
				YawInner = K( "yaw_random_innerexclude" ) * 0.5f,
				Soft = new( K( "pitch_softScale" ), K( "yaw_softScale" ), K( "roll_softScale" ) ),
				Hard = new( K( "pitch_hardScale" ), K( "yaw_hardScale" ), K( "roll_hardScale" ) ),
				PermBase = new( K( "perm_pitch_base" ), K( "perm_yaw_base" ) ),
				PermRandom = new( K( "perm_pitch_random" ) * 0.5f, K( "perm_yaw_random" ) * 0.5f ),
				PermInner = new( K( "perm_pitch_random_innerexclude" ) * 0.5f, K( "perm_yaw_random_innerexclude" ) * 0.5f ),
				HipWeapon = new( K( "hipfire_weaponFraction" ), K( "hipfire_weaponFraction_vmScale" ) ),
				AdsWeapon = new( K( "ads_weaponFraction" ), K( "ads_weaponFraction_vmScale" ) ),
				HipScale = new( K( "scale_min_hipfire", 1 ), K( "scale_max_hipfire", 1 ) ),
				AdsScale = new( K( "scale_min_ads", 1 ), K( "scale_max_ads", 1 ) ),
				HipFirstShot = number( "viewkick_scale_firstshot_hipfire" ),
				AdsFirstShot = number( "viewkick_scale_firstshot_ads" ),
				ValuePerShot = K( "scale_valuePerShot" ),
				ValueLerpStart = K( "scale_valueLerpStart" ),
				ValueLerpEnd = K( "scale_valueLerpEnd" ),
				ValueDecayDelay = K( "scale_valueDecayDelay" ),
				ValueDecayRate = K( "scale_valueDecayRate" ),
				DuckScale = K( "duck_scale", 1 ),
				AirScaleAds = K( "air_scale_ads", 1 ),
				MoveScale = K( "move_scale", 1 ),
			};

		// RUI_CrosshairData { DefaultArgs {...} Crosshair_1 { "ui" "ui/crosshair_tri" "base_spread" "0" } }: client.dll takes the
		// blocks after DefaultArgs in order, whatever they're named (the Flatline's is Crosshair_0), rui_crosshair_index picking one.
		var index = (int)N( "rui_crosshair_index" );
		data.RedCrosshairRange = N( "red_crosshair_range", 2000f );
		if ( N( "smart_ammo_search_distance" ) > 0 )
			data.SmartAmmo = new SmartAmmoSettings( N( "smart_ammo_search_angle", 1 ), N( "smart_ammo_search_distance" ), N( "smart_ammo_new_target_delay", 0.3f ),
				(int)N( "smart_ammo_max_targets", 5 ), (int)N( "smart_ammo_max_targeted_burst", -1 ), N( "smart_ammo_targeting_time_min", 0.5f ),
				N( "smart_ammo_targeting_time_max", 2 ), N( "smart_ammo_targeting_time_min_npc", -1 ), N( "smart_ammo_targeting_time_max_npc", -1 ),
				N( "smart_ammo_target_npc_lock_factor", 1 ), N( "smart_ammo_target_max_locks_normal", -1 ), N( "smart_ammo_unlock_debounce_time", 0.15f ),
				N( "smart_ammo_draw_acquisition_lines" ) == 1, text( "smart_ammo_target_confirmed_sound" ), text( "smart_ammo_target_confirming_sound" ),
				text( "smart_ammo_looping_sound_acquiring" ), text( "smart_ammo_looping_sound_locked" ) );
		if ( block.Blocks.TryGetValue( "RUI_CrosshairData", out var crosshairs )
			&& crosshairs.Order.Where( name => !name.Equals( "DefaultArgs", StringComparison.OrdinalIgnoreCase ) ).Skip( index ).FirstOrDefault() is { } crosshairName
			&& crosshairs.Blocks.GetValueOrDefault( crosshairName ) is { } crosshair )
		{
			data.Crosshair = crosshair.Values.GetValueOrDefault( "ui" );
			var firingSource = crosshair.Blocks.GetValueOrDefault( "Args" )?.Values.GetValueOrDefault( "isFiring" )
				?? crosshairs.Blocks.GetValueOrDefault( "DefaultArgs" )?.Values.GetValueOrDefault( "isFiring" );
			data.CrosshairTracksFiring = string.Equals( firingSource, "weapon_is_firing", StringComparison.OrdinalIgnoreCase );
			data.CrosshairSpread = float.TryParse( crosshair.Values.GetValueOrDefault( "base_spread" ), NumberStyles.Float, CultureInfo.InvariantCulture, out var spread ) ? spread : 0;
		}
	}

	static string ReadScopeReticle( Func<string, string> text, Func<string, float?> number )
	{
		var adsScopes = text( "bodygroup_ads_scope_name" )?.Equals( "ads_scopes", StringComparison.OrdinalIgnoreCase ) == true
			&& number( "bodygroup_ads_scope_set" ) == 3;
		if ( !adsScopes ) return null;
		for ( var i = 1; i <= 32; i++ )
			if ( text( $"bodygroup{i}_name" )?.Equals( "scope_dcom", StringComparison.OrdinalIgnoreCase ) == true && number( $"bodygroup{i}_set" ) == 1 )
				return "models/weapons/attachments/dcom_rifle_scope_crosshair";
		return null;
	}

	ScriptBlock _scriptBlock;
	Dictionary<string, string> _baseValues;
	string _className;
	ScriptBlock _burnMod;
	internal bool IsAmped { get; private set; }
	internal int AlternateAttackAnimation { get; private set; }
	internal int LifetimeShots { get; private set; }

	internal delegate bool ContentTextReader( string path, out string text );

	const int MaxBaseDepth = 8;

	internal static WeaponScriptData Read( VmtNode root, string path, ContentTextReader readText )
	{
		ScriptBlock block;
		if ( readText is not null && readText( path, out var text ) )
			block = LoadFile( path, text, readText, new HashSet<string>( StringComparer.OrdinalIgnoreCase ) );
		else if ( root is not null )
			block = ToBlock( root );
		else
			return null;

		var values = new Dictionary<string, string>( block.Values, StringComparer.OrdinalIgnoreCase );
		var mods = new ScriptBlock();
		if ( block.Blocks.TryGetValue( "Mods", out var rootMods ) ) mods.Merge( rootMods );
		if ( block.Blocks.TryGetValue( "MP_BASE", out var multiplayer ) )
		{
			foreach ( var (key, value) in multiplayer.Values )
				if ( !value.Equals( "<KEEP_DEFAULT>", StringComparison.OrdinalIgnoreCase ) )
					values[key] = value;
			if ( multiplayer.Blocks.TryGetValue( "Mods", out var mpMods ) )
				mods.Merge( mpMods );
			foreach ( var name in multiplayer.Order )
			{
				if ( name.Equals( "Mods", StringComparison.OrdinalIgnoreCase )
					|| name.Equals( "MP_BASE", StringComparison.OrdinalIgnoreCase )
					|| name.Equals( "SP_BASE", StringComparison.OrdinalIgnoreCase ) )
					continue;
				if ( !block.Blocks.TryGetValue( name, out var target ) )
				{
					target = new ScriptBlock();
					block.Blocks[name] = target;
					block.Order.Add( name );
				}
				target.Merge( multiplayer.Blocks[name], skipKeepDefault: true );
			}
		}

		var data = new WeaponScriptData
		{
			_scriptBlock = block,
			_burnMod = mods.Blocks.Values.FirstOrDefault( mod => mod.Values.GetValueOrDefault( "is_burn_mod" ) == "1" ),
			_baseValues = values,
			_className = System.IO.Path.GetFileNameWithoutExtension( path ),
		};
		foreach ( var id in WeaponModProfile.Supported )
		{
			if ( !mods.Blocks.TryGetValue( id, out var mod ) ) continue;
			if ( mod.Blocks.Count > 0 )
			{
				Log.Warning( $"R2: optional weapon mod '{id}' in '{path}' was excluded: nested mod blocks are not supported." );
				continue;
			}
			var overrides = new Dictionary<string, string>( mod.Values, StringComparer.OrdinalIgnoreCase );
			data.ModOverrides[id] = overrides;
			try
			{
				var candidate = new Dictionary<string, string>( values, StringComparer.OrdinalIgnoreCase );
				ApplyMod( id, overrides, candidate );
				if ( WeaponModProfile.IsOptic( id ) && !HasOpticDisplay( block, overrides, candidate ) ) continue;
				if ( id == "extended_ammo" && candidate.GetValueOrDefault( "ammo_no_remove_from_stockpile" ) == "1"
					&& EquivalentModValue( values.GetValueOrDefault( "ammo_clip_size" ), candidate.GetValueOrDefault( "ammo_clip_size" ) ) ) continue;
				if ( candidate.Any( pair => WeaponModProfile.OwnsEffectiveField( id, pair.Key.ToLowerInvariant() )
					&& !EquivalentModValue( values.GetValueOrDefault( pair.Key ), pair.Value ) ) )
					data.AvailableMods.Add( id );
			}
			catch ( InvalidDataException e )
			{
				Log.Warning( $"R2: optional weapon mod '{id}' in '{path}' was excluded: {e.Message}" );
			}
		}
		Populate( data, values, registerSoundRoles: true );
		return data;
	}

	// A bodygroup or zoom change alone leaves the stock reticle on the wrong surface.
	static bool HasOpticDisplay( ScriptBlock script, Dictionary<string, string> overrides, Dictionary<string, string> values )
	{
		if ( overrides.GetValueOrDefault( "bodygroup_ads_scope_set" ) is { } scope
			&& int.TryParse( scope, out var choice ) && choice > 0
			&& !string.IsNullOrWhiteSpace( values.GetValueOrDefault( "bodygroup_ads_scope_name" ) ) ) return true;

		foreach ( var (name, panel) in script.Blocks )
		{
			if ( !name.StartsWith( "UiData", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( !int.TryParse( name["UiData".Length..], out var slot ) ) continue;
			var key = $"ui{slot}_enable";
			if ( !overrides.ContainsKey( key ) || values.GetValueOrDefault( key ) != "1" ) continue;
			if ( string.IsNullOrWhiteSpace( panel.Values.GetValueOrDefault( "mesh" ) ) ) continue;
			if ( !string.IsNullOrWhiteSpace( panel.Values.GetValueOrDefault( "ui" ) ) ) return true;
		}
		return false;
	}

	static bool EquivalentModValue( string left, string right )
	{
		if ( left == right ) return true;
		return float.TryParse( left, NumberStyles.Float, CultureInfo.InvariantCulture, out var a )
			&& float.TryParse( right, NumberStyles.Float, CultureInfo.InvariantCulture, out var b ) && a == b;
	}

	/// <summary>Clones this mounted script in memory with the selected attachments applied, preserving mounted resource paths.</summary>
	internal WeaponScriptData CloneWithMods( IReadOnlyList<string> selected, bool amped )
	{
		if ( _scriptBlock is null || _baseValues is null ) return this;
		var clone = new WeaponScriptData
		{
			_scriptBlock = _scriptBlock,
			_burnMod = _burnMod,
			_baseValues = _baseValues,
			_className = _className,
			Icon = Icon,
			PrimaryAmmoResource = PrimaryAmmoResource,
			SecondaryAmmoResource = SecondaryAmmoResource,
		};
		foreach ( var (role, sound) in Sounds )
			clone.Sounds[role] = sound;
		foreach ( var (id, overrides) in ModOverrides )
			clone.ModOverrides[id] = overrides;
		clone.AvailableMods.AddRange( AvailableMods );
		clone.ApplyMods( selected, amped );
		return clone;
	}

	/// <summary>Applies the selected supported attachments (empty resets to the script's own values).</summary>
	internal void ApplyMods( IReadOnlyList<string> selected, bool amped = false )
	{
		var values = new Dictionary<string, string>( _baseValues, StringComparer.OrdinalIgnoreCase );
		if ( selected is { Count: > 0 } )
		{
			if ( selected.Count > WeaponModProfile.MaxOptics + WeaponModProfile.MaxPerks )
				throw new InvalidDataException( "A weapon supports one optic and at most two perks." );
			var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			var optics = 0;
			var perks = 0;
			foreach ( var id in selected )
			{
				if ( id is null || !WeaponModProfile.IsSupported( id ) || !seen.Add( id ) || !ModOverrides.ContainsKey( id ) )
					throw new InvalidDataException( $"Unsupported, missing or duplicate weapon mod: {id}" );
				if ( WeaponModProfile.IsOptic( id ) ) optics++;
				else perks++;
			}
			if ( optics > WeaponModProfile.MaxOptics || perks > WeaponModProfile.MaxPerks )
				throw new InvalidDataException( "A weapon supports one optic and at most two perks." );
			foreach ( var id in WeaponModProfile.Supported )
				if ( seen.Contains( id ) )
					ApplyMod( id, ModOverrides[id], values );
		}
		if ( amped && _burnMod is not null ) ApplyMod( "burn_mod", _burnMod.Values, values );
		Populate( this, values, registerSoundRoles: false );
	}

	static void ApplyMod( string id, Dictionary<string, string> mod, Dictionary<string, string> values )
	{
		foreach ( var (key, value) in mod )
		{
			if ( value.Equals( "<KEEP_DEFAULT>", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( !values.ContainsKey( key ) && (key.StartsWith( "reload_time_late", StringComparison.Ordinal )
				|| key.StartsWith( "reloadempty_time_late", StringComparison.Ordinal )) )
				continue;
			values[key] = ApplyModValue( values.GetValueOrDefault( key ), value, $"{id}/{key}" );
		}
	}

	/// <summary>Retail mod deltas: "*x" multiplies the script value, "++x" adds to it; plain values replace it.</summary>
	internal static string ApplyModValue( string original, string modifier, string context = "weapon mod" )
	{
		var text = modifier?.Trim() ?? throw new InvalidDataException( $"Missing value for {context}." );
		var multiply = text.StartsWith( '*' );
		var add = text.StartsWith( "++", StringComparison.Ordinal );
		if ( !multiply && !add )
		{
			if ( text.StartsWith( "--", StringComparison.Ordinal ) || text.StartsWith( '+' ) || text.StartsWith( '/' )
				|| text.StartsWith( '%' ) || text.StartsWith( '^' ) || text.StartsWith( '=' ) )
				throw new InvalidDataException( $"Unsupported operator in {context}: {text}" );
			return modifier;
		}
		var operandText = text[(multiply ? 1 : 2)..].Trim();
		if ( !float.TryParse( original, NumberStyles.Float, CultureInfo.InvariantCulture, out var baseline ) || !float.IsFinite( baseline )
			|| !float.TryParse( operandText, NumberStyles.Float, CultureInfo.InvariantCulture, out var operand ) || !float.IsFinite( operand ) )
			throw new InvalidDataException( $"Invalid numeric weapon mod in {context}: {original} -> {text}" );
		var result = multiply ? baseline * operand : baseline + operand;
		if ( !float.IsFinite( result ) ) throw new InvalidDataException( $"Non-finite weapon mod result in {context}." );
		return result.ToString( "R", CultureInfo.InvariantCulture );
	}

	static void Populate( WeaponScriptData data, Dictionary<string, string> values, bool registerSoundRoles = true )
	{
		static string Usable( string value ) => value is null || value.Equals( "<KEEP_DEFAULT>", StringComparison.OrdinalIgnoreCase ) ? null : value;
		string Text( string key ) => Usable( values.GetValueOrDefault( key ) );
		float? Number( string key ) => float.TryParse( Text( key ), NumberStyles.Float, CultureInfo.InvariantCulture, out var value ) && float.IsFinite( value ) ? value : null;
		string Model( string key ) => Text( key ) is { Length: > 0 } model ? ScriptManifest.ContentPath( model ).ToLowerInvariant() : null;

		var fireRate = Number( "fire_rate" );
		var category = Text( "menu_category" );
		var near = Number( "damage_near_distance" ) ?? 0;
		var far = Number( "damage_far_distance" ) ?? near;
		var averageSpread = Number( "proficiency_average_spreadscale" );
		var className = data._className;
		var bolts = Bolts( className );
		var primaryCallback = Text( "OnWeaponPrimaryAttack" );
		PrimaryAttackOverrides.TryGetValue( primaryCallback ?? "", out var primaryOverride );
		data.ClassName = className;
		data.IsAmped = Number( "is_burn_mod" ) == 1;
		data.LifetimeShots = (int)(Number( "lifetime_shots_default" ) ?? -1);
		data.ViewModel = Model( "viewmodel" );
		data.WorldModel = Model( "playermodel" );
		data.PrintName = Text( "printname" );
		data.SubClass = Text( "weaponSubClass" );
		data.HudIcon = Text( "hud_icon" ) is { } hudIcon && !string.IsNullOrWhiteSpace( hudIcon ) ? hudIcon.Trim() : null;
		data.ClipSize = (int)(Number( "ammo_clip_size" ) ?? -1);
		data.DefaultClip = Number( "ammo_default_total" ) is { } total ? (int)total : null;
		// Multiplayer pilot guns with a bottomless reserve (ammo_no_remove_from_stockpile 1) mount no ammo type; guns whose
		// scripts keep 0 (the launchers, the Charge Rifle, the Smart Pistol) spend the stockpile named after their script.
		data.PrimaryAmmo = className.StartsWith( "mp_weapon_", StringComparison.OrdinalIgnoreCase )
			&& Number( "ammo_stockpile_max" ) > 0 && Number( "ammo_no_remove_from_stockpile" ) != 1 ? className : null;
		data.StockpileMax = (int)(Number( "ammo_stockpile_max" ) ?? 0);
		data.PlayerDamage = Number( "damage_near_value" );
		data.NpcDamage = Number( "npc_damage_near_value" );
		data.BaseFireRate = fireRate ?? 0;
		data.CycleTime = fireRate > 0 ? 1 / fireRate : null;
		data.AmmoMinToFire = Math.Max( 1, (int)(Number( "ammo_min_to_fire" ) ?? 1) );
		data.Bullets = (int?)Number( "projectiles_per_shot" ) ?? ScriptedPellets( className );
		data.FullAuto = Text( "fire_mode" ) is { Length: > 0 } fireMode ? fireMode.Equals( "auto", StringComparison.OrdinalIgnoreCase ) : true;
		// HL2's buckets: sidearms, then automatics, then shotguns and sniper rifles, then the rest.
		data.Bucket = category switch { "pistol" or "handgun" => 1, "ar" or "smg" or "lmg" => 2, "shotgun" or "sniper" => 3, _ => 4 };
		data.ReloadTime = Number( "reload_time" );
		data.ReloadEmptyTime = Number( "reloadempty_time" );
		data.AllowEmptyClick = Number( "allow_empty_click" ) != 0;
		data.ReloadEnabled = Text( "reload_enabled" ) != "0";
		data.EmptyReloadOnly = Number( "empty_reload_only" ) == 1;
		data.SegmentedReload = Number( "reload_is_segmented" ) == 1;
		data.SegmentedReloadSize = Math.Clamp( (int)MathF.Round( Number( "ammo_size_segmented_reload" ) ?? 1 ), 1, 8 );
		data.ReloadSegmentLoop = Number( "reloadsegment_time_loop" ) ?? 0;
		data.ReloadSegmentEnd = Number( "reloadsegment_time_end" ) ?? 0;
		data.ReloadSegmentEmptyEnd = Number( "reloadsegmentempty_time_end" ) ?? data.ReloadSegmentEnd;
		data.ReloadLateTimes = Enumerable.Range( 1, 5 ).Select( i => Number( $"reload_time_late{i}" ) ?? 0 ).ToArray();
		data.ReloadEmptyLateTimes = Enumerable.Range( 1, 5 ).Select( i => Number( $"reloadempty_time_late{i}" ) ?? 0 ).ToArray();
		data.DeployTime = Number( "deploy_time" );
		data.NearDistance = near;
		data.FarDistance = far;
		data.VeryFarDistance = Number( "damage_very_far_distance" ) ?? far;
		data.FarDamage = Number( "damage_far_value" );
		data.VeryFarDamage = Number( "damage_very_far_value" );
		data.NpcFarDamage = Number( "npc_damage_far_value" );
		data.NpcVeryFarDamage = Number( "npc_damage_very_far_value" );
		data.BurstCount = (int)(Number( "burst_fire_count" ) ?? 0);
		data.BurstDelay = Number( "burst_fire_delay" ) ?? 0;
		data.NpcMinRange = Number( "npc_min_engage_range" ) ?? 0;
		data.NpcMaxRange = Number( "npc_max_engage_range" ) ?? Number( "npc_max_range" ) ?? 2000;
		data.NpcBurstMin = (int)(Number( "npc_min_burst" ) ?? 1);
		data.NpcBurstMax = (int)(Number( "npc_max_burst" ) ?? 1);
		data.NpcRestMin = Number( "npc_rest_time_between_bursts_min" ) ?? 0;
		data.NpcRestMax = Number( "npc_rest_time_between_bursts_max" ) ?? 0;
		// NPCs default to average proficiency, the middle of the script's five.
		data.NpcSpreadScale = averageSpread ?? 1;
		data.ProjectileModel = Model( "projectilemodel" );
		ReadBehaviour( data, data._scriptBlock, Text, Number, bolts, primaryOverride );
		// The iron sights and other parts the script shows or hides on its models; its Mods' overrides are attachments.
		// Numbered with gaps where one is commented out: the R-97 sets its iron sights as bodygroup7 and 8 after a disabled 6.
		data.BodyGroups.Clear();
		for ( var i = 1; i <= 32; i++ )
			if ( Text( $"bodygroup{i}_name" ) is { Length: > 0 } part )
				data.BodyGroups[part] = (int)(Number( $"bodygroup{i}_set" ) ?? 0);
		data.Sway = ViewModelSway.Settings.Read( Text, Number, "" );
		data.SwayZoomed = ViewModelSway.Settings.Read( Text, Number, "_zoomed" );
		data.SwayEnableZoomed = Number( "sway_enable_zoomed" ) is not 0;
		data.SprintCycleTime = Number( "sprintcycle_time" ) ?? 0;
		data.ImpactTable = Text( "impact_effect_table" );
		Fx Effect( string kind ) => new( Text( $"fx_{kind}_view" ), Text( $"fx_{kind}_world" ), Text( $"fx_{kind}_attach" ), Text( $"fx_{kind}_attach_scoped" ) );
		data.MuzzleFlash = Effect( "muzzle_flash" );
		data.ShellEject = Effect( "shell_eject" );
		data.MuzzleFlash2 = Effect( "muzzle_flash2" );
		data.ShellEject2 = Effect( "shell_eject2" );
		// Every UiDataN block, numbered as it likes: the Double Take's UiData1 is commented out, its screens are 2 and 4.
		data.AmmoCounters.Clear();
		foreach ( var name in data._scriptBlock.Order )
			// Scripts switch the optics' blocks off with an explicit 0; the P2016's have no key at all and are its screens.
			if ( name.StartsWith( "UiData", StringComparison.OrdinalIgnoreCase ) && data._scriptBlock.Blocks.TryGetValue( name, out var ui )
				&& int.TryParse( name["UiData".Length..], out var i ) && (Number( $"ui{i}_enable" ) ?? 1) == 1
				&& ui.Values.GetValueOrDefault( "ui" ) is { Length: > 0 } uiPath && ui.Values.GetValueOrDefault( "mesh" ) is { Length: > 0 } mesh )
				data.AmmoCounters.Add( new( uiPath, mesh, ui.Blocks.TryGetValue( "Args", out var args )
					? args.Values.ToDictionary( x => x.Key, x => x.Value.Trim( '"' ), StringComparer.OrdinalIgnoreCase ) : new( StringComparer.OrdinalIgnoreCase ) ) );

		data.SoundKeys.Clear();
		foreach ( var key in values.Keys )
			if ( (key.Contains( "sound", StringComparison.OrdinalIgnoreCase ) || key.Equals( "looping_sounds", StringComparison.OrdinalIgnoreCase )) && Text( key ) is { } value )
				data.SoundKeys[key] = value.Trim();
		if ( primaryOverride is not null )
		{
			if ( !string.IsNullOrWhiteSpace( primaryOverride.FireSound1P )
				&& string.IsNullOrWhiteSpace( data.SoundKeys.GetValueOrDefault( "fire_sound_1_player_1p" ) ) )
				data.SoundKeys["fire_sound_1_player_1p"] = primaryOverride.FireSound1P;
			if ( !string.IsNullOrWhiteSpace( primaryOverride.FireSound3P ) )
			{
				if ( string.IsNullOrWhiteSpace( data.SoundKeys.GetValueOrDefault( "fire_sound_1_player_3p" ) ) )
					data.SoundKeys["fire_sound_1_player_3p"] = primaryOverride.FireSound3P;
				if ( string.IsNullOrWhiteSpace( data.SoundKeys.GetValueOrDefault( "fire_sound_1_npc" ) ) )
					data.SoundKeys["fire_sound_1_npc"] = primaryOverride.FireSound3P;
			}
		}

		// Premixed fallbacks for whatever plays the roles by name; Firearm plays the keys above voice by voice instead.
		// A looping gun's shot is its burst start, otherwise both fire sounds: the shot and its tail.
		data.SoundEvents.Clear();
		string[] Events( params string[] keys ) => keys.Select( key => data.SoundKeys.GetValueOrDefault( key ) ).Where( x => !string.IsNullOrWhiteSpace( x ) ).Distinct( StringComparer.OrdinalIgnoreCase ).ToArray();
		var looping = Number( "looping_sounds" ) == 1;
		var shot = looping ? Events( "burst_or_looping_fire_sound_start_1p" ) : [];
		if ( shot.Length == 0 ) shot = Events( "fire_sound_1_player_1p", "fire_sound_2_player_1p" );
		var npc = looping ? Events( "burst_or_looping_fire_sound_start_npc", "burst_or_looping_fire_sound_start_3p" ) : Events( "fire_sound_1_npc", "fire_sound_2_npc" );
		if ( npc.Length == 0 ) npc = looping ? Events( "burst_or_looping_fire_sound_start_1p" ) : Events( "fire_sound_1_player_3p", "fire_sound_2_player_3p" );
		foreach ( var (role, events) in new[] { ("single_shot", shot), ("single_shot_npc", npc), ("empty", data.AllowEmptyClick ? Events( "sound_dryfire" ) : Array.Empty<string>()) } )
		{
			if ( events.Length == 0 ) continue;
			data.SoundEvents[role] = events;
			if ( registerSoundRoles )
				data.Sounds.TryAdd( role, $"{data.ClassName}.{role}" );
		}
	}

	sealed class ScriptBlock
	{
		internal Dictionary<string, string> Values { get; } = new( StringComparer.OrdinalIgnoreCase );
		internal Dictionary<string, ScriptBlock> Blocks { get; } = new( StringComparer.OrdinalIgnoreCase );
		internal List<string> Order { get; } = [];

		internal void Merge( ScriptBlock other, bool skipKeepDefault = false )
		{
			foreach ( var (key, value) in other.Values )
				if ( !skipKeepDefault || !value.Equals( "<KEEP_DEFAULT>", StringComparison.OrdinalIgnoreCase ) )
					Values[key] = value;
			foreach ( var name in other.Order )
			{
				if ( !Blocks.TryGetValue( name, out var block ) )
				{
					block = new ScriptBlock();
					Blocks[name] = block;
					Order.Add( name );
				}
				block.Merge( other.Blocks[name], skipKeepDefault );
			}
		}
	}

	static ScriptBlock ToBlock( VmtNode node )
	{
		var block = new ScriptBlock();
		foreach ( var child in node.Children )
		{
			if ( !child.IsBlock )
			{
				block.Values[child.Name] = child.Value;
				continue;
			}
			if ( !block.Blocks.TryGetValue( child.Name, out var existing ) )
			{
				existing = new ScriptBlock();
				block.Blocks[child.Name] = existing;
				block.Order.Add( child.Name );
			}
			existing.Merge( ToBlock( child ) );
		}
		return block;
	}

	static ScriptBlock LoadFile( string path, string text, ContentTextReader readText, HashSet<string> active )
	{
		if ( active.Count >= MaxBaseDepth || !active.Add( path ) )
			throw new InvalidDataException( $"Cyclic or excessively nested weapon #base chain: {path}" );
		try
		{
			var (cleaned, bases) = ExtractBases( text.Trim( '\uFEFF', '\0' ), path );
			var root = WeaponScript.Parse( cleaned, path, resolveCondition: WeaponScript.RespawnCondition )
				?? throw new InvalidDataException( $"Expected WeaponData block: {path}" );
			var block = new ScriptBlock();
			foreach ( var reference in bases )
			{
				var basePath = ResolveBasePath( reference );
				if ( readText is null || !readText( basePath, out var baseText ) )
					throw new InvalidDataException( $"Missing weapon #base script: {basePath}" );
				block.Merge( LoadFile( basePath, baseText, readText, active ) );
			}
			block.Merge( ToBlock( root ) );
			return block;
		}
		finally { active.Remove( path ); }
	}

	static string ResolveBasePath( string reference )
	{
		reference = reference.Trim().Replace( '\\', '/' );
		if ( reference.Length == 0 || reference.StartsWith( '/' ) || reference.Contains( ':' ) || reference.Contains( '\0' ) )
			throw new InvalidDataException( $"Invalid weapon #base path: {reference}" );
		var segments = reference.Split( '/', StringSplitOptions.RemoveEmptyEntries );
		if ( segments.Length == 0 || segments.Any( segment => segment is ".." or "." ) )
			throw new InvalidDataException( $"Invalid weapon #base path: {reference}" );
		var path = string.Join( '/', segments );
		return path.StartsWith( "scripts/weapons/", StringComparison.OrdinalIgnoreCase ) ? path : $"scripts/weapons/{path}";
	}

	// Top-level #base "file" [$COND] directives: evaluate conditions, record active names, and blank directives and block comments.
	static (string Text, List<string> Bases) ExtractBases( string text, string path )
	{
		var bases = new List<string>();
		var cleaned = new StringBuilder( text.Length );
		var depth = 0;
		var line = 1;
		var i = 0;
		while ( i < text.Length )
		{
			var c = text[i];
			if ( c == '/' && i + 1 < text.Length && text[i + 1] == '/' )
			{
				var end = text.IndexOfAny( ['\r', '\n'], i );
				if ( end < 0 ) end = text.Length;
				cleaned.Append( text, i, end - i );
				i = end;
				continue;
			}
			if ( c == '/' && i + 1 < text.Length && text[i + 1] == '*' )
			{
				var end = text.IndexOf( "*/", i + 2, StringComparison.Ordinal );
				if ( end < 0 ) throw new InvalidDataException( "Unclosed weapon script comment." );
				end += 2;
				for ( var p = i; p < end; p++ )
				{
					if ( text[p] == '\n' ) line++;
					cleaned.Append( (text[p] is '\r' or '\n') ? text[p] : ' ' );
				}
				i = end;
				continue;
			}
			if ( c == '"' )
			{
				var end = text.IndexOf( '"', i + 1 );
				if ( end < 0 ) throw new InvalidDataException( "Unclosed weapon script string." );
				end++;
				for ( var p = i; p < end; p++ )
					if ( text[p] == '\n' ) line++;
				cleaned.Append( text, i, end - i );
				i = end;
				continue;
			}
			if ( c == '{' ) { depth++; cleaned.Append( c ); i++; continue; }
			if ( c == '}' ) { depth = Math.Max( 0, depth - 1 ); cleaned.Append( c ); i++; continue; }
			if ( depth == 0 && c == '#' )
			{
				var end = i + 1;
				while ( end < text.Length && !char.IsWhiteSpace( text[end] ) && text[end] is not ('"' or '{' or '}') ) end++;
				if ( text[i..end].Equals( "#base", StringComparison.OrdinalIgnoreCase ) )
				{
					var cursor = end;
					while ( cursor < text.Length && char.IsWhiteSpace( text[cursor] ) ) cursor++;
					string reference;
					if ( cursor < text.Length && text[cursor] == '"' )
					{
						var close = text.IndexOf( '"', cursor + 1 );
						if ( close < 0 ) throw new InvalidDataException( "Unterminated weapon #base path." );
						reference = text[(cursor + 1)..close];
						cursor = close + 1;
					}
					else
					{
						var start = cursor;
						while ( cursor < text.Length && !char.IsWhiteSpace( text[cursor] ) && text[cursor] is not ('[' or '{' or '}' or '"') )
						{
							if ( text[cursor] == '/' && cursor + 1 < text.Length && text[cursor + 1] is '/' or '*' )
								break;
							cursor++;
						}
						reference = text[start..cursor];
					}
					if ( string.IsNullOrWhiteSpace( reference ) )
						throw new InvalidDataException( "Empty weapon #base path." );
					var enabled = true;
					var condLine = line;
					for ( var p = i; p < cursor; p++ )
						if ( text[p] == '\n' ) condLine++;
					while ( true )
					{
						var condStart = cursor;
						var scanLine = condLine;
						while ( condStart < text.Length && char.IsWhiteSpace( text[condStart] ) )
						{
							if ( text[condStart] == '\n' ) scanLine++;
							condStart++;
						}
						if ( condStart >= text.Length || text[condStart] != '[' ) break;
						var condClose = text.IndexOf( ']', condStart + 1 );
						if ( condClose < 0 ) throw new InvalidDataException( "Unterminated weapon #base condition." );
						var expr = text[(condStart + 1)..condClose];
						enabled &= VmtFile.EvaluateCondition( expr, path, scanLine, WeaponScript.RespawnCondition );
						for ( var p = condStart; p <= condClose; p++ )
							if ( text[p] == '\n' ) scanLine++;
						condLine = scanLine;
						cursor = condClose + 1;
					}
					if ( enabled ) bases.Add( reference );
					for ( var p = i; p < cursor; p++ )
					{
						if ( text[p] == '\n' ) line++;
						cleaned.Append( (text[p] is '\r' or '\n') ? text[p] : ' ' );
					}
					i = cursor;
					continue;
				}
			}
			if ( c == '\n' ) line++;
			cleaned.Append( c );
			i++;
		}
		return (cleaned.ToString(), bases);
	}
}
