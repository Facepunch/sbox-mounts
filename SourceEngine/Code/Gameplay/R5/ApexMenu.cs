using System;
using Sandbox.UI;

namespace Source1.R5;

/// <summary>
/// Lightweight background helper for Apex Legends global HUD notifications (e.g. fire mode switch toasts),
/// periodic RPak cache trimming, and shared Armory 3D framing / rarity formatting helpers.
/// All interactive menus now live natively inside the Sandbox Q-menu's <b>Apex Legends</b> tab (<see cref="ApexSpawnMenuPage"/>).
/// </summary>
[Title( "Apex Legends Menu" ), Category( "Source 1" )]
public sealed class ApexMenuComponent : Component
{
	public static bool IsAnyOpen => false;
	private static ApexMenuComponent _activeInstance;

	private PlayerController _player;
	private ScreenPanel _screen;
	private Label _globalToast;
	private TimeSince _globalToastAge = 10f;
	private TimeSince _nextPakTrim = 10f;
	private static StyleSheet _toastSheet;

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
			ShowGlobalToast( "HOLD [Q] -> APEX LEGENDS TAB" );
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
			ShowGlobalToast( "HOLD [Q] -> APEX LEGENDS TAB" );
	}

	public static void ShowGlobalToast( string message )
	{
		if ( !_activeInstance.IsValid() ) return;
		_activeInstance.DisplayGlobalToast( message );
	}

	private void DisplayGlobalToast( string message )
	{
		EnsureToastCreated();
		if ( _globalToast is null ) return;
		_globalToast.Text = message;
		_globalToastAge = 0;
		_globalToast.Style.Opacity = 1f;
	}

	private void EnsureToastCreated()
	{
		if ( _screen.IsValid() && _globalToast.IsValid() ) return;
		var go = new GameObject( true, "ApexToastOverlay" ) { Parent = GameObject };
		_screen = go.AddComponent<ScreenPanel>();
		_screen.ZIndex = 940;
		_toastSheet ??= StyleSheet.FromString( @"
.apex-global-toast {
	position: absolute;
	bottom: 92px;
	left: 50%;
	transform: translateX(-50%);
	padding: 7px 16px;
	background-color: rgba(15, 19, 26, 0.92);
	border: 1px solid rgba(218, 41, 42, 0.85);
	border-left-width: 4px;
	border-radius: 3px;
	font-family: Poppins, Roboto, Arial;
	font-size: 12px;
	font-weight: 800;
	letter-spacing: 1px;
	color: #ffffff;
	pointer-events: none;
	opacity: 0;
}
" );
		_screen.GetPanel().StyleSheet.Add( _toastSheet );
		_globalToast = _screen.GetPanel().AddChild<Label>( "apex-global-toast" );
	}

	protected override void OnStart()
	{
		_player = Components.GetInAncestorsOrSelf<PlayerController>();
		if ( _player.IsValid() && !_player.IsProxy )
			_activeInstance = this;
	}

	protected override void OnDestroy()
	{
		if ( _activeInstance == this ) _activeInstance = null;
		if ( _screen.IsValid() ) _screen.GameObject.Destroy();
		_screen = null;
		_globalToast = null;
	}

	protected override void OnUpdate()
	{
		if ( !_player.IsValid() || _player.IsProxy )
			return;

		_activeInstance = this;

		if ( _nextPakTrim >= 10f )
		{
			_nextPakTrim = 0;
			(Sandbox.Mounting.Directory.Get( "r5" ) as ApexMount)?.Assets?.TrimIdlePaks();
		}

		if ( _globalToast.IsValid() )
		{
			var op = _globalToastAge < 1.6f ? 1f : Math.Clamp( 1f - ((float)_globalToastAge - 1.6f) * 2.5f, 0f, 1f );
			_globalToast.Style.Opacity = op;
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
