using System;
using System.Collections;
using System.Linq;
using Sandbox.UI;

namespace Respawn.R5;

/// <summary>
/// SB500-safe bridge into Sandbox's native HUD systems (<c>Notices</c> top-right notification cards and
/// <c>PressableSection</c> below-crosshair interaction prompts) via <see cref="Game.TypeLibrary"/>.
/// </summary>
internal static class SandboxHudBridge
{
	private static TypeDescription _noticesType;
	private static MethodDescription _addNotice3;
	private static MethodDescription _addNotice2;

	private static TypeDescription _hudType;
	private static MethodDescription _hudIsVisible;
	private static object _interactionHintsFlag;

	private static TypeDescription _pressableHudType;
	private static TypeDescription _hudLayerType;
	private static TypeDescription _pressableSectionType;
	private static FieldDescription _pressableHudSectionField;
	private static PropertyDescription _hudLayerCanvasProp;
	private static FieldDescription _hudCanvasSectionsField;
	private static PropertyDescription _sectionHintProp;
	private static PropertyDescription _sectionActionProp;
	private static bool _resolved;

	private static Scene _cachedScene;
	private static Component _cachedPressableHud;
	private static Component _cachedHudLayer;

	private static void EnsureResolved()
	{
		if ( _resolved ) return;
		_resolved = true;
		try
		{
			_noticesType = Game.TypeLibrary.GetType( "Sandbox.UI.Notices" ) ?? Game.TypeLibrary.GetType( "Notices" );
			if ( _noticesType is not null )
			{
				foreach ( var m in _noticesType.Methods )
				{
					if ( m.Name != "AddNotice" ) continue;
					if ( m.Parameters.Length == 3 && m.Parameters[0].ParameterType == typeof( string ) && m.Parameters[1].ParameterType == typeof( string ) )
						_addNotice3 = m;
					else if ( m.Parameters.Length == 2 && m.Parameters[0].ParameterType == typeof( string ) )
						_addNotice2 = m;
				}
			}

			_hudType = Game.TypeLibrary.GetType( "Sandbox.Hud" ) ?? Game.TypeLibrary.GetType( "Hud" );
			_hudIsVisible = _hudType?.Methods.FirstOrDefault( m => m.Name == "IsVisible" && m.Parameters.Length == 1 );
			var hudElemType = Game.TypeLibrary.GetType( "HudElement" ) ?? Game.TypeLibrary.GetType( "Sandbox.HudElement" );
			if ( hudElemType?.TargetType is { IsEnum: true } enumType )
				_interactionHintsFlag = Enum.Parse( enumType, "InteractionHints" );

			_pressableHudType = Game.TypeLibrary.GetType( "Sandbox.PressableHud" ) ?? Game.TypeLibrary.GetType( "PressableHud" );
			_hudLayerType = Game.TypeLibrary.GetType( "Sandbox.HudLayer" ) ?? Game.TypeLibrary.GetType( "HudLayer" );
			_pressableSectionType = Game.TypeLibrary.GetType( "Sandbox.PressableSection" ) ?? Game.TypeLibrary.GetType( "PressableSection" );
			_pressableHudSectionField = _pressableHudType?.Fields.FirstOrDefault( f => f.Name == "section" );
			_hudLayerCanvasProp = _hudLayerType?.GetProperty( "Canvas" );
			var hudCanvasType = Game.TypeLibrary.GetType( "Sandbox.HudCanvas" ) ?? Game.TypeLibrary.GetType( "HudCanvas" );
			_hudCanvasSectionsField = hudCanvasType?.Fields.FirstOrDefault( f => f.Name == "_sections" );
			_sectionHintProp = _pressableSectionType?.GetProperty( "Hint" );
			_sectionActionProp = _pressableSectionType?.GetProperty( "Action" );
		}
		catch { }
	}

	/// <summary>Shows a native Sandbox top-right notification card.</summary>
	public static bool AddNotice( string text, string icon = "info", float seconds = 3.5f )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrWhiteSpace( text ) )
			return false;
		EnsureResolved();
		try
		{
			if ( _addNotice3 is not null )
			{
				_addNotice3.Invoke( null, [icon ?? "info", text, seconds] );
				return true;
			}
			if ( _addNotice2 is not null )
			{
				_addNotice2.Invoke( null, [text, seconds] );
				return true;
			}
		}
		catch { }
		return false;
	}

	/// <summary>
	/// Drives Sandbox's native below-crosshair <c>PressableSection</c> interaction prompt (keycap/controller glyph,
	/// native glow/tint, smooth fade, and <c>HudElement.InteractionHints</c> visibility respect).
	/// Call during <c>OnPreRender</c> (after <c>PressableHud.OnUpdate</c> and before <c>HudCanvas.Tick</c>).
	/// </summary>
	public static bool SetInteractionHint( Scene scene, Component.IPressable.Tooltip hint, string action )
	{
		if ( Application.IsDedicatedServer || scene is null )
			return false;
		EnsureResolved();
		if ( _sectionHintProp is null || _sectionActionProp is null )
			return false;

		try
		{
			if ( _hudIsVisible is not null && _interactionHintsFlag is not null )
			{
				var visible = _hudIsVisible.InvokeWithReturn<bool>( null, [_interactionHintsFlag] );
				if ( !visible ) return false;
			}

			if ( _cachedScene != scene )
			{
				_cachedScene = scene;
				_cachedPressableHud = null;
				_cachedHudLayer = null;
			}

			object section = null;

			// Path 1: Read PressableHud's live section reference directly.
			if ( _pressableHudType?.TargetType is { } phType && _pressableHudSectionField is not null )
			{
				if ( !_cachedPressableHud.IsValid() )
					_cachedPressableHud = scene.GetAllComponents<Component>().FirstOrDefault( c => c.IsValid() && c.GetType() == phType );
				if ( _cachedPressableHud.IsValid() )
					section = _pressableHudSectionField.GetValue( _cachedPressableHud );
			}

			// Path 2: Fallback via HudLayer.Canvas._sections.
			if ( section is null && _hudLayerType?.TargetType is { } hlType && _hudLayerCanvasProp is not null && _hudCanvasSectionsField is not null && _pressableSectionType?.TargetType is { } psType )
			{
				if ( !_cachedHudLayer.IsValid() )
					_cachedHudLayer = scene.GetAllComponents<Component>().FirstOrDefault( c => c.IsValid() && c.GetType() == hlType );
				if ( _cachedHudLayer.IsValid() )
				{
					var canvas = _hudLayerCanvasProp.GetValue( _cachedHudLayer );
					if ( canvas is not null && _hudCanvasSectionsField.GetValue( canvas ) is IEnumerable list )
					{
						foreach ( var item in list )
						{
							if ( item is not null && item.GetType() == psType )
							{
								section = item;
								break;
							}
						}
					}
				}
			}

			if ( section is null )
				return false;

			_sectionHintProp.SetValue( section, (Component.IPressable.Tooltip?)hint );
			_sectionActionProp.SetValue( section, action );
			return true;
		}
		catch
		{
			return false;
		}
	}
}

/// <summary>
/// Lightweight background helper for Apex Legends global HUD notifications (routed through Sandbox's native
/// <c>Notices</c> system), periodic RPak cache trimming, and shared Armory 3D framing / rarity formatting helpers.
/// All interactive menus live natively inside the Sandbox Q-menu's <b>Apex Legends</b> tab (<see cref="ApexSpawnMenuPage"/>).
/// </summary>
[Title( "Apex Legends Menu" ), Category( "Respawn" )]
public sealed class ApexMenuComponent : Component
{
	public static bool IsAnyOpen => false;

	private PlayerController _player;
	private TimeSince _nextPakTrim = 10f;

	[ConCmd( "apex_trim_rpaks", Help = "Immediately evict all cached Apex Legends decompressed RPak & BSP wrap buffers to free RAM." )]
	public static void TrimRpaksCommand()
	{
		if ( (Sandbox.Mounting.Directory.Get( "r5" ) as ApexMount)?.Assets is not { } assets )
		{
			Log.Info( "Apex Legends is not mounted." );
			return;
		}
		var freed = assets.TrimIdlePaks( forceAll: true );
		var stats = assets.GetMemoryStats();
		Log.Info( $"Apex RPak Trim: freed {freed / (1024f * 1024f):0.0} MB (resident: {stats.ResidentPaks} paks / {stats.ResidentPakBytes / (1024f * 1024f):0.0} MB, activeMap={stats.ActiveMap})" );
	}

	[ConCmd( "apex_menu", Help = "Select the Apex Legends tab in the Sandbox Q menu." )]
	public static void ToggleCommand()
	{
		if ( !ApexSpawnMenuInjector.OpenApexTab() )
			ShowGlobalToast( "Hold Q and open the Apex Legends tab" );
	}

	public static void OpenForPlayer( PlayerController player, string initialTab = "weapons" )
	{
		if ( !player.IsValid() || player.IsProxy ) return;
		var section = initialTab switch
		{
			"legends" => "legends:All",
			"attachments" => "loadout:attachments",
			"options" => "options:settings",
			_ => "weapons:All"
		};
		if ( !ApexSpawnMenuInjector.OpenApexTab( section ) )
			ShowGlobalToast( "Hold Q and open the Apex Legends tab" );
	}

	public static void ShowGlobalToast( string message, string icon = "info", float seconds = 3.5f )
	{
		SandboxHudBridge.AddNotice( message, icon, seconds );
	}

	protected override void OnStart()
	{
		_player = Components.GetInAncestorsOrSelf<PlayerController>();
	}

	protected override void OnUpdate()
	{
		if ( !_player.IsValid() || _player.IsProxy )
			return;

		if ( _nextPakTrim >= 10f )
		{
			_nextPakTrim = 0;
			(Sandbox.Mounting.Directory.Get( "r5" ) as ApexMount)?.Assets?.TrimIdlePaks();
		}
	}

	// =========================================================================
	// SHARED ARMORY 3D FRAMING & FORMATTING HELPERS
	// =========================================================================
	internal static BBox ComputeFramedBounds( Model model, bool isLegend )
	{
		var b = model.Bounds;
		if ( b.Size.LengthSquared < 0.01f )
			return new BBox( new Vector3( -12f ), new Vector3( 12f ) );

		if ( !isLegend && b.Maxs.z > 30f && b.Mins.z < 12f )
		{
			// Find the real weapon receiver Z from its weapon root bone if present, otherwise top-aligned eye-height band.
			float gunZ = b.Maxs.z - 6.5f;
			if ( model.Bones is not null && model.BoneCount > 0 )
			{
				foreach ( var bn in new[] { "def_c_base", "ja_c_propGun", "def_c_root", "def_c_bolt", "def_c_trigger" } )
				{
					var bone = model.Bones.GetBone( bn );
					if ( bone is not null )
					{
						var bz = bone.LocalTransform.Position.z;
						if ( bz > 20f && bz <= b.Maxs.z + 4f )
						{
							gunZ = bz;
							break;
						}
					}
				}
			}
			var minZ = MathF.Max( b.Mins.z, gunZ - 8.5f );
			var maxZ = MathF.Min( b.Maxs.z, gunZ + 8.5f );
			if ( maxZ > minZ + 2f )
				b = new BBox( b.Mins.WithZ( minZ ), b.Maxs.WithZ( maxZ ) );
		}

		return b;
	}

	internal static float ComputeFitDistance( BBox bounds, float fovDeg, float aspect, bool isLegend )
	{
		var halfV = fovDeg * 0.5f * (MathF.PI / 180f);
		var tanV = MathF.Tan( halfV );
		var tanH = tanV * MathF.Max( aspect, 0.5f );
		var sz = bounds.Size;
		var horizSpan = MathF.Max( sz.x, sz.y ) * 0.5f;
		var vertSpan = sz.z * 0.5f;
		var distV = vertSpan / MathF.Max( tanV, 0.05f );
		var distH = horizSpan / MathF.Max( tanH, 0.05f );
		var fit = MathF.Max( distV, distH ) * (isLegend ? 1.28f : 1.32f) + MathF.Min( sz.x, sz.y ) * 0.5f;
		return Math.Clamp( fit, 10f, 650f );
	}

	internal static string DescribeAttachment( ApexAttachmentDef a )
	{
		var parts = new List<string>();
		if ( a.ZoomFov > 0f ) parts.Add( a.AltZoomFov > 0f ? "Variable dual-zoom optic with live 3D RUI reticle" : "Precision 3D RUI optic sight" );
		if ( a.RecoilScale < 0.99f ) parts.Add( $"-{(1f - a.RecoilScale) * 100f:0}% recoil kick" );
		if ( a.HipSpreadScale < 0.99f ) parts.Add( $"-{(1f - a.HipSpreadScale) * 100f:0}% hipfire spread" );
		if ( a.ClipBonusPct > 0.01f ) parts.Add( $"+{a.ClipBonusPct * 100f:0}% magazine capacity" );
		if ( a.ReloadScale < 0.99f ) parts.Add( $"+{(1f - a.ReloadScale) * 100f:0}% faster reload" );
		if ( a.FireRateScale > 1.01f ) parts.Add( $"+{(a.FireRateScale - 1f) * 100f:0}% faster fire rate" );
		if ( a.HopUp != ApexHopUpKind.None ) parts.Add( $"Hop-Up: {a.HopUp}" );
		return parts.Count > 0 ? string.Join( "  •  ", parts ) : "Authentic Apex Legends weapon attachment.";
	}

	internal static string GetViewModelPath( Weapon w ) => w switch
	{
		ApexFirearm af => Weapons.GetMenuWeaponCatalog().FirstOrDefault( x => string.Equals( x.ScriptName, af.ScriptName, StringComparison.OrdinalIgnoreCase ) )?.BaseViewPath ?? "",
		ApexMeleeWeapon am => (am.WeaponModel.IsValid() ? ApexViewModel.FindWeaponMountedModel( am.WeaponModel )?.ModelPath : null)
			?? Weapons.GetMenuWeaponCatalog().FirstOrDefault( x => string.Equals( x.Title, am.DisplayName, StringComparison.OrdinalIgnoreCase ) )?.BaseViewPath ?? "",
		_ => ""
	};

	internal static ApexAttachmentDef GetEquippedInSlot( ApexFirearm f, ApexAttachmentSlot slot ) => slot switch
	{
		ApexAttachmentSlot.Optic => f.EquippedOptic,
		ApexAttachmentSlot.Barrel => f.EquippedBarrel,
		ApexAttachmentSlot.Laser => f.EquippedLaser,
		ApexAttachmentSlot.Mag => f.EquippedMag,
		ApexAttachmentSlot.Bolt => f.EquippedBolt,
		ApexAttachmentSlot.Stock => f.EquippedStock,
		ApexAttachmentSlot.HopUp => f.EquippedHopUp,
		_ => null
	};

	public static Color RarityColor( ApexLootRarity r ) => r switch
	{
		ApexLootRarity.Mythic => new Color( 1.00f, 0.24f, 0.26f ),
		ApexLootRarity.Legendary => new Color( 0.96f, 0.74f, 0.20f ),
		ApexLootRarity.Epic => new Color( 0.70f, 0.30f, 0.98f ),
		ApexLootRarity.Rare => new Color( 0.22f, 0.62f, 1.00f ),
		_ => new Color( 0.64f, 0.69f, 0.76f ),
	};

	public static string RarityName( ApexLootRarity r ) => r switch
	{
		ApexLootRarity.Mythic => "MYTHIC",
		ApexLootRarity.Legendary => "LEGENDARY",
		ApexLootRarity.Epic => "EPIC",
		ApexLootRarity.Rare => "RARE",
		_ => "COMMON",
	};

	internal static Color ThemeColor( ApexAmmoTheme t ) => t switch
	{
		ApexAmmoTheme.Light => new Color( 0.96f, 0.64f, 0.24f ),
		ApexAmmoTheme.Heavy => new Color( 0.28f, 0.80f, 0.70f ),
		ApexAmmoTheme.Energy => new Color( 0.76f, 0.94f, 0.26f ),
		ApexAmmoTheme.Shotgun => new Color( 0.92f, 0.24f, 0.22f ),
		ApexAmmoTheme.Sniper => new Color( 0.48f, 0.54f, 0.98f ),
		ApexAmmoTheme.Arrows => new Color( 0.90f, 0.86f, 0.72f ),
		ApexAmmoTheme.Plasma => new Color( 1.00f, 0.26f, 0.24f ),
		_ => Color.White
	};
}
