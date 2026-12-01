using System;
using System.Globalization;

namespace Source1.R2;

/// <summary>
/// A Titanfall 2 weapon script (scripts/weapons/mp_weapon_*.txt) as the campaign reads it: the root keys, overridden by
/// the SP_BASE block (MP_BASE is multiplayer's), "&lt;KEEP_DEFAULT&gt;" meaning the root's value. Besides the shared weapon
/// data it carries what Respawn's guns add: damage falloff, hip spread and its kick, burst fire and the NPC usage keys.
/// </summary>
internal sealed class WeaponScriptData : SourceModelWeaponData
{
	public string SubClass { get; set; }
	public float? ReloadTime { get; set; }
	public float? ReloadEmptyTime { get; set; }
	/// <summary>The L-STAR only reloads once empty; the Mastiff loads a shell at a time.</summary>
	public bool EmptyReloadOnly { get; set; }
	public bool SegmentedReload { get; set; }
	/// <summary>The most a pilot gun's own stockpile holds (ammo_stockpile_max); 0 when its reserve is bottomless.</summary>
	public int StockpileMax { get; set; }
	/// <summary>A segmented reload's reload_time loads its first round; each round after takes this.</summary>
	public float ReloadSegmentLoop { get; set; }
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
	/// <summary>What each shot adds to the spread by stance (spread_kick_on_fire_*), and its ceiling (spread_max_kick_*).</summary>
	public Stances SpreadKicks { get; set; }
	public Stances SpreadMaxKicks { get; set; }

	/// <summary>Aiming down the sights: the view's field of view on Titanfall's 70 degree lens, and the seconds in and out.</summary>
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
	public float ZoomScopeStart { get; set; }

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
	/// <summary>The L-STAR cools: its clip refills at this many rounds a second once it has rested for the delay.</summary>
	public float RegenRate { get; set; }
	public float RegenDelay { get; set; }
	/// <summary>The Devotion spins up from fire_rate to fire_rate_max over the speed-up time, and back down over the cooldown.</summary>
	public float FireRateMax { get; set; }
	public float FireRateSpeedup { get; set; }
	public float FireRateCooldown { get; set; }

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

	/// <summary>The EVA-8's ShotgunBlast: how many targets one shot can hit in its cone.</summary>
	public int Blasts { get; set; }

	public ViewKick Kick { get; set; }

	/// <summary>The RUI crosshair (ui/crosshair_*) and the degrees it adds to the spread it shows.</summary>
	public string Crosshair { get; set; }
	public float CrosshairSpread { get; set; }
	/// <summary>How far away an enemy under the crosshair turns it the enemy colour (red_crosshair_range).</summary>
	public float RedCrosshairRange { get; set; }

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

	/// <summary>
	/// Behaviour keys beyond the shared weapon data. Bolt weapons are the ones whose vscript fires bolts: the Kraber and Wingman
	/// Elite at bolt_speed with bolt_gravity_amount, the L-STAR at projectile_launch_speed (FireGenericBoltWithDrop's speed
	/// scale of 1) with full gravity scaled by projectile_gravity_scale, and the fans above. The EVA-8's ShotgunBlast hits
	/// eight targets in its cone.
	/// </summary>
	static void ReadBehaviour( WeaponScriptData data, VmtNode root, Func<string, string> text, Func<string, float?> number, ScriptedBolts bolts )
	{
		float N( string key, float fallback = 0 ) => number( key ) ?? fallback;
		var hip = N( "spread_stand_hip" );
		data.Spreads = new( hip, N( "spread_stand_ads" ), N( "spread_crouch_hip", hip ), N( "spread_crouch_ads" ), N( "spread_air_hip", hip ), N( "spread_air_ads" ) );
		data.SpreadRun = N( "spread_stand_hip_run", hip );
		data.SpreadSprint = N( "spread_stand_hip_sprint", data.SpreadRun );
		Stances Stance( string prefix ) => new( N( prefix + "stand_hip" ), N( prefix + "stand_ads" ), N( prefix + "crouch_hip" ), N( prefix + "crouch_ads" ),
			N( prefix + "air_hip" ), N( prefix + "air_ads" ) );
		data.SpreadKicks = Stance( "spread_kick_on_fire_" );
		data.SpreadMaxKicks = Stance( "spread_max_kick_" );

		data.ZoomFov = N( "zoom_fov" );
		data.ZoomTimeIn = N( "zoom_time_in" );
		data.ZoomTimeOut = N( "zoom_time_out" );
		data.ZoomFovStart = N( "ads_fov_zoomfrac_start" );
		data.ZoomFovEnd = N( "ads_fov_zoomfrac_end", 1 );
		data.AdsMoveSpeed = N( "ads_move_speed_scale", 1 );
		static float F( string x ) => float.TryParse( x, NumberStyles.Float, CultureInfo.InvariantCulture, out var f ) && float.IsFinite( f ) ? f : 0;
		Vector3 V( string key ) => text( key )?.Split( ' ', StringSplitOptions.RemoveEmptyEntries ) is { Length: 3 } v ? new( F( v[0] ), F( v[1] ), F( v[2] ) ) : default;
		data.ViewModelOffsetHip = V( "viewmodel_offset_hip" );
		data.ViewModelOffsetAds = V( "viewmodel_offset_ads" );
		data.AdsScope = text( "bodygroup_ads_scope_name" );
		data.AdsScopeSet = (int)N( "bodygroup_ads_scope_set" );
		data.ZoomScopeStart = N( "zoom_scope_frac_start" );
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
		// rechamber_time holds the Kraber's next shot past what its fire rate allows.
		if ( number( "rechamber_time" ) is > 0 and { } rechamber && data.CycleTime is { } cycle ) data.CycleTime = Math.Max( cycle, rechamber );

		data.BoltSpeed = bolts is { Speed: > 0 } ? bolts.Speed * N( "projectile_launch_speed", 1 ) : number( "bolt_speed" ) ?? N( "projectile_launch_speed" );
		data.BoltGravity = bolts is { Gravity: > 0 } ? bolts.Gravity : number( "bolt_gravity_amount" ) ?? N( "projectile_gravity_scale", 1 );
		if ( N( "bolt_gravity_enabled", 1 ) <= 0 ) data.BoltGravity = 0;
		data.BoltLifetime = bolts?.Lifetime ?? default;
		data.BoltOffsets = bolts?.Offsets ?? [];
		data.BoltReduced = bolts?.Reduced ?? [];
		data.BoltSpreadFraction = bolts is { SpreadFraction: var fraction } && fraction != default ? fraction : new( N( "bolt_spread_max" ), N( "bolt_spread_min" ) );
		data.NpcZoomFraction = bolts?.NpcZoom ?? 0;
		data.BoltTrail = text( "projectile_trail_effect_0" );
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
				Random = new( K( "pitch_random" ), K( "yaw_random" ), 0 ),
				Roll = new( K( "roll_randomMin" ), K( "roll_randomMax" ) ),
				YawInner = K( "yaw_random_innerexclude" ),
				Soft = new( K( "pitch_softScale", 1 ), K( "yaw_softScale", 1 ), K( "roll_softScale", 1 ) ),
				Hard = new( K( "pitch_hardScale", 1 ), K( "yaw_hardScale", 1 ), K( "roll_hardScale", 1 ) ),
				PermBase = new( K( "perm_pitch_base" ), K( "perm_yaw_base" ) ),
				PermRandom = new( K( "perm_pitch_random" ), K( "perm_yaw_random" ) ),
				PermInner = new( K( "perm_pitch_random_innerexclude" ), K( "perm_yaw_random_innerexclude" ) ),
				HipWeapon = new( K( "hipfire_weaponFraction" ), K( "hipfire_weaponFraction_vmScale", 1 ) ),
				AdsWeapon = new( K( "ads_weaponFraction" ), K( "ads_weaponFraction_vmScale", 1 ) ),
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
		var crosshairs = root.Children.FirstOrDefault( x => x.IsBlock && x.Name.Equals( "RUI_CrosshairData", StringComparison.OrdinalIgnoreCase ) );
		var index = (int)N( "rui_crosshair_index" );
		data.RedCrosshairRange = N( "red_crosshair_range" );
		if ( N( "smart_ammo_search_distance" ) > 0 )
			data.SmartAmmo = new SmartAmmoSettings( N( "smart_ammo_search_angle", 1 ), N( "smart_ammo_search_distance" ), N( "smart_ammo_new_target_delay", 0.3f ),
				(int)N( "smart_ammo_max_targets", 5 ), (int)N( "smart_ammo_max_targeted_burst", -1 ), N( "smart_ammo_targeting_time_min", 0.5f ),
				N( "smart_ammo_targeting_time_max", 2 ), N( "smart_ammo_targeting_time_min_npc", -1 ), N( "smart_ammo_targeting_time_max_npc", -1 ),
				N( "smart_ammo_target_npc_lock_factor", 1 ), N( "smart_ammo_target_max_locks_normal", -1 ), N( "smart_ammo_unlock_debounce_time", 0.15f ),
				N( "smart_ammo_draw_acquisition_lines" ) == 1, text( "smart_ammo_target_confirmed_sound" ), text( "smart_ammo_target_confirming_sound" ),
				text( "smart_ammo_looping_sound_acquiring" ), text( "smart_ammo_looping_sound_locked" ) );
		if ( crosshairs?.Children.Where( x => x.IsBlock && !x.Name.Equals( "DefaultArgs", StringComparison.OrdinalIgnoreCase ) ).ElementAtOrDefault( index ) is { } crosshair )
		{
			data.Crosshair = crosshair.Values.GetValueOrDefault( "ui" );
			data.CrosshairSpread = float.TryParse( crosshair.Values.GetValueOrDefault( "base_spread" ), NumberStyles.Float, CultureInfo.InvariantCulture, out var spread ) ? spread : 0;
		}
	}

	internal static WeaponScriptData Read( VmtNode root, string path )
	{
		var sp = root.Children.FirstOrDefault( x => x.IsBlock && x.Name.Equals( "SP_BASE", StringComparison.OrdinalIgnoreCase ) );
		static string Usable( string value ) => value is null || value.Equals( "<KEEP_DEFAULT>", StringComparison.OrdinalIgnoreCase ) ? null : value;
		string Text( string key ) => Usable( sp?.Values.GetValueOrDefault( key ) ) ?? Usable( root.Values.GetValueOrDefault( key ) );
		float? Number( string key ) => float.TryParse( Text( key ), NumberStyles.Float, CultureInfo.InvariantCulture, out var value ) && float.IsFinite( value ) ? value : null;
		string Model( string key ) => Text( key ) is { Length: > 0 } model ? ScriptManifest.ContentPath( model ).ToLowerInvariant() : null;

		var fireRate = Number( "fire_rate" );
		var category = Text( "menu_category" );
		var near = Number( "damage_near_distance" ) ?? 0;
		var far = Number( "damage_far_distance" ) ?? near;
		var averageSpread = Number( "proficiency_average_spreadscale" );
		var hip = Number( "spread_stand_hip" ) ?? 0;
		var bolts = Bolts( System.IO.Path.GetFileNameWithoutExtension( path ) );
		var data = new WeaponScriptData
		{
			ClassName = System.IO.Path.GetFileNameWithoutExtension( path ),
			ViewModel = Model( "viewmodel" ),
			WorldModel = Model( "playermodel" ),
			PrintName = Text( "printname" ),
			SubClass = Text( "weaponSubClass" ),
			ClipSize = (int)(Number( "ammo_clip_size" ) ?? -1),
			DefaultClip = Number( "ammo_default_total" ) is { } total ? (int)total : null,
			// A campaign pilot gun spends its own stockpile (SP_BASE's ammo_no_remove_from_stockpile 0), named after its script;
			// titan guns and the L-STAR never draw on theirs, so they get no ammo type: a bottomless reserve.
			PrimaryAmmo = System.IO.Path.GetFileName( path ).StartsWith( "mp_weapon_", StringComparison.OrdinalIgnoreCase ) && Number( "ammo_clip_size" ) > 0
				&& Number( "ammo_stockpile_max" ) > 0 && (sp is null || Number( "ammo_no_remove_from_stockpile" ) != 1) ? System.IO.Path.GetFileNameWithoutExtension( path ) : null,
			StockpileMax = (int)(Number( "ammo_stockpile_max" ) ?? 0),
			PlayerDamage = Number( "damage_near_value" ),
			NpcDamage = Number( "npc_damage_near_value" ),
			CycleTime = fireRate > 0 ? 1 / fireRate : null,
			Bullets = (int?)Number( "projectiles_per_shot" ) ?? ScriptedPellets( System.IO.Path.GetFileNameWithoutExtension( path ) ),
			FullAuto = Text( "fire_mode" )?.Equals( "auto", StringComparison.OrdinalIgnoreCase ),
			// HL2's buckets: sidearms, then automatics, then shotguns and sniper rifles, then the rest.
			Bucket = category switch { "pistol" or "handgun" => 1, "ar" or "smg" or "lmg" => 2, "shotgun" or "sniper" => 3, _ => 4 },
			ReloadTime = Number( "reload_time" ),
			ReloadEmptyTime = Number( "reloadempty_time" ),
			EmptyReloadOnly = Number( "empty_reload_only" ) == 1,
			SegmentedReload = Number( "reload_is_segmented" ) == 1,
			ReloadSegmentLoop = Number( "reloadsegment_time_loop" ) ?? 0,
			DeployTime = Number( "deploy_time" ),
			NearDistance = near,
			FarDistance = far,
			VeryFarDistance = Number( "damage_very_far_distance" ) ?? far,
			FarDamage = Number( "damage_far_value" ),
			VeryFarDamage = Number( "damage_very_far_value" ),
			NpcFarDamage = Number( "npc_damage_far_value" ),
			NpcVeryFarDamage = Number( "npc_damage_very_far_value" ),
			Spread = hip,
			SpreadHeight = hip,
			SpreadDecayDelay = Number( "spread_decay_delay" ) ?? 0,
			SpreadDecayRate = Number( "spread_decay_rate" ) ?? 0,
			BurstCount = (int)(Number( "burst_fire_count" ) ?? 0),
			BurstDelay = Number( "burst_fire_delay" ) ?? 0,
			NpcMinRange = Number( "npc_min_engage_range" ) ?? 0,
			NpcMaxRange = Number( "npc_max_engage_range" ) ?? Number( "npc_max_range" ) ?? 2000,
			NpcBurstMin = (int)(Number( "npc_min_burst" ) ?? 1),
			NpcBurstMax = (int)(Number( "npc_max_burst" ) ?? 1),
			NpcRestMin = Number( "npc_rest_time_between_bursts_min" ) ?? 0,
			NpcRestMax = Number( "npc_rest_time_between_bursts_max" ) ?? 0,
			// NPCs default to average proficiency, the middle of the script's five.
			NpcSpreadScale = averageSpread ?? 1,
		};
		ReadBehaviour( data, root, Text, Number, bolts );
		// The iron sights and other parts the script shows or hides on its models; its Mods' overrides are attachments.
		// Numbered with gaps where one is commented out: the R-97 sets its iron sights as bodygroup7 and 8 after a disabled 6.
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
		foreach ( var ui in root.Children.Where( x => x.IsBlock && x.Name.StartsWith( "UiData", StringComparison.OrdinalIgnoreCase ) ) )
			// Scripts switch the optics' blocks off with an explicit 0; the P2016's have no key at all and are its screens.
			if ( int.TryParse( ui.Name["UiData".Length..], out var i ) && (Number( $"ui{i}_enable" ) ?? 1) == 1 && ui.Values.GetValueOrDefault( "ui" ) is { Length: > 0 }
				&& ui.Values.GetValueOrDefault( "mesh" ) is { Length: > 0 } mesh )
				data.AmmoCounters.Add( new( ui.Values["ui"], mesh, ui.Children.FirstOrDefault( x => x.IsBlock && x.Name.Equals( "Args", StringComparison.OrdinalIgnoreCase ) )?.Values
					.ToDictionary( x => x.Key, x => x.Value.Trim( '"' ), StringComparer.OrdinalIgnoreCase ) ?? new( StringComparer.OrdinalIgnoreCase ) ) );

		foreach ( var key in root.Values.Keys.Concat( sp?.Values.Keys ?? [] ) )
			if ( (key.Contains( "sound", StringComparison.OrdinalIgnoreCase ) || key.Equals( "looping_sounds", StringComparison.OrdinalIgnoreCase )) && Text( key ) is { } value )
				data.SoundKeys[key] = value.Trim();

		// Premixed fallbacks for whatever plays the roles by name; Firearm plays the keys above voice by voice instead.
		// A looping gun's shot is its burst start, otherwise both fire sounds: the shot and its tail.
		string[] Events( params string[] keys ) => keys.Select( Text ).Where( x => !string.IsNullOrWhiteSpace( x ) ).Distinct( StringComparer.OrdinalIgnoreCase ).ToArray();
		var looping = Number( "looping_sounds" ) == 1;
		var shot = looping ? Events( "burst_or_looping_fire_sound_start_1p" ) : [];
		if ( shot.Length == 0 ) shot = Events( "fire_sound_1_player_1p", "fire_sound_2_player_1p" );
		var npc = looping ? Events( "burst_or_looping_fire_sound_start_npc", "burst_or_looping_fire_sound_start_3p" ) : Events( "fire_sound_1_npc", "fire_sound_2_npc" );
		if ( npc.Length == 0 ) npc = looping ? Events( "burst_or_looping_fire_sound_start_1p" ) : Events( "fire_sound_1_player_3p", "fire_sound_2_player_3p" );
		foreach ( var (role, events) in new[] { ("single_shot", shot), ("single_shot_npc", npc), ("empty", Events( "sound_dryfire" )) } )
		{
			if ( events.Length == 0 ) continue;
			data.SoundEvents[role] = events;
			data.Sounds[role] = $"{data.ClassName}.{role}";
		}
		return data;
	}
}
