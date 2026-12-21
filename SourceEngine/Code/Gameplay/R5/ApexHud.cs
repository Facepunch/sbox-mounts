using System;

namespace Source1.R5;

/// <summary>
/// Apex Legends in-game HUD driven by RUI update routines from <see cref="ApexHudRuiCode"/>
/// (<see cref="ApexHudRuiCode"/>) and authentic <c>ui(01).rpak</c> <c>ui</c> v43 layouts, <c>uiia</c> v2 textures,
/// and <c>font</c> v12 SDF glyphs rendered via <see cref="ApexRuiRenderer"/>:
/// - <c>survival_player_hud_v2</c> (bottom-left player unitframe: HP, segmented Evo shield, Legend portrait, equipment)
/// - <c>weapon_hud_v2</c> (bottom-right weapon card: weapon icon, clip/reserve ammo, ammo icon, attachments, firemode)
/// - <c>tactical_ability_hud</c> (bottom-center tactical icon, charge wipe &amp; cooldown)
/// - <c>ultimate_ability_hud</c> (bottom-center ultimate icon, charge fill &amp; percentage)
/// - <c>survival_dpad_hud_v2</c> (bottom-center smart heal &amp; ordnance quick slots)
/// - <c>compass_flat</c> (top-center live heading compass &amp; degree readout)
/// - <c>health_use_progress</c> (center active heal / shield battery progress bar)
/// </summary>
[Title( "Apex Legends RUI HUD" ), Category( "Source 1" )]
public sealed class ApexPlayerHud : Component
{
	[ConVar( "apex_hud", Help = "Enable the real Apex Legends RUI HUD overlay." )]
	public static bool HudEnabled { get; set; } = false;

	private static ApexAssets Assets => (Sandbox.Mounting.Directory.Get( "r5" ) as ApexMount)?.Assets;

	private readonly ApexRuiVm _vm = new();
	private ApexRuiState _playerHud;
	private ApexRuiState _weaponHud;
	private ApexRuiState _tacticalHud;
	private ApexRuiState _ultimateHud;
	private ApexRuiState _dpadHud;
	private ApexRuiState _compassHud;
	private ApexRuiState _healHud;
	private bool _initialized;

	private static ApexRuiState LoadHudRui( string name )
	{
		var asset = Assets?.GetRui( name );
		return asset is not null ? new ApexRuiState( asset ) : null;
	}

	private void EnsureInitialized()
	{
		if ( _initialized || Assets is null ) return;
		_initialized = true;
		_playerHud = LoadHudRui( "survival_player_hud_v2" );
		_weaponHud = LoadHudRui( "weapon_hud_v2" );
		_tacticalHud = LoadHudRui( "tactical_ability_hud" );
		_ultimateHud = LoadHudRui( "ultimate_ability_hud" );
		_dpadHud = LoadHudRui( "survival_dpad_hud_v2" );
		_compassHud = LoadHudRui( "compass_flat" );
		_healHud = LoadHudRui( "health_use_progress" );
	}

	private static string LegendKey( ApexLegendId id ) => id switch
	{
		ApexLegendId.MadMaggie => "madmaggie",
		_ => id.ToString().ToLowerInvariant()
	};

	private static string TacticalIconPath( ApexLegendId id )
	{
		var k = LegendKey( id );
		var p = $"rui/hud/tactical_icons/tactical_{k}";
		if ( Assets?.LoadUiIcon( p ) is not null ) return p;
		if ( id == ApexLegendId.Horizon ) return "rui/hud/tactical_icons/tactical_nova";
		if ( id == ApexLegendId.Valkyrie ) return "rui/hud/tactical_icons/tactical_valk";
		return "rui/hud/tactical_icons/tactical_wraith";
	}

	private static string UltimateIconPath( ApexLegendId id )
	{
		var k = LegendKey( id );
		var p = $"rui/hud/ultimate_icons/ultimate_{k}";
		if ( Assets?.LoadUiIcon( p ) is not null ) return p;
		if ( id == ApexLegendId.Horizon ) return "rui/hud/ultimate_icons/ultimate_nova";
		if ( id == ApexLegendId.Valkyrie ) return "rui/hud/ultimate_icons/ultimate_valk";
		if ( id == ApexLegendId.Revenant ) return "rui/hud/tactical_icons/tactical_revenant";
		return "rui/hud/ultimate_icons/ultimate_wraith";
	}

	private static string PortraitIconPath( ApexLegendId id ) =>
		ApexLegendCatalog.ResolvePortraitPath( id ) ?? TacticalIconPath( id );

	private static Vector4 AmmoThemeColor( ApexAmmoTheme theme ) => theme switch
	{
		ApexAmmoTheme.Light => new Vector4( 0.94f, 0.58f, 0.28f, 1f ),
		ApexAmmoTheme.Heavy => new Vector4( 0.20f, 0.78f, 0.68f, 1f ),
		ApexAmmoTheme.Energy => new Vector4( 0.64f, 0.88f, 0.24f, 1f ),
		ApexAmmoTheme.Shotgun => new Vector4( 0.96f, 0.24f, 0.20f, 1f ),
		ApexAmmoTheme.Sniper => new Vector4( 0.48f, 0.52f, 0.96f, 1f ),
		ApexAmmoTheme.Arrows => new Vector4( 0.96f, 0.82f, 0.24f, 1f ),
		ApexAmmoTheme.Plasma => new Vector4( 0.96f, 0.20f, 0.18f, 1f ),
		_ => new Vector4( 0.88f, 0.88f, 0.88f, 1f )
	};

	private static string AmmoIconPath( ApexAmmoTheme theme ) => theme switch
	{
		ApexAmmoTheme.Light => "rui/hud/gametype_icons/survival/sur_ammo_bullet",
		ApexAmmoTheme.Heavy => "rui/hud/gametype_icons/survival/sur_ammo_heavy",
		ApexAmmoTheme.Energy => "rui/hud/gametype_icons/survival/sur_ammo_special",
		ApexAmmoTheme.Shotgun => "rui/hud/gametype_icons/survival/sur_ammo_shotgun",
		ApexAmmoTheme.Sniper => "rui/hud/gametype_icons/survival/sur_ammo_sniper",
		ApexAmmoTheme.Arrows => "rui/hud/gametype_icons/survival/sur_ammo_arrows",
		ApexAmmoTheme.Plasma => "rui/hud/gametype_icons/survival/sur_ammo_unique",
		_ => "rui/hud/gametype_icons/survival/sur_ammo_bullet"
	};

	private static string ConsumableIconPath( ApexConsumableKind kind ) => kind switch
	{
		ApexConsumableKind.Syringe => "rui/hud/loot/loot_stim_health_small",
		ApexConsumableKind.MedKit => "rui/hud/loot/loot_stim_health_large",
		ApexConsumableKind.ShieldCell => "rui/hud/loot/loot_stim_shield_small",
		ApexConsumableKind.ShieldBattery => "rui/hud/loot/loot_stim_shield_large",
		ApexConsumableKind.PhoenixKit => "rui/hud/loot/loot_stim_combo_full",
		ApexConsumableKind.UltAccelerant => "rui/hud/ultimate_icons/ultimate_wattson",
		_ => "rui/hud/loot/loot_stim_shield_small"
	};

	private static string ArmorIconPath( ApexArmorTier tier ) => tier switch
	{
		ApexArmorTier.Common => "rui/hud/loot/loot_armor_1",
		ApexArmorTier.Rare => "rui/hud/loot/loot_armor_2",
		ApexArmorTier.Epic => "rui/hud/loot/loot_armor_3",
		ApexArmorTier.Mythic => "rui/hud/loot/loot_armor_evo_1",
		_ => "rui/hud/loot/loot_armor_1"
	};

	private static string HelmetIconPath( ApexHelmetTier tier ) => tier switch
	{
		ApexHelmetTier.Common => "rui/hud/loot/loot_helmet_1",
		ApexHelmetTier.Rare => "rui/hud/loot/loot_helmet_2",
		_ => "rui/hud/loot/loot_helmet_3"
	};

	private static ApexConsumableKind PickSmartHealKind( ApexPlayerVitals vitals )
	{
		var missingShield = vitals.MaxShield - vitals.Shield;
		var missingHp = vitals.MaxHealth - vitals.CurrentHealth;
		if ( missingShield > 50f && missingHp > 50f && vitals.Consumables.GetValueOrDefault( ApexConsumableKind.PhoenixKit ) > 0 )
			return ApexConsumableKind.PhoenixKit;
		if ( missingShield >= 50f && vitals.Consumables.GetValueOrDefault( ApexConsumableKind.ShieldBattery ) > 0 )
			return ApexConsumableKind.ShieldBattery;
		if ( missingShield > 0f && vitals.Consumables.GetValueOrDefault( ApexConsumableKind.ShieldCell ) > 0 )
			return ApexConsumableKind.ShieldCell;
		if ( missingHp >= 50f && vitals.Consumables.GetValueOrDefault( ApexConsumableKind.MedKit ) > 0 )
			return ApexConsumableKind.MedKit;
		if ( vitals.Consumables.GetValueOrDefault( ApexConsumableKind.Syringe ) > 0 )
			return ApexConsumableKind.Syringe;
		return ApexConsumableKind.ShieldBattery;
	}

	private void RunAndDraw( Painter painter, ApexRuiState state, string name, Rect screenRect, float adsFrac = 0f )
	{
		if ( state is null ) return;
		var fn = ApexHudRuiCode.Find( name );
		if ( fn is null ) return;
		state.Time = Time.Now;
		state.AdsFrac = adsFrac;
		_vm.Reset( state );
		fn( _vm );
		ApexRuiRenderer.Draw( painter, state, screenRect, linear: false );
	}

	public void Draw( Painter painter, Vector2 center, ApexFirearm activeWeapon, Vector2? canvasSize = null )
	{
		if ( !HudEnabled || !Scene.Camera.IsValid() ) return;
		var vitals = Components.Get<ApexPlayerVitals>();
		var legend = Components.Get<ApexLegendController>();
		var move = Components.Get<ApexPlayerMovement>();
		if ( vitals is null || legend is null ) return;

		EnsureInitialized();

		// Use the actual active Painter viewport size (center * 2) instead of Screen.Size so HUD aligns cleanly
		// across editor panes, screenshots, 16:9, 16:10, and 21:9 ultrawide aspect ratios!
		var sz = canvasSize ?? (center.x > 1f && center.y > 1f ? center * 2f : Screen.Size);
		var w = sz.x > 1f ? sz.x : Screen.Width;
		var h = sz.y > 1f ? sz.y : Screen.Height;
		var s = MathF.Max( 0.50f, MathF.Min( w / 1920f, h / 1080f ) );
		// Preserve exact 16:9 layout proportions on 16:10, 4:3, and 21:9 ultrawide screens:
		// anchor top compass to top-center and bottom HUD panels cleanly to the bottom edges!
		var hudW = 1920f * s;
		var hudH = 1080f * s;
		var yBot = h - hudH;
		var topRect = new Rect( (w - hudW) * 0.5f, 0f, hudW, hudH );
		var leftRect = new Rect( 0f, yBot, hudW, hudH );
		var centerRect = new Rect( (w - hudW) * 0.5f, yBot, hudW, hudH );
		var rightRect = new Rect( w - hudW, yBot, hudW, hudH );
		var adsFrac = activeWeapon.IsValid() ? Math.Clamp( activeWeapon.Aim, 0f, 1f ) : 0f;

		using var scope = painter.Scope();

		// 1. Subtle screen-edge status tints (Wraith Phase / Bloodhound Beast of the Hunt)
		if ( legend.IsPhasing )
			DrawEdgeGlow( painter, w, h, new Color( 0.42f, 0.58f, 1f, 0.28f ), 36f * s );
		else if ( legend.IsBeastOfTheHunt )
			DrawEdgeGlow( painter, w, h, new Color( 1f, 0.14f, 0.10f, 0.24f ), 32f * s );

		// 2. World-projected 3D-to-2D Floating Apex Damage Numbers & Recon Intel
		DrawDamagePopups( painter, vitals, s );
		DrawWorldIntel( painter, legend, s );

		// 3. REAL Apex Legends Top-Center Compass (compass_flat)
		if ( _compassHud is not null )
		{
			var yaw = Scene.Camera.WorldRotation.Angles().yaw;
			_compassHud.SetVec3( 0x054, new Vector3( 0f, yaw, 0f ) );
			_compassHud.I( 0x068, 5 ); // alive / active player state
			_compassHud.I( 0x07C, 0 ); // not hidden
			_compassHud.F( 0x080, 0f );
			_compassHud.I( 0x084, 1 ); // visible
			RunAndDraw( painter, _compassHud, "compass_flat", topRect, adsFrac );
		}

		// 4. REAL Apex Legends Bottom-Left Unitframe (survival_player_hud_v2)
		if ( _playerHud is not null )
		{
			var hpFrac = Math.Clamp( vitals.CurrentHealth / MathF.Max( 1f, vitals.MaxHealth ), 0f, 1f );
			var maxSh = MathF.Max( 0f, vitals.MaxShield );
			var shFrac = maxSh > 0f ? Math.Clamp( vitals.Shield / maxSh, 0f, 1f ) : 0f;
			_playerHud.I( 0x1EC, 1 ); // isVisible
			_playerHud.SetStr( 0x1E0, legend.Def.Name.ToUpperInvariant() );
			_playerHud.SetStr( 0x208, PortraitIconPath( legend.ActiveLegend ) );
			_playerHud.I( 0x218, (int)MathF.Round( vitals.MaxHealth ) );
			_playerHud.I( 0x21C, (int)MathF.Round( maxSh ) );
			_playerHud.F( 0x220, hpFrac );
			_playerHud.F( 0x224, shFrac );
			_playerHud.F( 0x228, 0f ); // targetHealthFrac
			var tier = (int)vitals.ArmorTier;
			_playerHud.I( 0x234, (int)MathF.Round( vitals.BonusShield ) ); // bonus/temp shield
			_playerHud.I( 0x240, tier ); // armor/shield tier color (1=White, 2=Blue, 3=Purple, 4=Gold, 5=Red)
			_playerHud.I( 0x290, tier ); // fallback shield tier (R13)
			_playerHud.I( 0x294, tier ); // active shield tier (R13 -> drives segmented bar visibility & color!)
			_playerHud.I( 0x298, (int)MathF.Round( maxSh ) ); // maxShield capacity for segmented 4/5-bar fill
			_playerHud.SetStr( 0x2B0, HelmetIconPath( vitals.HelmetTier ) );
			_playerHud.SetStr( 0x2C8, ArmorIconPath( vitals.ArmorTier ) );
			_playerHud.I( 0x434, 0 ); // evoXpCurrent
			_playerHud.I( 0x438, Math.Max( 0, (int)MathF.Round( vitals.EvoDamageToNext ) ) ); // evoXpNextLevel
			_playerHud.I( 0x43C, Math.Max( 0, tier - 1 ) ); // evoLevel (0-indexed -> displays Level 1..4)
			_playerHud.I( 0x440, tier ); // evoTierColor (Purple/Blue/Red EVO banner fill!)
			RunAndDraw( painter, _playerHud, "survival_player_hud_v2", leftRect, adsFrac );
		}

		// 5. REAL Apex Legends Bottom-Center Tactical Ability (tactical_ability_hud)
		if ( _tacticalHud is not null )
		{
			var acc = legend.Def.Accent;
			var tacReady = legend.TacticalReady;
			_tacticalHud.I( 0x0B0, 1 ); // isVisible
			_tacticalHud.I( 0x0B4, 0 ); // not blocked
			_tacticalHud.I( 0x0C4, 0 ); // not hidden
			_tacticalHud.F( 0x0F4, 0f );
			_tacticalHud.F( 0x0F8, 0f ); // readyTime <= now
			_tacticalHud.SetStr( 0x100, TacticalIconPath( legend.ActiveLegend ) );
			_tacticalHud.F( 0x108, Math.Clamp( legend.TacticalFraction, 0f, 1f ) );
			_tacticalHud.SetVec4( 0x110, tacReady ? new Vector4( 1f, 1f, 1f, 1f ) : new Vector4( 0.7f, 0.75f, 0.82f, 0.85f ) );
			_tacticalHud.SetVec4( 0x120, new Vector4( acc.r, acc.g, acc.b, 1f ) );
			_tacticalHud.F( 0x130, 1f ); // maxChargeFrac
			_tacticalHud.F( 0x134, 1f );
			_tacticalHud.I( 0x138, 1 );
			_tacticalHud.SetStr( 0x148, "V" );
			_tacticalHud.I( 0x150, tacReady ? 0 : Math.Max( 1, (int)MathF.Ceiling( legend.Def.TacticalCooldown ) ) );
			_tacticalHud.I( 0x164, 1 );
			RunAndDraw( painter, _tacticalHud, "tactical_ability_hud", centerRect, adsFrac );
		}

		// 6. REAL Apex Legends Bottom-Center Ultimate Ability (ultimate_ability_hud)
		if ( _ultimateHud is not null )
		{
			var acc = legend.Def.Accent;
			var ultReady = legend.UltimateReady;
			_ultimateHud.I( 0x064, 1 ); // isVisible
			_ultimateHud.I( 0x074, 0 ); // not blocked
			_ultimateHud.I( 0x078, 0 ); // not silenced
			_ultimateHud.F( 0x0A0, 0f ); // readyTime <= now
			_ultimateHud.F( 0x0A4, Math.Clamp( legend.UltimateCharge, 0f, 1f ) );
			_ultimateHud.SetStr( 0x0A8, UltimateIconPath( legend.ActiveLegend ) );
			_ultimateHud.SetVec4( 0x0B0, ultReady ? new Vector4( 1f, 0.88f, 0.35f, 1f ) : new Vector4( 1f, 1f, 1f, 0.92f ) );
			_ultimateHud.SetVec4( 0x0C0, ultReady ? new Vector4( 1f, 0.78f, 0.16f, 1f ) : new Vector4( acc.r, acc.g, acc.b, 1f ) );
			_ultimateHud.F( 0x0D4, 1f ); // maxCharge
			_ultimateHud.F( 0x0D8, 1f );
			_ultimateHud.I( 0x0DC, 1 );
			_ultimateHud.SetStr( 0x0E8, "9" );
			_ultimateHud.I( 0x0F8, 1 );
			RunAndDraw( painter, _ultimateHud, "ultimate_ability_hud", centerRect, adsFrac );
		}

		// 7. REAL Apex Legends Bottom-Center Heal/Ordnance D-Pad (survival_dpad_hud_v2)
		if ( _dpadHud is not null )
		{
			var smartKind = PickSmartHealKind( vitals );
			var smartCount = vitals.Consumables.GetValueOrDefault( smartKind );
			_dpadHud.I( 0x0A4, 1 ); // isVisible
			_dpadHud.I( 0x0A8, 0 );
			_dpadHud.I( 0x0AC, 0 );
			_dpadHud.I( 0x160, 0 );
			_dpadHud.F( 0x184, 0f );
			_dpadHud.I( 0x0D8, smartCount );
			_dpadHud.SetStr( 0x0E0, ConsumableIconPath( smartKind ) );
			_dpadHud.SetStr( 0x0F8, "rui/ordnance_icons/grenade_arc" );
			_dpadHud.SetStr( 0x110, "rui/ordnance_icons/grenade_arc" );
			_dpadHud.I( 0x170, 1 );
			RunAndDraw( painter, _dpadHud, "survival_dpad_hud_v2", centerRect, adsFrac );
		}

		// 8. REAL Apex Legends Bottom-Right Weapon Info (weapon_hud_v2)
		if ( _weaponHud is not null && activeWeapon.IsValid() )
		{
			var wepIconPath = Assets?.GetWeaponHudIconPath( activeWeapon.ScriptName ) ?? "";
			var modeStr = activeWeapon.IsAltFireMode ? "ALT" : (activeWeapon.BurstMode ? "BURST" : (activeWeapon.PrimaryAutomatic ? "AUTO" : "SINGLE"));
			var maxClip = Math.Max( 1, activeWeapon.PrimaryClipSize );
			var clip = Math.Max( 0, activeWeapon.Clip1 );
			var reserve = Math.Clamp( activeWeapon.Ammo1, 0, 999 );
			var clipFrac = Math.Clamp( clip / (float)maxClip, 0f, 1f );
			_weaponHud.SetVec4( 0x130, reserve <= 0 ? new Vector4( 1f, 0.22f, 0.16f, 1f ) : AmmoThemeColor( activeWeapon.AmmoTheme ) );
			_weaponHud.I( 0x178, 1 ); // isVisible
			_weaponHud.F( 0x17C, clipFrac ); // clipAmmoFrac (r12d = floor(0x17C * 0x18C + 0.5) * 0x450)
			_weaponHud.F( 0x180, Math.Clamp( reserve / 999f, 0f, 1f ) ); // stockpileFrac
			_weaponHud.F( 0x18C, maxClip ); // clipAmmoMax
			_weaponHud.F( 0x190, 999f ); // stockpileMax
			_weaponHud.F( 0x1A0, -1f ); // use fraction*max calculation
			_weaponHud.I( 0x1B0, 1 ); // isActive
			_weaponHud.I( 0x1B4, 0 );
			_weaponHud.I( 0x1B8, 0 );
			_weaponHud.I( 0x1C8, 0 );
			_weaponHud.SetVec4( 0x200, clip <= MathF.Ceiling( maxClip * 0.25f ) ? new Vector4( 1f, 0.22f, 0.16f, 1f ) : new Vector4( 1f, 1f, 1f, 1f ) );
			_weaponHud.F( 0x358, 0f );
			_weaponHud.F( 0x35C, 0f );
			_weaponHud.F( 0x450, 1f ); // ammoPerShot multiplier
			_weaponHud.SetStr( 0x1E0, wepIconPath );
			_weaponHud.SetStr( 0x1F0, AmmoIconPath( activeWeapon.AmmoTheme ) );
			_weaponHud.SetStr( 0x1F8, AmmoIconPath( activeWeapon.AmmoTheme ) );
			_weaponHud.I( 0x20C, clip );
			_weaponHud.I( 0x214, reserve );
			_weaponHud.I( 0x238, 0 ); // isChargePercent (0 = standard ammo digits)
			_weaponHud.I( 0x23C, maxClip );
			_weaponHud.I( 0x278, (int)(activeWeapon.EquippedBarrel?.Rarity ?? 0) );
			_weaponHud.I( 0x27C, (int)(activeWeapon.EquippedMag?.Rarity ?? 0) );
			_weaponHud.I( 0x280, (int)(activeWeapon.EquippedOptic?.Rarity ?? 0) );
			_weaponHud.I( 0x284, (int)(activeWeapon.EquippedStock?.Rarity ?? 0) );
			_weaponHud.I( 0x288, (int)(activeWeapon.EquippedHopUp?.Rarity ?? 0) );
			_weaponHud.SetStr( 0x3D0, modeStr );
			_weaponHud.SetStr( 0x418, (activeWeapon.DisplayName ?? activeWeapon.ScriptName ?? "").ToUpperInvariant() );
			RunAndDraw( painter, _weaponHud, "weapon_hud_v2", rightRect, adsFrac );
		}

		// 9. REAL Apex Legends Center Active Heal Progress (health_use_progress)
		if ( _healHud is not null && vitals.ActiveConsumable is { } cons )
		{
			var prog = Math.Clamp( vitals.ConsumableProgress, 0.001f, 0.999f );
			var dur = 3.0f;
			var now = Time.Now;
			var col = cons is ApexConsumableKind.ShieldCell or ApexConsumableKind.ShieldBattery
				? new Vector4( 0.25f, 0.72f, 1f, 1f )
				: cons == ApexConsumableKind.PhoenixKit ? new Vector4( 0.80f, 0.36f, 1f, 1f ) : new Vector4( 0.30f, 0.96f, 0.55f, 1f );
			_healHud.I( 0x08C, 1 ); // isVisible
			_healHud.F( 0x090, now - prog * dur ); // startTime
			_healHud.F( 0x094, now + (1f - prog) * dur ); // endTime
			_healHud.SetStr( 0x098, ConsumableIconPath( cons ) );
			_healHud.SetVec4( 0x0B0, col );
			_healHud.SetStr( 0x0A8, $"USING {ApexPlayerVitals.ConsumableName( cons ).ToUpperInvariant()}" );
			_healHud.SetStr( 0x0C0, $"USING {ApexPlayerVitals.ConsumableName( cons ).ToUpperInvariant()}" );
			RunAndDraw( painter, _healHud, "health_use_progress", centerRect, adsFrac );
		}

		// 10. Valkyrie VTOL Fuel Bar (lightweight side indicator when airborne)
		if ( legend.ActiveLegend == ApexLegendId.Valkyrie && move is not null && (move.VtolFuel < 0.99f || move.IsUsingVtol) )
		{
			var vh = 110f * s;
			var vw = 8f * s;
			var vx = center.x + 115f * s;
			var vy = center.y - vh * 0.5f;
			painter.Stroke = Stroke.None;
			painter.Fill = Fill.Solid( new Color( 0.05f, 0.07f, 0.10f, 0.82f ) );
			painter.Rect( new Rect( vx, vy, vw, vh ) );
			var fillH = vh * move.VtolFuel;
			painter.Fill = Fill.Solid( move.VtolFuel < 0.25f ? new Color( 1f, 0.28f, 0.16f ) : new Color( 0.30f, 0.92f, 1f ) );
			painter.Rect( new Rect( vx, vy + (vh - fillH), vw, fillH ) );
		}
	}

	private void DrawDamagePopups( Painter painter, ApexPlayerVitals vitals, float s )
	{
		if ( vitals.DamagePopups.Count == 0 || !Scene.Camera.IsValid() ) return;
		var cam = Scene.Camera;
		foreach ( var pop in vitals.DamagePopups )
		{
			var age = Time.Now - pop.CreatedAt;
			if ( age < 0f || age > 0.95f ) continue;
			var pos = pop.WorldPos + Vector3.Up * (age * 28f);
			var sp = cam.PointToScreenPixels( pos, out var behind );
			if ( behind ) continue;
			var alpha = Math.Clamp( 1f - age / 0.95f, 0f, 1f );
			var txt = pop.Headshot ? $"{(int)MathF.Round( pop.Damage )}!" : $"{(int)MathF.Round( pop.Damage )}";
			painter.TextStyle = new TextStyle( "Tahoma", (pop.Headshot ? 20f : 16f) * s, pop.Color.WithAlpha( alpha ) ) { Alignment = TextFlag.Center };
			painter.Text( txt, new Rect( sp.x - 40f * s, sp.y - 16f * s, 80f * s, 32f * s ) );
		}
	}

	private void DrawWorldIntel( Painter painter, ApexLegendController legend, float s )
	{
		if ( !Scene.Camera.IsValid() ) return;
		var cam = Scene.Camera;

		if ( legend.IsScanActive )
		{
			foreach ( var npc in Scene.GetAllComponents<Sandbox.Npcs.BaseNpc>() )
			{
				if ( !npc.IsValid() ) continue;
				if ( npc.WorldPosition.Distance( legend.ScanOrigin ) > legend.ScanRange ) continue;
				var sp = cam.PointToScreenPixels( npc.WorldPosition + Vector3.Up * 44f, out var behind );
				if ( behind ) continue;
				var r = 14f * s;
				painter.Fill = Fill.Solid( legend.Def.Accent.WithAlpha( 0.18f ) );
				painter.Stroke = new Stroke( legend.Def.Accent.WithAlpha( 0.92f ), 2f * s );
				painter.Rect( new Rect( sp.x - r, sp.y - r, r * 2f, r * 2f ) );
			}
		}

		if ( legend.ActiveLegend == ApexLegendId.Loba )
		{
			foreach ( var loot in Scene.GetAllComponents<ApexLootPickup>() )
			{
				if ( !loot.IsValid() || ApexLoot.Get( loot.LootId ) is not { Rarity: >= ApexLootRarity.Epic } def ) continue;
				if ( loot.WorldPosition.Distance( WorldPosition ) > 1800f ) continue;
				var sp = cam.PointToScreenPixels( loot.WorldPosition + Vector3.Up * 12f, out var behind );
				if ( behind ) continue;
				var col = ApexAttachments.RarityColor( def.Rarity );
				painter.Fill = Fill.None;
				painter.Stroke = new Stroke( col.WithAlpha( 0.88f ), 2f * s );
				painter.Circle( sp, 10f * s );
			}
		}
	}

	private static void DrawEdgeGlow( Painter painter, float w, float h, Color c, float thickness )
	{
		painter.Stroke = Stroke.None;
		painter.Fill = Fill.Solid( c );
		painter.Rect( new Rect( 0, 0, w, thickness ) );
		painter.Rect( new Rect( 0, h - thickness, w, thickness ) );
		painter.Rect( new Rect( 0, thickness, thickness, h - thickness * 2f ) );
		painter.Rect( new Rect( w - thickness, thickness, thickness, h - thickness * 2f ) );
	}
}
