using System;
using Sandbox.UI;

namespace Respawn.R5;

/// <summary>
/// Automatically injects a native, organized <b>Apex Legends</b> tab directly into Sandbox's Q-menu
/// (<c>SpawnMenu</c> <see cref="TabPanel"/>) on every map whenever Apex Legends (<c>r5</c>) is mounted.
/// Provides organized weapon categories with thumbnails, 1:1 weapon attachments, playable Legends,
/// categorized native <c>SpawnMenuIcon</c> grids for Vehicles, NPCs, Loot Bins, Deployables, Armor/Meds,
/// World Attachments &amp; Weapon Pickups, and Apex Settings.
/// </summary>
public sealed class ApexSpawnMenuInjector : GameObjectSystem<ApexSpawnMenuInjector>
{
	private static TabPanel _lastSpawnTabs;
	private static Tab _lastApexTab;
	private static ApexSpawnMenuPage _lastApexPage;

	private RealTimeSince _nextScan = 0f;
	private RealTimeSince _nextPakTrim = 15f;

	public ApexSpawnMenuInjector( Scene scene ) : base( scene )
	{
		Listen( Stage.StartUpdate, 60, OnUpdate, "ApexSpawnMenuInject" );
	}

	public override void Dispose()
	{
		// Always release static UI panel references when a scene is torn down so the destroyed Scene
		// (and all its GameObjects/Models) can be garbage-collected immediately instead of leaking RAM.
		_lastSpawnTabs = null;
		_lastApexTab = null;
		_lastApexPage = null;
		base.Dispose();
	}

	private void OnUpdate()
	{
		if ( Application.IsDedicatedServer || Scene is null || Scene.IsEditor )
			return;

		if ( _nextPakTrim >= 12f )
		{
			_nextPakTrim = 0f;
			(Sandbox.Mounting.Directory.Get( "r5" ) as ApexMount)?.Assets?.TrimIdlePaks();
		}

		if ( _nextScan < 0.35f )
			return;
		_nextScan = 0f;

		if ( Sandbox.Mounting.Directory.Get( "r5" ) is not ApexMount { IsMounted: true } )
			return;

		// Fast path: our injected tab is already alive in the active SpawnMenu.
		if ( _lastSpawnTabs.IsValid() && _lastApexTab.IsValid() && _lastApexPage.IsValid() )
			return;

		_lastSpawnTabs = null;
		_lastApexTab = null;
		_lastApexPage = null;
		TryInjectIntoSpawnMenu();
	}

	private void TryInjectIntoSpawnMenu()
	{
		foreach ( var pc in Scene.GetAllComponents<PanelComponent>() )
		{
			if ( !pc.IsValid() || pc.Panel is null )
				continue;

			var spawnTabs = pc.Panel.Descendants.OfType<TabPanel>().FirstOrDefault( t => t.IsValid() && t.HasClass( "spawnmenuleft" ) );
			if ( !spawnTabs.IsValid() || spawnTabs.TabBar is null )
				continue;

			// Wait until Sandbox's SpawnMenu.BuildTabs() has populated its built-in tabs so ours sits cleanly alongside them.
			if ( !spawnTabs.TabBar.Tabs.Any() )
				return;

			var existing = spawnTabs.TabBar.Tabs.FirstOrDefault( t => t.IsValid() && t.UserData is ApexSpawnMenuPage );
			if ( existing.IsValid() )
			{
				_lastSpawnTabs = spawnTabs;
				_lastApexTab = existing;
				_lastApexPage = existing.UserData as ApexSpawnMenuPage;
				return;
			}

			var page = new ApexSpawnMenuPage();
			var tab = spawnTabs.AddTab( "Apex Legends", page, "military_tech" );
			if ( tab is null )
			{
				page.Delete( true );
				return;
			}

			tab.UserData = page;
			tab.Tooltip = null;

			// Keep Sandbox's icon-size button pinned at the far right end of the tab bar.
			var sizeBtn = spawnTabs.TabBar.Children.FirstOrDefault( c => c.IsValid() && c.HasClass( "icon-size-button" ) );
			if ( sizeBtn.IsValid() )
				spawnTabs.TabBar.SetChildIndex( sizeBtn, spawnTabs.TabBar.ChildrenCount - 1 );

			_lastSpawnTabs = spawnTabs;
			_lastApexTab = tab;
			_lastApexPage = page;
			return;
		}
	}

	/// <summary>Selects the injected Apex Legends Q-menu tab and optionally jumps to a sidebar section.</summary>
	public static bool OpenApexTab( string sectionKey = null )
	{
		if ( !_lastSpawnTabs.IsValid() || !_lastApexTab.IsValid() || !_lastApexPage.IsValid() )
			return false;

		_lastSpawnTabs.TabBar?.SelectTab( _lastApexTab );
		if ( !string.IsNullOrEmpty( sectionKey ) )
			_lastApexPage.SelectSection( sectionKey );
		return true;
	}
}

/// <summary>
/// Native Sandbox Q-menu tab for Apex Legends: organized sidebar tree + Apex-styled Armory &amp; 3D Turntable Showcase +
/// native Sandbox <c>SpawnMenuIcon</c> grids for Vehicles, NPCs, Loot, Deployables, Armor/Meds, World Attachments &amp; Pickups.
/// </summary>
public sealed class ApexSpawnMenuPage : Panel
{
	private static StyleSheet _sheet;
	private static readonly Dictionary<string, Texture> _thumbCache = new( StringComparer.OrdinalIgnoreCase );
	private static readonly HashSet<string> _thumbFailed = new( StringComparer.OrdinalIgnoreCase );

	private Panel _sidebar;
	private Panel _workspace;
	private Label _heldLabel;
	private Label _toastLabel;
	private RealTimeSince _toastAge = 10f;

	// Native s&box engine thumb: loader queue (identical to Sandbox.ThumbnailLoader!)
	private readonly Queue<(string ThumbPath, string FallbackPath, Panel Target)> _thumbQueue = new();
	private int _thumbsInFlight;
	private const int MaxThumbsInFlight = 6;

	// Navigation & filter state
	private string _activeSection = "weapons:All";
	private string _searchQuery = "";
	private string _lastWeaponKey = "";
	private bool _initialized;

	private readonly Dictionary<string, Panel> _navItems = new( StringComparer.OrdinalIgnoreCase );
	private readonly HashSet<string> _collapsedGroups = new( StringComparer.OrdinalIgnoreCase );

	private static readonly (string Group, string Icon, (string Key, string Label, string Icon)[] Items)[] SidebarSections =
	[
		("WEAPONS", "target", [
			("weapons:All", "All Weapons", "apps"),
			("weapons:Assault", "Assault Rifles", "gps_fixed"),
			("weapons:SMG", "SMGs", "bolt"),
			("weapons:LMG", "LMGs", "fireplace"),
			("weapons:Marksman", "Marksman", "track_changes"),
			("weapons:Sniper", "Snipers", "my_location"),
			("weapons:Shotgun", "Shotguns", "blur_on"),
			("weapons:Pistol", "Pistols", "adjust"),
			("weapons:Exotic", "Exotics", "auto_awesome"),
			("weapons:Melee", "Melee", "sports_martial_arts"),
			("weapons:Ordnance", "Ordnance", "local_fire_department"),
		]),
		("LOADOUT", "tune", [
			("loadout:attachments", "Attachments", "extension"),
		]),
		("LEGENDS", "groups", [
			("legends:All", "All Legends", "groups"),
			("legends:Assault", "Assault", "local_fire_department"),
			("legends:Skirmisher", "Skirmisher", "directions_run"),
			("legends:Recon", "Recon", "visibility"),
			("legends:Support", "Support", "medical_services"),
			("legends:Controller", "Controller", "shield"),
			("legends:Special", "Special", "star"),
		]),
		("ENTITIES & NPCS", "category", [
			("spawn:vehicles", "Vehicles", "directions_car"),
			("spawn:world", "Doors & Traversal", "rocket_launch"),
			("spawn:npcs", "NPCs & Wildlife", "pets"),
			("spawn:containers", "Loot & Containers", "inventory_2"),
			("spawn:deployables", "Deployables", "deployed_code"),
			("spawn:armor_meds", "Armor & Meds", "health_and_safety"),
			("spawn:attachments", "Attachments (World)", "build"),
			("spawn:pickups", "Weapon Pickups", "shopping_bag"),
		]),
		("OPTIONS", "settings", [
			("options:settings", "Apex Settings", "tune"),
		]),
	];

	public ApexSpawnMenuPage()
	{
		AddClass( "apex-qtab-root" );
		_sheet ??= Sandbox.UI.StyleSheet.FromString( BuildCss() );
		StyleSheet.Add( _sheet );

		BuildShell();
	}

	private void BuildShell()
	{
		DeleteChildren( true );
		_navItems.Clear();

		var sidebarWrap = AddChild<Panel>( "aq-sidebar" );
		_sidebar = sidebarWrap.AddChild<Panel>( "aq-sidebar-scroll" );
		RebuildSidebar();

		var rightCol = AddChild<Panel>( "aq-main" );

		var topBar = rightCol.AddChild<Panel>( "aq-topbar" );
		_heldLabel = topBar.AddChild<Label>( "aq-held-pill" );
		_toastLabel = topBar.AddChild<Label>( "aq-toast" );
		_toastLabel.Style.Opacity = 0f;

		_workspace = rightCol.AddChild<Panel>( "aq-workspace" );
	}

	private bool IsLightTheme()
	{
		for ( var p = Parent; p is not null; p = p.Parent )
		{
			if ( p.HasClass( "sandbox-light" ) )
				return true;
		}
		return false;
	}

	private void RebuildSidebar()
	{
		if ( !_sidebar.IsValid() ) return;
		_sidebar.DeleteChildren( true );
		_navItems.Clear();

		foreach ( var (group, _, items) in SidebarSections )
		{
			var gName = group;
			var collapsed = _collapsedGroups.Contains( gName );

			var hdr = _sidebar.AddChild<Panel>( "aq-nav-header" );
			hdr.AddChild<Label>( "aq-nav-arrow" ).Text = collapsed ? "▸" : "▾";
			hdr.AddChild<Label>( "aq-nav-header-text" ).Text = gName;
			hdr.AddEventListener( "onclick", () =>
			{
				if ( !_collapsedGroups.Add( gName ) )
					_collapsedGroups.Remove( gName );
				RebuildSidebar();
			} );

			if ( collapsed ) continue;

			foreach ( var (key, label, icon) in items )
			{
				var k = key;
				var row = _sidebar.AddChild<Panel>( "aq-nav-item" );
				row.SetClass( "active", _activeSection == k );
				row.AddChild<IconPanel>( "aq-nav-icon" ).Text = icon;
				row.AddChild<Label>( "aq-nav-label" ).Text = label;
				row.AddEventListener( "onclick", () => SelectSection( k ) );
				_navItems[k] = row;
			}
		}
	}

	public void SelectSection( string sectionKey )
	{
		if ( string.IsNullOrEmpty( sectionKey ) ) return;
		_activeSection = sectionKey;
		_searchQuery = "";
		_thumbQueue.Clear();

		foreach ( var (k, row) in _navItems )
			if ( row.IsValid() ) row.SetClass( "active", k == _activeSection );

		RebuildWorkspace();
	}

	public override void Tick()
	{
		base.Tick();

		if ( !IsVisible )
			return;

		if ( !_initialized )
		{
			_initialized = true;
			_lastWeaponKey = GetActiveWeaponKey();
			UpdateHeldReadout();
			RebuildWorkspace();
		}

		var heldKey = GetActiveWeaponKey();
		if ( heldKey != _lastWeaponKey )
		{
			_lastWeaponKey = heldKey;
			UpdateHeldReadout();
			if ( _activeSection.StartsWith( "loadout:", StringComparison.OrdinalIgnoreCase ) )
				RebuildWorkspace();
		}

		if ( _toastLabel.IsValid() )
			_toastLabel.Style.Opacity = _toastAge < 2.4f ? 1f : Math.Clamp( 1f - (_toastAge - 2.4f) * 2f, 0f, 1f );

		PumpThumbnailQueue();
	}

	public override void OnDeleted()
	{
		base.OnDeleted();
		_thumbQueue.Clear();
	}

	private void ShowToast( string message )
	{
		if ( !_toastLabel.IsValid() ) return;
		_toastLabel.Text = message;
		_toastAge = 0f;
		_toastLabel.Style.Opacity = 1f;
	}

	private void UpdateHeldReadout()
	{
		if ( !_heldLabel.IsValid() ) return;
		var player = GetLocalPlayer();
		var held = GetActiveApexWeaponTitle( player );
		var legId = player?.Components.Get<ApexLegendController>()?.ActiveLegend ?? ApexLegendController.LocalActiveLegend;
		var leg = ApexLegendCatalog.All.FirstOrDefault( l => l.Id == legId )?.Name ?? legId.ToString();
		_heldLabel.Text = $"Legend: {leg}   •   Equipped: {held}";
	}

	// =========================================================================
	// WORKSPACE DISPATCH
	// =========================================================================
	private void RebuildWorkspace()
	{
		if ( !_workspace.IsValid() ) return;
		_workspace.DeleteChildren( true );
		_thumbQueue.Clear();

		UpdateHeldReadout();

		if ( _activeSection.StartsWith( "weapons:", StringComparison.OrdinalIgnoreCase ) )
			BuildWeaponsSection( _activeSection["weapons:".Length..] );
		else if ( _activeSection == "loadout:attachments" )
			BuildAttachmentsSection();
		else if ( _activeSection.StartsWith( "legends:", StringComparison.OrdinalIgnoreCase ) )
			BuildLegendsSection( _activeSection["legends:".Length..] );
		else if ( _activeSection.StartsWith( "spawn:", StringComparison.OrdinalIgnoreCase ) )
			BuildSpawnIconSection( _activeSection["spawn:".Length..] );
		else if ( _activeSection == "options:settings" )
			BuildOptionsSection();
	}

	// =========================================================================
	// 1. WEAPONS ARMORY SECTION
	// =========================================================================
	private void BuildWeaponsSection( string category )
	{
		var wrap = _workspace.AddChild<Panel>( "aq-full-col" );

		var toolbar = wrap.AddChild<Panel>( "aq-toolbar" );
		var search = toolbar.AddChild<TextEntry>( "aq-search" );
		search.Placeholder = "Search weapons, ammo, melee...";
		search.Text = _searchQuery;
		toolbar.AddChild<Label>( "aq-section-title" ).Text = category == "All" ? "All Weapons" : category;

		var grid = wrap.AddChild<Panel>( "aq-grid" );
		search.OnTextEdited = txt =>
		{
			_searchQuery = txt ?? "";
			PopulateWeaponsGrid( grid, category );
		};

		PopulateWeaponsGrid( grid, category );
	}

	private void PopulateWeaponsGrid( Panel grid, string category )
	{
		grid.DeleteChildren( true );
		var catalog = Weapons.GetMenuWeaponCatalog();
		var q = _searchQuery.Trim();

		foreach ( var entry in catalog )
		{
			if ( category != "All" && !entry.Category.Equals( category, StringComparison.OrdinalIgnoreCase ) )
				continue;
			if ( q.Length > 0 && !entry.Title.Contains( q, StringComparison.OrdinalIgnoreCase )
				&& !entry.Category.Contains( q, StringComparison.OrdinalIgnoreCase )
				&& !entry.Theme.ToString().Contains( q, StringComparison.OrdinalIgnoreCase ) )
				continue;

			var item = entry;
			var isMelee = item.Category.Equals( "Melee", StringComparison.OrdinalIgnoreCase );
			var isExotic = item.Category.Equals( "Exotic", StringComparison.OrdinalIgnoreCase );
			var accent = isMelee || isExotic
				? ApexMenuComponent.RarityColor( ApexLootRarity.Mythic )
				: ApexMenuComponent.ThemeColor( item.Theme );

			var card = grid.AddChild<Panel>( "aq-tile" );

			var thumbWrap = card.AddChild<Panel>( "aq-tile-thumb" );
			var thumbPanel = thumbWrap.AddChild<Panel>( "aq-tile-img" );
			var pickupThumb = !isMelee && !isExotic && !item.Category.Equals( "Ordnance", StringComparison.OrdinalIgnoreCase )
				? $"thumb:mount://r5/entities/items/spawn_{item.PrefabName}.prefab"
				: $"thumb:mount://r5/entities/weapons/{item.PrefabName}.prefab";
			var fallbackThumb = NormalizeThumbPath( item.BaseViewPath );
			RequestNativeThumb( thumbPanel, pickupThumb, fallbackThumb );
			var accentBar = thumbWrap.AddChild<Panel>( "aq-tile-accent" );
			accentBar.Style.BackgroundColor = accent;

			var titleLbl = card.AddChild<Label>( "aq-tile-title" );
			titleLbl.Text = item.Title;
			var subLbl = card.AddChild<Label>( "aq-tile-sub" );
			subLbl.Text = item.Category;

			card.AddEventListener( "onclick", () => GiveWeapon( item ) );
			card.AddEventListener( "onrightclick", () => SpawnWeaponPickup( item ) );
		}
	}

	private void GiveWeapon( Weapons.MenuWeaponEntry entry )
	{
		var player = GetLocalPlayer();
		if ( !player.IsValid() )
		{
			ShowToast( "No local player found" );
			return;
		}
		ApexPlayerSystems.EnsureForPlayer( player );

		var prefabPath = $"mount://r5/entities/weapons/{entry.PrefabName}.prefab";
		var prefab = GameObject.GetPrefab( prefabPath );
		if ( !prefab.IsValid() )
		{
			ShowToast( $"Weapon prefab not ready: {entry.Title}" );
			return;
		}

		var inventory = player.GameObject.Root.GetComponentInChildren<BaseInventoryComponent>();
		if ( !inventory.IsValid() )
		{
			prefab.Clone( new CloneConfig { Transform = new Transform( player.WorldPosition + Vector3.Up * 36f ), StartEnabled = true } );
			ShowToast( $"SPAWNED {entry.Title.ToUpperInvariant()}" );
			return;
		}

		BaseInventoryItem targetItem = null;
		foreach ( var existing in inventory.Items )
		{
			if ( !existing.IsValid() ) continue;
			if ( existing is ApexFirearm af && string.Equals( af.ScriptName, entry.ScriptName, StringComparison.OrdinalIgnoreCase ) )
			{
				targetItem = existing;
				break;
			}
			if ( string.Equals( existing.DisplayName, entry.Title, StringComparison.OrdinalIgnoreCase )
				|| existing.GameObject.PrefabInstanceSource?.EndsWith( $"/{entry.PrefabName}.prefab", StringComparison.OrdinalIgnoreCase ) == true )
			{
				targetItem = existing;
				break;
			}
		}

		if ( !targetItem.IsValid() )
		{
			targetItem = inventory.Pickup( prefab );
			if ( !targetItem.IsValid() )
			{
				var clone = prefab.Clone( new CloneConfig { Transform = new Transform( player.WorldPosition + Vector3.Up * 36f ), StartEnabled = true } );
				if ( clone.GetComponent<BaseInventoryItem>() is { } clonedItem )
				{
					if ( !inventory.Add( clonedItem ) )
						inventory.PickupWorldItem( clonedItem );
					targetItem = clonedItem;
				}
			}
		}

		if ( targetItem.IsValid() )
		{
			if ( targetItem is ApexFirearm firearm && firearm.PrimaryAmmoType is not null )
				inventory.GiveAmmo( firearm.PrimaryAmmoType, Math.Max( firearm.PrimaryClipSize * 4, 120 ) );
			inventory.Switch( targetItem, allowHolster: false );
			_lastWeaponKey = entry.ScriptName;
			ShowToast( $"EQUIPPED {entry.Title.ToUpperInvariant()}" );
			ApexMilesPlayer.Play( "UI_InGame_Inventory_Select", player.GameObject, world: false, volume: 0.45f );
			UpdateHeldReadout();
		}
		else
		{
			ShowToast( $"Could not equip {entry.Title}" );
		}
	}

	private void SpawnWeaponPickup( Weapons.MenuWeaponEntry entry )
	{
		var player = GetLocalPlayer();
		if ( !player.IsValid() ) return;
		var pickupPath = $"mount://r5/entities/items/spawn_{entry.PrefabName}.prefab";
		if ( TrySandboxSpawn( $"mountprefab:{pickupPath}" ) )
		{
			ShowToast( $"SPAWNED {entry.Title.ToUpperInvariant()} PICKUP" );
			return;
		}
		var prefab = GameObject.GetPrefab( pickupPath );
		if ( prefab.IsValid() )
		{
			var aim = player.EyeTransform;
			var tr = player.Scene.Trace.Ray( aim.Position, aim.Position + aim.Forward * 160f ).WithoutTags( "player" ).Run();
			var pos = tr.Hit ? tr.HitPosition + Vector3.Up * 12f : aim.Position + aim.Forward * 96f;
			prefab.Clone( new CloneConfig { Transform = new Transform( pos ), StartEnabled = true } );
			ShowToast( $"SPAWNED {entry.Title.ToUpperInvariant()} PICKUP" );
		}
	}

	// =========================================================================
	// 2. WEAPON ATTACHMENTS SECTION (STRICT 1:1 PER-WEAPON SLOTS)
	// =========================================================================
	private void BuildAttachmentsSection()
	{
		var player = GetLocalPlayer();
		var firearm = GetActiveFirearm( player );
		if ( firearm is null )
		{
			BuildEmptyState( "No Apex Firearm Equipped", "Equip any Apex Legends firearm in the Weapons section to customize its authentic 1:1 attachment slots." );
			return;
		}

		var left = _workspace.AddChild<Panel>( "aq-full-col" );

		var topBar = left.AddChild<Panel>( "aq-toolbar" );
		topBar.AddChild<Label>( "aq-section-title" ).Text = $"{GetActiveApexWeaponTitle( player )} — Attachments";

		var btnGrp = topBar.AddChild<Panel>( "aq-pills" );
		var goldBtn = btnGrp.AddChild<Label>( "aq-action-btn aq-gold-btn" );
		goldBtn.Text = "Max Gold Kit";
		goldBtn.AddEventListener( "onclick", () =>
		{
			foreach ( ApexAttachmentSlot slot in Enum.GetValues<ApexAttachmentSlot>() )
			{
				var compatible = ApexAttachments.Catalog.Where( a => a.Slot == slot && firearm.CanEquipAttachment( a, out _ ) ).ToList();
				if ( compatible.Count == 0 ) continue;
				var best = slot == ApexAttachmentSlot.Optic
					? compatible.FirstOrDefault( a => a.Id == "optic_hcog_bruiser" ) ?? compatible.OrderByDescending( a => a.Rarity ).First()
					: compatible.OrderByDescending( a => a.Rarity ).First();
				firearm.TryEquipAttachment( best, out _ );
			}
			ShowToast( $"Equipped Gold Kit on {GetActiveApexWeaponTitle( player )}" );
			RebuildWorkspace();
		} );

		var stripBtn = btnGrp.AddChild<Label>( "aq-action-btn" );
		stripBtn.Text = "Strip All";
		stripBtn.AddEventListener( "onclick", () =>
		{
			foreach ( ApexAttachmentSlot slot in Enum.GetValues<ApexAttachmentSlot>() )
				firearm.RemoveAttachment( slot );
			ShowToast( $"Stripped attachments from {GetActiveApexWeaponTitle( player )}" );
			RebuildWorkspace();
		} );

		var scroll = left.AddChild<Panel>( "aq-scroll-col" );
		foreach ( ApexAttachmentSlot slot in Enum.GetValues<ApexAttachmentSlot>() )
		{
			var compatible = ApexAttachments.Catalog.Where( a => a.Slot == slot && firearm.CanEquipAttachment( a, out _ ) ).ToList();
			if ( compatible.Count == 0 ) continue;

			var label = slot.ToString();
			var group = scroll.AddChild<Panel>( "aq-attach-group" );
			var cur = ApexMenuComponent.GetEquippedInSlot( firearm, slot );
			var hdr = group.AddChild<Panel>( "aq-attach-hdr" );
			hdr.AddChild<Label>( "aq-attach-title" ).Text = label;
			hdr.AddChild<Label>( "aq-attach-cur" ).Text = cur is not null ? cur.Title : "None";

			var row = group.AddChild<Panel>( "aq-attach-row" );
			var capturedSlot = slot;
			var noneBtn = row.AddChild<Panel>( "aq-attach-card" );
			noneBtn.SetClass( "selected", cur is null );
			noneBtn.AddChild<Label>( "aq-attach-name" ).Text = "None";
			noneBtn.AddEventListener( "onclick", () =>
			{
				firearm.RemoveAttachment( capturedSlot );
				ShowToast( $"Removed {label}" );
				RebuildWorkspace();
			} );

			foreach ( var a in compatible )
			{
				var att = a;
				var isEq = cur is not null && cur.Id == att.Id;
				var rc = ApexMenuComponent.RarityColor( att.Rarity );

				var btn = row.AddChild<Panel>( "aq-attach-card" );
				btn.SetClass( "selected", isEq );
				btn.Style.BorderLeftColor = rc;
				if ( isEq ) btn.Style.BorderColor = rc;
				if ( !string.IsNullOrEmpty( att.LootModel ) )
				{
					var attThumb = btn.AddChild<Panel>( "aq-attach-thumb" );
					RequestNativeThumb( attThumb, NormalizeThumbPath( att.LootModel ), null );
				}
				var attText = btn.AddChild<Panel>( "aq-attach-text" );
				attText.AddChild<Label>( "aq-attach-name" ).Text = att.Title;
				var sub = attText.AddChild<Label>( "aq-attach-tier" );
				sub.Text = ApexMenuComponent.RarityName( att.Rarity );
				sub.Style.FontColor = rc;

				btn.AddEventListener( "onclick", () =>
				{
					if ( firearm.TryEquipAttachment( att, out _ ) )
					{
						ShowToast( $"Equipped {att.Title}" );
						RebuildWorkspace();
					}
				} );
			}
		}
	}

	// =========================================================================
	// 3. LEGENDS SECTION
	// =========================================================================
	private void BuildLegendsSection( string legendClass )
	{
		var player = GetLocalPlayer();
		var legCtrl = player?.Components.Get<ApexLegendController>();
		var activeId = legCtrl?.ActiveLegend ?? ApexLegendController.LocalActiveLegend;

		var left = _workspace.AddChild<Panel>( "aq-full-col" );

		var toolbar = left.AddChild<Panel>( "aq-toolbar" );
		var search = toolbar.AddChild<TextEntry>( "aq-search" );
		search.Placeholder = "Search legends & abilities...";
		search.Text = _searchQuery;
		toolbar.AddChild<Label>( "aq-section-title" ).Text = legendClass == "All" ? "All Legends" : $"{legendClass} Legends";

		var grid = left.AddChild<Panel>( "aq-grid" );
		search.OnTextEdited = txt =>
		{
			_searchQuery = txt ?? "";
			PopulateLegendsGrid( grid, legendClass, activeId );
		};

		PopulateLegendsGrid( grid, legendClass, activeId );
	}

	private void PopulateLegendsGrid( Panel grid, string legendClass, ApexLegendId activeId )
	{
		grid.DeleteChildren( true );
		var q = _searchQuery.Trim();

		foreach ( var leg in ApexLegendCatalog.All )
		{
			if ( legendClass != "All" && !leg.Class.ToString().Equals( legendClass, StringComparison.OrdinalIgnoreCase ) )
				continue;
			if ( q.Length > 0 && !leg.Name.Contains( q, StringComparison.OrdinalIgnoreCase )
				&& !leg.PassiveName.Contains( q, StringComparison.OrdinalIgnoreCase )
				&& !leg.TacticalName.Contains( q, StringComparison.OrdinalIgnoreCase )
				&& !leg.UltimateName.Contains( q, StringComparison.OrdinalIgnoreCase ) )
				continue;

			var l = leg;
			var isCur = l.Id == activeId;

			var card = grid.AddChild<Panel>( "aq-tile" );
			card.SetClass( "selected", isCur );

			var thumbWrap = card.AddChild<Panel>( "aq-tile-thumb" );
			var portrait = ApexLegendCatalog.LoadPortraitTexture( l.Id );
			if ( portrait is { IsValid: true } )
			{
				var portraitImg = thumbWrap.AddChild<Image>( "aq-tile-img aq-portrait-img" );
				portraitImg.Texture = portrait;
			}
			else
			{
				var thumbPanel = thumbWrap.AddChild<Panel>( "aq-tile-img" );
				RequestNativeThumb( thumbPanel, NormalizeThumbPath( l.ModelPath ), null );
			}
			var accentBar = thumbWrap.AddChild<Panel>( "aq-tile-accent" );
			accentBar.Style.BackgroundColor = l.Accent;

			card.AddChild<Label>( "aq-tile-title" ).Text = l.Name;
			var cls = card.AddChild<Label>( "aq-tile-sub" );
			cls.Text = l.Class.ToString();
			cls.Style.FontColor = l.Accent;

			card.AddEventListener( "onclick", () =>
			{
				var player = GetLocalPlayer();
				if ( !player.IsValid() ) return;
				ApexPlayerSystems.EnsureForPlayer( player );
				player.Components.Get<ApexLegendController>()?.SelectLegend( l.Id );
				ShowToast( $"Selected Legend: {l.Name}" );
				UpdateHeldReadout();
				PopulateLegendsGrid( grid, legendClass, l.Id );
			} );
		}
	}

	// =========================================================================
	// 4. NATIVE SANDBOX SPAWNMENUICON GRIDS (VEHICLES, NPCS, LOOT, DEPLOYABLES, ARMOR/MEDS, ATTACHMENTS, PICKUPS)
	// =========================================================================
	private void BuildSpawnIconSection( string bucket )
	{
		var wrap = _workspace.AddChild<Panel>( "aq-full-col" );
		var title = bucket switch
		{
			"vehicles" => "APEX VEHICLES",
			"world" => "DOORS, GRAV CANNONS, LIFTS & JUMP TOWERS",
			"npcs" => "APEX NPCS & WILDLIFE",
			"containers" => "LOOT BINS, CARE PACKAGES & PROPS",
			"deployables" => "LEGEND DEPLOYABLES",
			"armor_meds" => "EVO SHIELDS, HELMETS & CONSUMABLES",
			"attachments" => "WORLD ATTACHMENTS & HOP-UPS",
			"pickups" => "WORLD WEAPON PICKUPS",
			_ => "APEX ENTITIES"
		};

		var toolbar = wrap.AddChild<Panel>( "aq-toolbar" );
		var search = toolbar.AddChild<TextEntry>( "aq-search" );
		search.Placeholder = $"Search {title.ToLowerInvariant()}...";
		search.Text = _searchQuery;
		toolbar.AddChild<Label>( "aq-section-title" ).Text = title;

		var grid = wrap.AddChild<Panel>( "aq-icon-grid labeled-grid" );
		search.OnTextEdited = txt =>
		{
			_searchQuery = txt ?? "";
			PopulateSpawnIconGrid( grid, bucket );
		};

		PopulateSpawnIconGrid( grid, bucket );
	}

	private void PopulateSpawnIconGrid( Panel grid, string bucket )
	{
		grid.DeleteChildren( true );
		var q = _searchQuery.Trim();
		var mount = Sandbox.Mounting.Directory.Get( "r5" );
		if ( mount is null || !mount.IsMounted )
		{
			BuildEmptyState( "APEX LEGENDS NOT MOUNTED", "Mount Apex Legends to spawn its vehicles, NPCs, and items." );
			return;
		}

		// Collect matching mounted r5 prefabs & resolve friendly titles from Entities.All + Weapons!
		var titleByPath = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var def in Entities.All )
		{
			if ( string.Equals( def.Game, "r5", StringComparison.OrdinalIgnoreCase ) && !string.IsNullOrEmpty( def.Title ) )
				titleByPath[def.Path] = def.Title;
		}
		foreach ( var w in Weapons.GetMenuWeaponCatalog() )
			titleByPath[$"mount://r5/entities/items/spawn_{w.PrefabName}.prefab"] = $"{w.Title} Pickup";

		var items = new List<(string Path, string Title)>();
		foreach ( var res in mount.Resources )
		{
			if ( res.Type != Sandbox.Mounting.ResourceType.PrefabFile )
				continue;

			var path = res.Path;
			var file = System.IO.Path.GetFileNameWithoutExtension( path );
			if ( !MatchesSpawnBucket( path, file, bucket ) )
				continue;

			var displayTitle = titleByPath.TryGetValue( path, out var t ) ? t : PrettifyPrefabName( file );
			if ( q.Length > 0 && !displayTitle.Contains( q, StringComparison.OrdinalIgnoreCase ) && !file.Contains( q, StringComparison.OrdinalIgnoreCase ) )
				continue;

			items.Add( (path, displayTitle) );
		}

		items.Sort( ( a, b ) => string.Compare( a.Title, b.Title, StringComparison.OrdinalIgnoreCase ) );

		if ( items.Count == 0 )
		{
			var empty = grid.AddChild<Label>( "aq-empty-inline" );
			empty.Text = "No matching items in this category.";
			return;
		}

		var iconType = Game.TypeLibrary.GetType( "Sandbox.SpawnMenuIcon" );
		foreach ( var (path, displayTitle) in items )
		{
			var ident = $"mountprefab:{path}";
			if ( iconType is not null && iconType.Create<Panel>() is { } nativeIcon )
			{
				iconType.GetProperty( "Ident" )?.SetValue( nativeIcon, ident );
				iconType.GetProperty( "Title" )?.SetValue( nativeIcon, displayTitle );
				// Native SpawnMenuIcon has width:100% height:100% flex-grow:1 expecting a fixed cell wrapper!
				var cell = grid.AddChild<Panel>( "aq-spawn-cell" );
				cell.AddChild( nativeIcon );
			}
			else
			{
				// Fallback button if SpawnMenuIcon isn't available
				var p = path;
				var dt = displayTitle;
				var card = grid.AddChild<Panel>( "aq-tile" );
				card.AddChild<Label>( "aq-tile-title" ).Text = dt;
				card.AddEventListener( "onclick", () =>
				{
					if ( TrySandboxSpawn( ident ) )
						ShowToast( $"SPAWNED {dt.ToUpperInvariant()}" );
					else if ( GetLocalPlayer() is { } pl && GameObject.GetPrefab( p ) is { } pf )
					{
						var aim = pl.EyeTransform;
						var tr = pl.Scene.Trace.Ray( aim.Position, aim.Position + aim.Forward * 240f ).WithoutTags( "player" ).Run();
						pf.Clone( new CloneConfig { Transform = new Transform( tr.Hit ? tr.HitPosition : aim.Position + aim.Forward * 120f ), StartEnabled = true } );
						ShowToast( $"SPAWNED {dt.ToUpperInvariant()}" );
					}
				} );
			}
		}
	}

	private static bool MatchesSpawnBucket( string path, string file, string bucket )
	{
		var isNpc = path.Contains( "/entities/npcs/", StringComparison.OrdinalIgnoreCase );
		var isItem = path.Contains( "/entities/items/", StringComparison.OrdinalIgnoreCase );
		if ( !isNpc && !isItem )
			return false;

		return bucket switch
		{
			"npcs" => isNpc,
			"vehicles" => isItem && file.Equals( "r5_trident", StringComparison.OrdinalIgnoreCase ),
			"world" => isItem && file is "r5_door_single" or "r5_door_double" or "r5_door_metal" or "r5_door_sliding" or "r5_door_blast" or "r5_door_vertical"
				or "r5_gravity_cannon" or "r5_gravity_launcher" or "r5_horizontal_launcher"
				or "r5_gravity_lift" or "r5_jump_tower",
			"containers" => isItem && file is "r5_loot_bin" or "r5_care_package" or "r5_death_box" or "r5_replicator" or "r5_nessie" or "r5_legend_terminal",
			"deployables" => isItem && file is "r5_jump_pad" or "r5_caustic_trap" or "r5_lifeline_drone" or "r5_amped_cover" or "r5_mounted_sheila",
			"armor_meds" => isItem && file.StartsWith( "r5_loot_", StringComparison.OrdinalIgnoreCase ) && !file.Equals( "r5_loot_bin", StringComparison.OrdinalIgnoreCase ),
			"attachments" => isItem && file.StartsWith( "r5_attach_", StringComparison.OrdinalIgnoreCase ),
			"pickups" => isItem && file.StartsWith( "spawn_", StringComparison.OrdinalIgnoreCase ),
			_ => false
		};
	}

	private static string PrettifyPrefabName( string file )
	{
		var s = file;
		if ( s.StartsWith( "spawn_", StringComparison.OrdinalIgnoreCase ) ) s = s[6..] + " Pickup";
		else if ( s.StartsWith( "r5_attach_", StringComparison.OrdinalIgnoreCase ) ) s = s[10..];
		else if ( s.StartsWith( "r5_loot_", StringComparison.OrdinalIgnoreCase ) ) s = s[8..];
		else if ( s.StartsWith( "r5_", StringComparison.OrdinalIgnoreCase ) ) s = s[3..];
		return System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase( s.Replace( '_', ' ' ) );
	}

	// =========================================================================
	// 6. OPTIONS & SANDBOX UTILITIES SECTION
	// =========================================================================
	private void BuildOptionsSection()
	{
		var scroll = _workspace.AddChild<Panel>( "aq-scroll-col aq-options-pad" );
		var wrap = scroll.AddChild<Panel>( "aq-settings-wrap" );
		var curScale = ApexStaticPropLoader.EffectiveRadiusScale;

		// Header Banner with live status badges
		var hero = wrap.AddChild<Panel>( "aq-set-hero" );
		var heroLeft = hero.AddChild<Panel>( "aq-set-hero-left" );
		heroLeft.AddChild<Label>( "aq-set-hero-title" ).Text = "Apex Legends Settings";
		heroLeft.AddChild<Label>( "aq-set-hero-sub" ).Text = "Configure third-person Legend avatar, map streaming, and sandbox tools.";

		var heroBadges = hero.AddChild<Panel>( "aq-set-hero-badges" );
		var bodyModeLabel = ApexLegendBody.BodyMode switch
		{
			ApexLegend3PMode.AlwaysOn => "Always On",
			ApexLegend3PMode.ApexWeaponsOnly => "Apex Weapons",
			_ => "Off"
		};
		var curMapVol = ApexMapAudio.EffectiveVolume;
		var curMapVolPct = (int)MathF.Round( curMapVol * 100f );
		AddStatusBadge( heroBadges, "1P Hands", ApexViewModel.UseSandboxHands ? "s&box" : "Legend", true );
		AddStatusBadge( heroBadges, "3P Legend", bodyModeLabel, ApexLegendBody.BodyMode != ApexLegend3PMode.Off );
		AddStatusBadge( heroBadges, "HDR LUTs", ApexColorGrading.HdrLutsEnabled ? "On" : "Off", ApexColorGrading.HdrLutsEnabled );
		AddStatusBadge( heroBadges, "Map Audio", curMapVolPct > 0 ? $"{curMapVolPct}%" : "Off", curMapVolPct > 0 );
		AddStatusBadge( heroBadges, "Radius", $"{curScale:0.00}x", true );

		// 2-Column Responsive Card Grid
		var grid = wrap.AddChild<Panel>( "aq-set-grid" );

		// Card 1: Third-Person Legend Avatar
		var avatarCard = AddSettingsCard( grid, "person", "3rd-Person Legend Model", "Swap your 3rd-person avatar to your selected Apex Legend with bone-merged weapons & 3P animations." );
		var modeSeg = avatarCard.AddChild<Panel>( "aq-seg-bar" );
		foreach ( var (mode, label) in new[]
		{
			(ApexLegend3PMode.ApexWeaponsOnly, "Apex Weapons"),
			(ApexLegend3PMode.AlwaysOn, "Always On"),
			(ApexLegend3PMode.Off, "Off (Default)"),
		} )
		{
			var m = mode;
			var isCur = ApexLegendBody.BodyMode == m;
			var btn = modeSeg.AddChild<Panel>( "aq-seg-btn" );
			btn.SetClass( "selected", isCur );
			btn.AddChild<Label>( "aq-seg-label" ).Text = label;
			btn.AddEventListener( "onclick", () =>
			{
				ApexLegendBody.BodyMode = m;
				ShowToast( $"3P Legend Model: {label}" );
				RebuildWorkspace();
			} );
		}
		avatarCard.AddChild<Label>( "aq-set-hint" ).Text = "In 1st person, renders ShadowsOnly for a grounded Legend shadow with zero camera clipping.";

		// Card 2: Quick Sandbox Utilities
		var utilCard = AddSettingsCard( grid, "handyman", "Sandbox Utilities", "Quick actions for testing weapons, ammo, and Legend abilities." );
		var utilGrid = utilCard.AddChild<Panel>( "aq-util-grid" );

		AddIconActionBtn( utilGrid, "tune", "Fire Mode [T]", () =>
		{
			var w = GetActiveFirearm( GetLocalPlayer() );
			if ( w is not null && w.ToggleFireMode() )
				ShowToast( $"Fire Mode: {w.FireModeLabel}" );
			else
				ShowToast( "Current weapon has a single fire mode" );
		} );

		AddIconActionBtn( utilGrid, "inventory_2", "Refill Ammo", () =>
		{
			var pl = GetLocalPlayer();
			var w = GetActiveFirearm( pl );
			if ( w is not null )
			{
				w.Clip1 = w.PrimaryClipSize;
				var inv = pl?.GameObject.Root.GetComponentInChildren<BaseInventoryComponent>();
				if ( inv.IsValid() && w.PrimaryAmmoType is not null )
					inv.GiveAmmo( w.PrimaryAmmoType, 300 );
				ShowToast( "Refilled Magazine & Reserve Ammo" );
			}
			else ShowToast( "Hold an Apex firearm to refill ammo" );
		} );

		AddIconActionBtn( utilGrid, "bolt", "Reset Cooldowns", () =>
		{
			var l = GetLocalPlayer()?.Components.Get<ApexLegendController>();
			if ( l is not null ) { l.SelectLegend( l.ActiveLegend ); ShowToast( "Tactical & Ultimate Ready" ); }
		} );

		// Card 3: First-Person Weapon Hands
		var handsCard = AddSettingsCard( grid, "back_hand", "1st-Person Weapon Hands",
			"Retarget Apex weapon animations onto s&box's first-person hands, or use your active Legend's arms." );
		var handsSeg = handsCard.AddChild<Panel>( "aq-seg-bar" );
		foreach ( var (useSandbox, label) in new[]
		{
			(true, "s&box Hands (Default)"),
			(false, "Legend Hands"),
		} )
		{
			var sb = useSandbox;
			var btn = handsSeg.AddChild<Panel>( "aq-seg-btn" );
			btn.SetClass( "selected", ApexViewModel.UseSandboxHands == sb );
			btn.AddChild<Label>( "aq-seg-label" ).Text = label;
			btn.AddEventListener( "onclick", () =>
			{
				ApexViewModel.UseSandboxHands = sb;
				ShowToast( sb ? "1P Hands: s&box Hands" : "1P Hands: Legend Hands" );
				RebuildWorkspace();
			} );
		}
		handsCard.AddChild<Label>( "aq-set-hint" ).Text = "Switches live on your currently held weapon while keeping all Apex reloads, ADS, and inspects.";

		// Card 4: Map Color Grading (HDR LUTs)
		var lutCard = AddSettingsCard( grid, "palette", "Map Color Grading (HDR LUTs)",
			"Apply each Apex map's authored .raw_hdr color-correction LUTs (global & local volumes). Updates live without reloading." );
		var lutSeg = lutCard.AddChild<Panel>( "aq-seg-bar" );
		foreach ( var (enabled, label) in new[]
		{
			(false, "Off (Default)"),
			(true, "On (Map HDR LUTs)"),
		} )
		{
			var en = enabled;
			var btn = lutSeg.AddChild<Panel>( "aq-seg-btn" );
			btn.SetClass( "selected", ApexColorGrading.HdrLutsEnabled == en );
			btn.AddChild<Label>( "aq-seg-label" ).Text = label;
			btn.AddEventListener( "onclick", () =>
			{
				ApexColorGrading.HdrLutsEnabled = en;
				ApexColorGrading.RefreshScene( Game.ActiveScene );
				ShowToast( en ? "Map HDR LUTs: Enabled" : "Map HDR LUTs: Disabled" );
				RebuildWorkspace();
			} );
		}

		// Card 4b: Map Ambient Audio Volume
		var audioCard = AddSettingsCard( grid, "volume_up", "Map Ambient Audio",
			"Master volume for Apex map soundscapes and 3D environmental emitters (wind, rivers, ocean, creaks). Updates live." );
		var audioSliderRow = audioCard.AddChild<Panel>( "aq-slider-row" );
		var audioValLabel = audioSliderRow.AddChild<Label>( "aq-slider-val" );
		audioValLabel.Text = $"{curMapVolPct}%";
		var audioSlider = new ApexVolumeSlider( curMapVol, v =>
		{
			var rounded = MathF.Round( Math.Clamp( v, 0f, 1f ) * 100f ) / 100f;
			ApexMapAudio.MapAudioVolume = rounded;
			audioValLabel.Text = $"{(int)MathF.Round( rounded * 100f )}%";
		} );
		audioSliderRow.AddChild( audioSlider );

		var audioPresets = audioCard.AddChild<Panel>( "aq-seg-bar" );
		foreach ( var (vol, label) in new (float, string)[]
		{
			(0.00f, "Mute"),
			(0.10f, "10%"),
			(0.20f, "20% (Default)"),
			(0.50f, "50%"),
			(1.00f, "100%"),
		} )
		{
			var v = vol;
			var btn = audioPresets.AddChild<Panel>( "aq-seg-btn" );
			btn.SetClass( "selected", MathF.Abs( curMapVol - v ) < 0.025f );
			btn.AddChild<Label>( "aq-seg-label" ).Text = label;
			btn.AddEventListener( "onclick", () =>
			{
				ApexMapAudio.MapAudioVolume = v;
				ShowToast( v <= 0.001f ? "Map Ambient Audio: Muted" : $"Map Ambient Audio: {(int)MathF.Round( v * 100f )}%" );
				RebuildWorkspace();
			} );
		}

		// Card 5 (Full Width): Map Streaming & Memory
		var propLoader = Game.ActiveScene?.GetAllComponents<ApexStaticPropLoader>().FirstOrDefault();
		const float minMeters = 75f;
		const float maxMeters = 1500f;
		var curMeters = ApexStaticPropLoader.RadiusMetersAtScale( curScale );
		var nearM = (int)MathF.Round( ApexStaticPropLoader.BaseNearLoadRadius * curScale / ApexStaticPropLoader.UnitsPerMeter );
		var grassM = (int)MathF.Round( ApexStaticPropLoader.BaseGrassLoadRadius * curScale / ApexStaticPropLoader.UnitsPerMeter );
		var streamCard = AddSettingsCard( grid, "radar", $"BR Map Streaming Radius ({curMeters:N0}m)",
			$"Circular load distance around camera (updates live)  •  Props: {curMeters:N0}m  •  Small: {nearM:N0}m  •  Grass: {grassM:N0}m", wide: true );

		var streamSliderRow = streamCard.AddChild<Panel>( "aq-slider-row" );
		var streamValLabel = streamSliderRow.AddChild<Label>( "aq-slider-val" );
		streamValLabel.Text = $"{curMeters:N0}m";
		var initFrac = Math.Clamp( (curMeters - minMeters) / (maxMeters - minMeters), 0f, 1f );
		var streamSlider = new ApexVolumeSlider( initFrac, frac =>
		{
			var meters = MathF.Round( MathX.Lerp( minMeters, maxMeters, Math.Clamp( frac, 0f, 1f ) ) / 25f ) * 25f;
			ApexStaticPropLoader.StreamRadiusScale = ApexStaticPropLoader.ScaleFromMeters( meters );
			streamValLabel.Text = $"{(int)meters:N0}m";
		} );
		streamSliderRow.AddChild( streamSlider );

		var radPresets = streamCard.AddChild<Panel>( "aq-seg-bar" );
		foreach ( var (label, meters) in new (string, float)[]
		{
			( "150m", 150f ),
			( "300m (Default)", 300f ),
			( "600m", 600f ),
			( "1,000m", 1000f ),
			( "1,500m (Max)", 1500f ),
		} )
		{
			var targetM = meters;
			var btn = radPresets.AddChild<Panel>( "aq-seg-btn" );
			btn.SetClass( "selected", MathF.Abs( curMeters - targetM ) <= 18f );
			btn.AddChild<Label>( "aq-seg-label" ).Text = label;
			btn.AddEventListener( "onclick", () =>
			{
				ApexStaticPropLoader.StreamRadiusScale = ApexStaticPropLoader.ScaleFromMeters( targetM );
				ShowToast( $"Streaming Radius: {(int)targetM:N0}m" );
				RebuildWorkspace();
			} );
		}

		if ( propLoader is { IsStreamingActive: true } )
		{
			streamCard.AddChild<Label>( "aq-set-hint" ).Text =
				$"Active Props: {propLoader.ActiveSceneModelCount:N0} / {propLoader.TotalEntryCount:N0}  •  Pooled: {propLoader.PooledSceneModelCount:N0}";
		}

		// Card 6 (Full Width): Selective RPak Streaming & Memory
		if ( (Sandbox.Mounting.Directory.Get( "r5" ) as ApexMount)?.Assets is { } r5Assets )
		{
			var mem = r5Assets.GetMemoryStats();
			var memCard = AddSettingsCard( grid, "memory", "RPak Streaming & Memory", "On-demand asset streaming cache status across mounted Apex Legends RPaks.", wide: true );
			var statsRow = memCard.AddChild<Panel>( "aq-stat-row" );
			AddStatChip( statsRow, "Active Map", string.IsNullOrEmpty( mem.ActiveMap ) ? "None" : mem.ActiveMap );
			AddStatChip( statsRow, "Resident RPaks", $"{mem.ResidentPaks} ({mem.ResidentPakBytes / (1024f * 1024f):0.0} MB)" );
			AddStatChip( statsRow, "BSP Wraps", $"{mem.WrapBytes / (1024f * 1024f):0.0} MB" );
			AddStatChip( statsRow, "StarPaks Open", mem.OpenStarPaks.ToString() );

			var footer = memCard.AddChild<Panel>( "aq-mem-footer" );
			var pakList = mem.PakSummaries.Length > 0 ? string.Join( ", ", mem.PakSummaries ) : "None resident (idle-evicted)";
			footer.AddChild<Label>( "aq-mem-list" ).Text = $"Loaded: {pakList}";
			AddIconActionBtn( footer, "cleaning_services", "Trim RPak Cache", () =>
			{
				var freed = r5Assets.TrimIdlePaks( forceAll: true );
				ShowToast( freed > 0 ? $"Freed {freed / (1024f * 1024f):0.0} MB of RPak Cache" : "RPak Cache Already Clean" );
				RebuildWorkspace();
			} );
		}
	}

	private sealed class ApexVolumeSlider : Panel
	{
		private readonly Panel _track;
		private readonly Panel _fill;
		private readonly Panel _thumb;
		private readonly Action<float> _onChanged;
		private float _value;
		private bool _dragging;

		public ApexVolumeSlider( float initial, Action<float> onChanged )
		{
			AddClass( "aq-slider" );
			_onChanged = onChanged;
			_track = AddChild<Panel>( "aq-slider-track" );
			_fill = _track.AddChild<Panel>( "aq-slider-fill" );
			_thumb = _track.AddChild<Panel>( "aq-slider-thumb" );
			SetValue( initial, notify: false );
		}

		private void SetValue( float v, bool notify )
		{
			_value = Math.Clamp( v, 0f, 1f );
			var pct = _value * 100f;
			_fill.Style.Width = Length.Percent( pct );
			_thumb.Style.Left = Length.Percent( pct );
			if ( notify )
				_onChanged?.Invoke( _value );
		}

		private void UpdateFromPointer()
		{
			var rect = _track.Box.Rect;
			if ( rect.Width <= 1f ) return;
			var t = (Mouse.Position.x - rect.Left) / rect.Width;
			SetValue( t, notify: true );
		}

		protected override void OnMouseDown( MousePanelEvent e )
		{
			base.OnMouseDown( e );
			_dragging = true;
			SetClass( "dragging", true );
			UpdateFromPointer();
		}

		protected override void OnMouseMove( MousePanelEvent e )
		{
			base.OnMouseMove( e );
			if ( _dragging )
				UpdateFromPointer();
		}

		protected override void OnMouseUp( MousePanelEvent e )
		{
			base.OnMouseUp( e );
			_dragging = false;
			SetClass( "dragging", false );
		}

		public override void Tick()
		{
			base.Tick();
			if ( !_dragging )
				return;
			if ( !HasActive )
			{
				_dragging = false;
				SetClass( "dragging", false );
				return;
			}
			UpdateFromPointer();
		}
	}

	private static Panel AddSettingsCard( Panel parent, string icon, string title, string subtitle, bool wide = false )
	{
		var card = parent.AddChild<Panel>( wide ? "aq-set-card wide" : "aq-set-card" );
		var hdr = card.AddChild<Panel>( "aq-set-card-hdr" );
		hdr.AddChild<IconPanel>( "aq-set-card-icon" ).Text = icon;
		var titles = hdr.AddChild<Panel>( "aq-set-card-titles" );
		titles.AddChild<Label>( "aq-set-card-title" ).Text = title;
		if ( !string.IsNullOrEmpty( subtitle ) )
			titles.AddChild<Label>( "aq-set-card-sub" ).Text = subtitle;
		return card;
	}

	private static void AddStatusBadge( Panel parent, string key, string val, bool active )
	{
		var b = parent.AddChild<Panel>( active ? "aq-status-badge on" : "aq-status-badge" );
		b.AddChild<Label>( "aq-status-k" ).Text = key;
		b.AddChild<Label>( "aq-status-v" ).Text = val;
	}

	private static void AddStatChip( Panel parent, string label, string value )
	{
		var chip = parent.AddChild<Panel>( "aq-stat-chip" );
		chip.AddChild<Label>( "aq-stat-label" ).Text = label;
		chip.AddChild<Label>( "aq-stat-val" ).Text = value;
	}

	private static void AddIconActionBtn( Panel parent, string icon, string label, Action onClick )
	{
		var b = parent.AddChild<Panel>( "aq-icon-action-btn" );
		b.AddChild<IconPanel>( "aq-icon-action-ico" ).Text = icon;
		b.AddChild<Label>( "aq-icon-action-lbl" ).Text = label;
		b.AddEventListener( "onclick", onClick );
	}

	private void AddToggleRow( Panel parent, string title, string desc, bool isOn, Action<bool> onToggle )
	{
		var row = parent.AddChild<Panel>( "aq-opt-row" );
		var left = row.AddChild<Panel>( "aq-opt-left" );
		left.AddChild<Label>( "aq-opt-title" ).Text = title;
		left.AddChild<Label>( "aq-opt-desc" ).Text = desc;

		var right = row.AddChild<Panel>( "aq-opt-right" );
		var stateLbl = right.AddChild<Label>( isOn ? "aq-switch-state on" : "aq-switch-state" );
		stateLbl.Text = isOn ? "ON" : "OFF";
		var sw = right.AddChild<Panel>( isOn ? "aq-switch on" : "aq-switch off" );
		sw.AddChild<Panel>( "aq-switch-knob" );
		row.AddEventListener( "onclick", () => onToggle( !isOn ) );
	}

	private static void AddActionBtn( Panel parent, string label, Action onClick )
	{
		var b = parent.AddChild<Label>( "aq-action-btn" );
		b.Text = label;
		b.AddEventListener( "onclick", onClick );
	}

	private void BuildEmptyState( string title, string subtitle )
	{
		var box = _workspace.AddChild<Panel>( "aq-empty" );
		box.AddChild<Label>( "aq-empty-title" ).Text = title;
		box.AddChild<Label>( "aq-empty-sub" ).Text = subtitle;
	}

	// =========================================================================
	// NATIVE ENGINE THUMBNAIL LOADER (EXACT SAME thumb: PIPELINE AS SpawnMenuIcon)
	// =========================================================================
	private static string NormalizeThumbPath( string modelOrPrefab )
	{
		if ( string.IsNullOrWhiteSpace( modelOrPrefab ) ) return null;
		if ( modelOrPrefab.StartsWith( "thumb:", StringComparison.OrdinalIgnoreCase ) ) return modelOrPrefab;
		var full = modelOrPrefab.StartsWith( "mount://", StringComparison.OrdinalIgnoreCase )
			? modelOrPrefab
			: $"mount://r5/{modelOrPrefab.TrimStart( '/' )}";
		return $"thumb:{full}";
	}

	private void RequestNativeThumb( Panel target, string thumbPath, string fallbackPath )
	{
		if ( !target.IsValid() ) return;
		var primary = string.IsNullOrWhiteSpace( thumbPath ) ? fallbackPath : thumbPath;
		if ( string.IsNullOrWhiteSpace( primary ) ) return;

		if ( _thumbCache.TryGetValue( primary, out var cached ) && cached.IsValid() )
		{
			target.Style.SetBackgroundImage( cached );
			return;
		}
		if ( !string.IsNullOrWhiteSpace( fallbackPath ) && _thumbFailed.Contains( primary ) )
		{
			if ( _thumbCache.TryGetValue( fallbackPath, out var fb ) && fb.IsValid() )
			{
				target.Style.SetBackgroundImage( fb );
				return;
			}
			primary = fallbackPath;
			fallbackPath = null;
		}
		if ( _thumbFailed.Contains( primary ) ) return;

		_thumbQueue.Enqueue( (primary, fallbackPath, target) );
	}

	private void PumpThumbnailQueue()
	{
		while ( _thumbsInFlight < MaxThumbsInFlight && _thumbQueue.Count > 0 )
		{
			var item = _thumbQueue.Dequeue();
			if ( !item.Target.IsValid() ) continue;
			if ( _thumbCache.TryGetValue( item.ThumbPath, out var cached ) && cached.IsValid() )
			{
				item.Target.Style.SetBackgroundImage( cached );
				continue;
			}
			LoadNativeThumbAsync( item.ThumbPath, item.FallbackPath, item.Target );
		}
	}

	private async void LoadNativeThumbAsync( string path, string fallbackPath, Panel target )
	{
		_thumbsInFlight++;
		try
		{
			Texture tex = null;
			try { tex = await Texture.LoadAsync( path ); } catch { }
			if ( tex.IsValid() )
			{
				_thumbCache[path] = tex;
				if ( target.IsValid() )
					target.Style.SetBackgroundImage( tex );
				return;
			}

			_thumbFailed.Add( path );
			if ( !string.IsNullOrWhiteSpace( fallbackPath ) && !_thumbFailed.Contains( fallbackPath ) )
			{
				if ( _thumbCache.TryGetValue( fallbackPath, out var fbCached ) && fbCached.IsValid() )
				{
					if ( target.IsValid() ) target.Style.SetBackgroundImage( fbCached );
					return;
				}
				Texture fbTex = null;
				try { fbTex = await Texture.LoadAsync( fallbackPath ); } catch { }
				if ( fbTex.IsValid() )
				{
					_thumbCache[fallbackPath] = fbTex;
					if ( target.IsValid() ) target.Style.SetBackgroundImage( fbTex );
					return;
				}
				_thumbFailed.Add( fallbackPath );
			}
		}
		finally
		{
			_thumbsInFlight--;
		}
	}

	// =========================================================================
	// HELPERS
	// =========================================================================
	private static PlayerController GetLocalPlayer() =>
		Game.ActiveScene?.GetAllComponents<PlayerController>().FirstOrDefault( p => p.IsValid() && !p.IsProxy );

	private static ApexFirearm GetActiveFirearm( PlayerController player ) =>
		player?.GameObject.Root.GetComponentInChildren<BaseInventoryComponent>()?.ActiveItem as ApexFirearm;

	private static ApexMeleeWeapon GetActiveMelee( PlayerController player ) =>
		player?.GameObject.Root.GetComponentInChildren<BaseInventoryComponent>()?.ActiveItem as ApexMeleeWeapon;

	private static string GetActiveWeaponKey()
	{
		var player = GetLocalPlayer();
		if ( GetActiveFirearm( player ) is { } f ) return f.ScriptName;
		if ( GetActiveMelee( player ) is { } m ) return ApexMenuComponent.GetViewModelPath( m );
		return "";
	}

	private static string GetActiveApexWeaponTitle( PlayerController player )
	{
		if ( GetActiveFirearm( player ) is { } f )
		{
			var match = Weapons.GetMenuWeaponCatalog().FirstOrDefault( x => x.ScriptName == f.ScriptName );
			return match?.Title ?? f.DisplayName;
		}
		if ( GetActiveMelee( player ) is { } m ) return m.DisplayName;
		return "None";
	}

	private static bool TrySandboxSpawn( string ident )
	{
		try
		{
			var gm = Game.TypeLibrary.GetType( "GameManager" ) ?? Game.TypeLibrary.GetType( "Sandbox.GameManager" );
			var spawnCmd = gm?.GetMethod( "SpawnCommand" );
			if ( spawnCmd is not null )
			{
				spawnCmd.Invoke( null, [ident] );
				return true;
			}
			var spawn = gm?.GetMethod( "Spawn" );
			if ( spawn is not null )
			{
				var args = spawn.Parameters.Length == 3 ? new object[] { ident, null, false } : new object[] { ident, null };
				spawn.Invoke( null, args );
				return true;
			}
		}
		catch { }
		return false;
	}

	// =========================================================================
	// NATIVE SANDBOX Q-MENU STYLESHEET (DARK DEFAULT + .sandbox-light OVERRIDES)
	// Matches facepunch.sandbox UI/Theme/Dark.scss & UI/Theme/Light.scss 1:1.
	// =========================================================================
	private static string BuildCss() => @"
.apex-qtab-root {
	width: 100%;
	height: 100%;
	flex-direction: row;
	background-color: transparent;
	font-family: Inter, Poppins, Roboto, Arial;
	font-size: 12px;
	font-weight: 500;
	color: #dbe1df;
	overflow: hidden;
}
.aq-sidebar {
	width: 214px;
	min-width: 176px;
	max-width: 240px;
	flex-shrink: 0;
	flex-direction: column;
	background-color: rgba(33, 39, 41, 0.93);
	border-right: 1px solid #384042;
}
.aq-sidebar-scroll {
	flex-grow: 1;
	flex-direction: column;
	overflow-y: scroll;
	padding: 8px 6px 12px 6px;
}
.aq-nav-header {
	flex-direction: row;
	align-items: center;
	gap: 6px;
	margin: 10px 4px 4px 4px;
	padding: 4px 8px;
	border-radius: 4px;
	background-color: rgba(145, 180, 255, 0.14);
	cursor: pointer;
}
.aq-nav-header:first-child {
	margin-top: 2px;
}
.aq-nav-arrow {
	font-size: 10px;
	color: #91b4ff;
	width: 10px;
}
.aq-nav-header-text {
	font-size: 10px;
	font-weight: 700;
	letter-spacing: 0.7px;
	color: #91b4ff;
}
.aq-nav-item {
	flex-direction: row;
	align-items: center;
	gap: 8px;
	height: 28px;
	padding: 0 10px;
	margin: 1px 2px;
	border-radius: 5px;
	cursor: pointer;
	color: #dbe1df;
}
.aq-nav-item:hover {
	background-color: rgba(145, 180, 255, 0.14);
	color: #f1f5f2;
}
.aq-nav-item.active {
	background-color: #2d5da1;
	color: #ffffff;
	font-weight: 600;
}
.aq-nav-icon {
	width: 18px;
	font-size: 16px;
	text-align: center;
	opacity: 0.8;
}
.aq-nav-item.active .aq-nav-icon {
	opacity: 1;
	color: #ffffff;
}
.aq-nav-label {
	font-size: 12px;
	font-weight: 500;
	white-space: nowrap;
	text-overflow: ellipsis;
	overflow: hidden;
}
.aq-nav-item.active .aq-nav-label {
	font-weight: 600;
}
.aq-main {
	flex-grow: 1;
	min-width: 0px;
	flex-direction: column;
	background-color: rgba(25, 30, 32, 0.93);
	overflow: hidden;
}
.aq-topbar {
	height: 32px;
	flex-shrink: 0;
	padding: 0 16px;
	flex-direction: row;
	align-items: center;
	justify-content: space-between;
	border-bottom: 1px solid #384042;
}
.aq-held-pill {
	font-size: 11px;
	font-weight: 600;
	color: #acb6b2;
}
.aq-toast {
	font-size: 11px;
	font-weight: 600;
	color: #ffffff;
	background-color: #2d5da1;
	padding: 2px 10px;
	border-radius: 4px;
}
.aq-workspace {
	flex-grow: 1;
	min-height: 0px;
	flex-direction: column;
	overflow: hidden;
}
.aq-split {
	flex-grow: 1;
	min-height: 0px;
	flex-direction: row;
	overflow: hidden;
}
.aq-left-col, .aq-full-col {
	flex-grow: 1;
	min-width: 0px;
	flex-direction: column;
	overflow: hidden;
}
.aq-toolbar {
	flex-shrink: 0;
	flex-direction: row;
	align-items: center;
	justify-content: space-between;
	gap: 10px;
	padding: 10px 16px;
	border-bottom: 1px solid #384042;
}
.aq-toolbar-wrap {
	flex-wrap: wrap;
}
.aq-section-title {
	font-size: 15px;
	font-weight: 600;
	color: #c2cac7;
}
.aq-search {
	width: 240px;
	height: 28px;
	background-color: #191e20;
	border: 1px solid #465053;
	border-radius: 5px;
	padding: 0 10px;
	font-size: 12px;
	color: #dbe1df;
}
.aq-search:focus {
	border-color: #6891e0;
}
.aq-pills {
	flex-direction: row;
	flex-wrap: wrap;
	gap: 6px;
}
.aq-pill {
	padding: 4px 10px;
	background-color: #2a3032;
	border: 1px solid #465053;
	border-bottom-width: 2px;
	border-radius: 5px;
	font-size: 11px;
	font-weight: 600;
	color: #dbe1df;
	cursor: pointer;
}
.aq-pill:hover {
	background-color: rgba(145, 180, 255, 0.14);
}
.aq-pill.active {
	background-color: #2d5da1;
	border-color: #6891e0;
	color: #ffffff;
}
.aq-grid, .aq-icon-grid {
	flex-grow: 1;
	flex-direction: row;
	flex-wrap: wrap;
	align-content: flex-start;
	gap: 8px;
	overflow-y: scroll;
	padding: 12px 16px;
}
.aq-spawn-cell {
	width: 120px;
	height: 144px;
	flex-shrink: 0;
	flex-grow: 0;
	position: relative;
}
.aq-tile {
	width: 120px;
	height: 150px;
	flex-shrink: 0;
	flex-grow: 0;
	flex-direction: column;
	align-items: center;
	padding: 6px;
	gap: 3px;
	background-color: transparent;
	border: 1px solid transparent;
	border-radius: 7px;
	cursor: pointer;
}
.aq-tile:hover {
	background-color: rgba(255, 255, 255, 0.06);
	border-color: #91b4ff;
}
.aq-tile.selected {
	background-color: rgba(45, 93, 161, 0.28);
	border-color: #6891e0;
}
.aq-tile-thumb {
	width: 100%;
	height: 98px;
	flex-shrink: 0;
	background-color: transparent;
	border-radius: 5px;
	overflow: hidden;
	position: relative;
	align-items: center;
	justify-content: center;
}
.aq-tile-img {
	width: 100%;
	height: 100%;
	background-size: contain;
	background-position: center;
	background-repeat: no-repeat;
	transition: transform 0.08s ease-out;
}
.aq-tile-img.aq-portrait-img {
	width: 100%;
	height: 100%;
	object-fit: contain;
}
.aq-tile:hover .aq-tile-img {
	transform: translateY(-2px);
}
.aq-tile-accent {
	position: absolute;
	left: 16px;
	right: 16px;
	bottom: 0;
	height: 2px;
	border-radius: 1px;
}
.aq-tile-title {
	width: 100%;
	height: 18px;
	flex-shrink: 0;
	font-size: 12px;
	font-weight: 600;
	color: #f1f5f2;
	text-align: center;
	white-space: nowrap;
	text-overflow: ellipsis;
	overflow: hidden;
}
.aq-tile-sub {
	width: 100%;
	height: 15px;
	flex-shrink: 0;
	font-size: 10px;
	font-weight: 500;
	color: #acb6b2;
	text-align: center;
	white-space: nowrap;
	text-overflow: ellipsis;
	overflow: hidden;
}
.aq-attach-card {
	padding: 6px 10px;
	background-color: #2a3032;
	border: 1px solid #465053;
	border-left-width: 3px;
	border-radius: 5px;
	flex-direction: row;
	align-items: center;
	gap: 8px;
	cursor: pointer;
}
.aq-attach-thumb {
	width: 38px;
	height: 38px;
	flex-shrink: 0;
	background-size: contain;
	background-position: center;
	background-repeat: no-repeat;
}
.aq-attach-text {
	flex-direction: column;
	gap: 2px;
}
.aq-showcase {
	width: 296px;
	flex-shrink: 0;
	flex-direction: column;
	background-color: rgba(33, 39, 41, 0.93);
	border-left: 1px solid #384042;
	padding: 14px;
	gap: 10px;
}
.aq-showcase-bar {
	height: 3px;
	width: 100%;
	background-color: #6891e0;
	border-radius: 2px;
}
.aq-showcase-head {
	flex-direction: column;
	gap: 4px;
}
.aq-showcase-badges {
	flex-direction: row;
	align-items: center;
	gap: 6px;
}
.aq-cat-pill {
	font-size: 10px;
	font-weight: 700;
	color: #91b4ff;
	background-color: rgba(145, 180, 255, 0.14);
	padding: 2px 7px;
	border-radius: 4px;
}
.aq-rarity-pill {
	font-size: 10px;
	font-weight: 700;
	padding: 2px 7px;
	border-radius: 4px;
	border: 1px solid transparent;
	flex-shrink: 0;
}
.aq-showcase-title {
	font-size: 17px;
	font-weight: 700;
	color: #f1f5f2;
}
.aq-showcase-sub {
	font-size: 11px;
	font-weight: 500;
	color: #acb6b2;
}
.aq-stage {
	width: 100%;
	height: 186px;
	background-color: #2a3032;
	border: 1px solid #465053;
	border-radius: 7px;
	position: relative;
	overflow: hidden;
	cursor: pointer;
}
.aq-stage-img {
	width: 100%;
	height: 100%;
}
.aq-stage-hint {
	position: absolute;
	bottom: 6px;
	left: 8px;
	font-size: 9px;
	font-weight: 600;
	color: rgba(255, 255, 255, 0.65);
}
.aq-showcase-details {
	flex-grow: 1;
	font-size: 12px;
	line-height: 17px;
	color: #c2cac7;
}
.aq-showcase-actions {
	flex-direction: column;
	gap: 6px;
}
.aq-primary-btn {
	height: 32px;
	background-color: #2d5da1;
	border-radius: 5px;
	color: #ffffff;
	font-size: 12px;
	font-weight: 600;
	align-items: center;
	justify-content: center;
	text-align: center;
	cursor: pointer;
}
.aq-primary-btn:hover {
	filter: brightness(1.12);
}
.aq-secondary-btn {
	height: 30px;
	background-color: #2a3032;
	border: 1px solid #465053;
	border-radius: 5px;
	color: #dbe1df;
	font-size: 12px;
	font-weight: 500;
	align-items: center;
	justify-content: center;
	text-align: center;
	cursor: pointer;
}
.aq-secondary-btn:hover {
	border-color: #91b4ff;
}
.aq-scroll-col {
	flex-grow: 1;
	flex-direction: column;
	gap: 10px;
	overflow-y: scroll;
	padding: 12px 16px;
}
.aq-options-pad {
	padding: 18px 24px 28px 24px;
	align-items: center;
}
.aq-settings-wrap {
	width: 100%;
	max-width: 1060px;
	flex-direction: column;
	gap: 14px;
}
.aq-set-hero {
	flex-direction: row;
	flex-wrap: wrap;
	align-items: center;
	justify-content: space-between;
	gap: 12px;
	padding: 16px 20px;
	background-color: rgba(36, 44, 48, 0.96);
	border: 1px solid #424d51;
	border-left: 3px solid #3e83eb;
	border-radius: 8px;
}
.aq-set-hero-left {
	flex-direction: column;
	gap: 3px;
}
.aq-set-hero-title {
	font-size: 17px;
	font-weight: 700;
	color: #f4f7f5;
}
.aq-set-hero-sub {
	font-size: 12px;
	color: #aeb8b4;
}
.aq-set-hero-badges {
	flex-direction: row;
	flex-wrap: wrap;
	gap: 8px;
}
.aq-status-badge {
	flex-direction: row;
	align-items: center;
	gap: 6px;
	padding: 5px 10px;
	background-color: rgba(25, 30, 32, 0.85);
	border: 1px solid #3d474b;
	border-radius: 6px;
}
.aq-status-badge.on {
	border-color: rgba(62, 131, 235, 0.55);
}
.aq-status-k {
	font-size: 10px;
	font-weight: 600;
	color: #95a19d;
}
.aq-status-v {
	font-size: 11px;
	font-weight: 700;
	color: #dce4e1;
}
.aq-status-badge.on .aq-status-v {
	color: #7fb2ff;
}
.aq-set-grid {
	flex-direction: row;
	flex-wrap: wrap;
	gap: 12px;
}
.aq-set-card {
	flex-grow: 1;
	flex-basis: 440px;
	min-width: 340px;
	flex-direction: column;
	gap: 12px;
	padding: 16px 18px;
	background-color: rgba(33, 39, 41, 0.95);
	border: 1px solid #3b4447;
	border-radius: 8px;
}
.aq-set-card.wide {
	flex-basis: 100%;
	min-width: 100%;
}
.aq-set-card-hdr {
	flex-direction: row;
	align-items: flex-start;
	gap: 10px;
}
.aq-set-card-icon {
	width: 30px;
	height: 30px;
	flex-shrink: 0;
	font-size: 18px;
	color: #7fb2ff;
	background-color: rgba(62, 131, 235, 0.16);
	border-radius: 6px;
	align-items: center;
	justify-content: center;
	text-align: center;
}
.aq-set-card-titles {
	flex-direction: column;
	gap: 2px;
	flex-grow: 1;
}
.aq-set-card-title {
	font-size: 14px;
	font-weight: 700;
	color: #f1f5f2;
}
.aq-set-card-sub {
	font-size: 11px;
	color: #a6b0ac;
	line-height: 15px;
}
.aq-set-hint {
	font-size: 11px;
	color: #8f9b97;
	line-height: 15px;
}
.aq-slider-row {
	flex-direction: row;
	align-items: center;
	gap: 12px;
	padding: 6px 10px;
	background-color: #1c2224;
	border: 1px solid #353f42;
	border-radius: 6px;
}
.aq-slider-val {
	width: 58px;
	flex-shrink: 0;
	font-size: 12px;
	font-weight: 700;
	color: #7fb2ff;
	text-align: right;
}
.aq-slider {
	flex-grow: 1;
	height: 22px;
	align-items: center;
	justify-content: center;
	cursor: pointer;
}
.aq-slider-track {
	width: 100%;
	height: 6px;
	background-color: #2d3639;
	border-radius: 3px;
	position: relative;
}
.aq-slider-fill {
	height: 100%;
	background-color: #3e83eb;
	border-radius: 3px;
}
.aq-slider-thumb {
	position: absolute;
	top: -5px;
	width: 16px;
	height: 16px;
	margin-left: -8px;
	background-color: #e8f1ff;
	border: 2px solid #3e83eb;
	border-radius: 50%;
}
.aq-slider:hover .aq-slider-thumb,
.aq-slider.dragging .aq-slider-thumb {
	background-color: #ffffff;
	transform: scale(1.12);
}
.aq-seg-bar {
	flex-direction: row;
	flex-wrap: wrap;
	gap: 6px;
	padding: 4px;
	background-color: #1c2224;
	border: 1px solid #394246;
	border-radius: 7px;
}
.aq-seg-grow {
	flex-grow: 1;
}
.aq-seg-btn {
	flex-grow: 1;
	min-height: 32px;
	padding: 6px 12px;
	border-radius: 5px;
	align-items: center;
	justify-content: center;
	cursor: pointer;
	background-color: transparent;
}
.aq-seg-btn:hover {
	background-color: rgba(145, 180, 255, 0.12);
}
.aq-seg-btn.selected {
	background-color: #2d5da1;
}
.aq-seg-label {
	font-size: 12px;
	font-weight: 600;
	color: #c9d2cf;
	text-align: center;
}
.aq-seg-btn.selected .aq-seg-label {
	color: #ffffff;
}
.aq-tier-row {
	flex-direction: row;
	flex-wrap: wrap;
	gap: 8px;
}
.aq-tier-btn {
	flex-grow: 1;
	min-width: 82px;
	flex-direction: row;
	align-items: center;
	gap: 8px;
	padding: 8px 10px;
	background-color: #242b2d;
	border: 1px solid #3e484b;
	border-radius: 6px;
	cursor: pointer;
}
.aq-tier-btn:hover {
	background-color: #2c3538;
	border-color: #7fb2ff;
}
.aq-tier-btn.selected {
	background-color: rgba(45, 93, 161, 0.30);
	border-width: 2px;
}
.aq-tier-dot {
	width: 10px;
	height: 10px;
	border-radius: 5px;
	flex-shrink: 0;
}
.aq-tier-text {
	flex-direction: column;
	gap: 1px;
}
.aq-tier-name {
	font-size: 12px;
	font-weight: 700;
	color: #f1f5f2;
}
.aq-tier-sp {
	font-size: 10px;
	color: #a6b0ac;
}
.aq-util-grid {
	flex-direction: row;
	flex-wrap: wrap;
	gap: 8px;
}
.aq-icon-action-btn {
	flex-grow: 1;
	flex-basis: 170px;
	height: 36px;
	padding: 0 12px;
	flex-direction: row;
	align-items: center;
	justify-content: center;
	gap: 7px;
	background-color: #263038;
	border: 1px solid #3e5266;
	border-radius: 6px;
	cursor: pointer;
}
.aq-icon-action-btn:hover {
	background-color: #2d5da1;
	border-color: #6891e0;
}
.aq-icon-action-ico {
	font-size: 16px;
	color: #91b4ff;
}
.aq-icon-action-btn:hover .aq-icon-action-ico {
	color: #ffffff;
}
.aq-icon-action-lbl {
	font-size: 12px;
	font-weight: 600;
	color: #eef3f1;
}
.aq-rad-controls {
	flex-direction: row;
	flex-wrap: wrap;
	align-items: center;
	gap: 8px;
}
.aq-nudge-group {
	flex-direction: row;
	gap: 6px;
}
.aq-stat-row {
	flex-direction: row;
	flex-wrap: wrap;
	gap: 8px;
}
.aq-stat-chip {
	flex-grow: 1;
	min-width: 150px;
	flex-direction: column;
	gap: 2px;
	padding: 8px 12px;
	background-color: #1d2325;
	border: 1px solid #384145;
	border-radius: 6px;
}
.aq-stat-label {
	font-size: 10px;
	font-weight: 600;
	color: #8f9b97;
}
.aq-stat-val {
	font-size: 13px;
	font-weight: 700;
	color: #eef3f1;
}
.aq-mem-footer {
	flex-direction: row;
	flex-wrap: wrap;
	align-items: center;
	justify-content: space-between;
	gap: 10px;
}
.aq-mem-list {
	flex-grow: 1;
	flex-basis: 420px;
	font-size: 11px;
	color: #9ba7a3;
	line-height: 15px;
}
.aq-attach-group, .aq-opt-block {
	background-color: rgba(33, 39, 41, 0.93);
	border: 1px solid #384042;
	border-radius: 6px;
	padding: 12px 14px;
	flex-direction: column;
	gap: 8px;
}
.aq-opt-row {
	flex-direction: row;
	align-items: center;
	justify-content: space-between;
	gap: 14px;
	padding: 10px 12px;
	background-color: #232a2c;
	border: 1px solid #394246;
	border-radius: 6px;
	cursor: pointer;
}
.aq-opt-row:hover {
	border-color: #5b7bb0;
}
.aq-opt-right {
	flex-direction: row;
	align-items: center;
	gap: 8px;
	flex-shrink: 0;
}
.aq-switch-state {
	font-size: 10px;
	font-weight: 700;
	color: #8d9995;
	min-width: 24px;
	text-align: right;
}
.aq-switch-state.on {
	color: #7fb2ff;
}
.aq-attach-hdr {
	flex-direction: row;
	justify-content: space-between;
	align-items: center;
}
.aq-attach-title, .aq-opt-title {
	font-size: 12px;
	font-weight: 700;
	color: #f1f5f2;
}
.aq-attach-cur {
	font-size: 11px;
	font-weight: 600;
	color: #91b4ff;
}
.aq-attach-row {
	flex-direction: row;
	flex-wrap: wrap;
	gap: 6px;
}
.aq-attach-card:hover {
	border-color: #91b4ff;
}
.aq-attach-card.selected {
	background-color: #2d5da1;
	border-color: #6891e0;
}
.aq-attach-name {
	font-size: 11px;
	font-weight: 600;
	color: #f1f5f2;
}
.aq-attach-card.selected .aq-attach-name {
	color: #ffffff;
}
.aq-attach-tier {
	font-size: 9px;
	font-weight: 700;
}
.aq-action-btn {
	height: 28px;
	padding: 0 12px;
	background-color: #2d5da1;
	border-radius: 5px;
	font-size: 12px;
	font-weight: 600;
	color: #ffffff;
	align-items: center;
	justify-content: center;
	cursor: pointer;
}
.aq-action-btn:hover {
	filter: brightness(1.12);
}
.aq-gold-btn {
	background-color: #b88416;
	color: #ffffff;
}
.aq-opt-left {
	flex-direction: column;
	gap: 3px;
	flex-grow: 1;
}
.aq-opt-desc {
	font-size: 11px;
	color: #acb6b2;
	line-height: 16px;
}
.aq-switch {
	width: 40px;
	height: 22px;
	flex-shrink: 0;
	border-radius: 11px;
	padding: 2px;
	flex-direction: row;
	align-items: center;
	cursor: pointer;
	background-color: #465053;
	border: 1px solid #5c686c;
	justify-content: flex-start;
}
.aq-switch.on {
	background-color: #3e83eb;
	border-color: #3e83eb;
	justify-content: flex-end;
}
.aq-switch-knob {
	width: 16px;
	height: 16px;
	border-radius: 8px;
	background-color: #ffffff;
}
.aq-empty {
	flex-grow: 1;
	flex-direction: column;
	align-items: center;
	justify-content: center;
	gap: 6px;
	padding: 32px;
}
.aq-empty-title {
	font-size: 15px;
	font-weight: 700;
	color: #f1f5f2;
}
.aq-empty-sub, .aq-empty-inline {
	font-size: 12px;
	color: #acb6b2;
	text-align: center;
	padding: 12px;
}

/* =========================================================================
   NATIVE SANDBOX LIGHT THEME (.sandbox-light -> exact UI/Theme/Light.scss)
   ========================================================================= */
.sandbox-light .apex-qtab-root {
	color: #555555;
}
.sandbox-light .aq-sidebar {
	background-color: rgba(246, 248, 250, 0.94);
	border-right: 1px solid rgba(0, 0, 0, 0.12);
}
.sandbox-light .aq-nav-header {
	background-color: rgba(62, 131, 235, 0.14);
}
.sandbox-light .aq-nav-arrow, .sandbox-light .aq-nav-header-text {
	color: #2967ba;
}
.sandbox-light .aq-nav-item {
	color: #444444;
}
.sandbox-light .aq-nav-item:hover {
	background-color: rgba(62, 131, 235, 0.14);
	color: #222222;
}
.sandbox-light .aq-nav-item.active {
	background-color: #2967ba;
	color: #ffffff;
}
.sandbox-light .aq-main {
	background-color: rgba(222, 229, 235, 0.94);
}
.sandbox-light .aq-topbar, .sandbox-light .aq-toolbar {
	border-bottom: 1px solid rgba(0, 0, 0, 0.12);
}
.sandbox-light .aq-held-pill {
	color: #666666;
}
.sandbox-light .aq-toast {
	background-color: #2967ba;
	color: #ffffff;
}
.sandbox-light .aq-section-title {
	color: #555555;
}
.sandbox-light .aq-search {
	background-color: rgba(255, 255, 255, 0.96);
	border: 1px solid #989898;
	color: #444444;
}
.sandbox-light .aq-search:focus {
	border-color: #3e83eb;
}
.sandbox-light .aq-pill {
	background-color: #f3f3f3;
	border: 1px solid #989898;
	color: #444444;
}
.sandbox-light .aq-pill:hover {
	background-color: rgba(62, 131, 235, 0.14);
}
.sandbox-light .aq-pill.active {
	background-color: #2967ba;
	border-color: #2967ba;
	color: #ffffff;
}
.sandbox-light .aq-tile {
	background-color: transparent;
	border: 1px solid transparent;
}
.sandbox-light .aq-tile:hover {
	background-color: rgba(255, 255, 255, 0.65);
	border-color: #3e83eb;
}
.sandbox-light .aq-tile.selected {
	background-color: rgba(62, 131, 235, 0.16);
	border-color: #2967ba;
}
.sandbox-light .aq-tile-thumb {
	background-color: transparent;
}
.sandbox-light .aq-tile-title {
	color: #333333;
}
.sandbox-light .aq-tile-sub {
	color: #666666;
}
.sandbox-light .aq-showcase {
	background-color: rgba(246, 248, 250, 0.94);
	border-left: 1px solid rgba(0, 0, 0, 0.12);
}
.sandbox-light .aq-cat-pill {
	background-color: rgba(62, 131, 235, 0.14);
	color: #2967ba;
}
.sandbox-light .aq-showcase-title {
	color: #333333;
}
.sandbox-light .aq-showcase-sub, .sandbox-light .aq-showcase-details {
	color: #555555;
}
.sandbox-light .aq-stage {
	background-color: #c9ced3;
	border: 1px solid rgba(0, 0, 0, 0.15);
}
.sandbox-light .aq-stage-hint {
	color: rgba(0, 0, 0, 0.55);
}
.sandbox-light .aq-primary-btn, .sandbox-light .aq-action-btn {
	background-color: #2967ba;
	color: #ffffff;
}
.sandbox-light .aq-secondary-btn {
	background-color: #f3f3f3;
	border: 1px solid #989898;
	color: #444444;
}
.sandbox-light .aq-secondary-btn:hover {
	background-color: #e6e6e6;
}
.sandbox-light .aq-attach-group, .sandbox-light .aq-opt-block, .sandbox-light .aq-set-hero, .sandbox-light .aq-set-card {
	background-color: rgba(248, 250, 252, 0.96);
	border: 1px solid rgba(0, 0, 0, 0.12);
}
.sandbox-light .aq-set-hero {
	border-left: 3px solid #2967ba;
}
.sandbox-light .aq-set-hero-title, .sandbox-light .aq-set-card-title, .sandbox-light .aq-tier-name, .sandbox-light .aq-stat-val {
	color: #222222;
}
.sandbox-light .aq-set-hero-sub, .sandbox-light .aq-set-card-sub, .sandbox-light .aq-set-hint, .sandbox-light .aq-tier-sp, .sandbox-light .aq-stat-label, .sandbox-light .aq-mem-list {
	color: #5b6369;
}
.sandbox-light .aq-status-badge, .sandbox-light .aq-stat-chip, .sandbox-light .aq-opt-row {
	background-color: #ffffff;
	border: 1px solid rgba(0, 0, 0, 0.12);
}
.sandbox-light .aq-status-k {
	color: #666666;
}
.sandbox-light .aq-status-v {
	color: #333333;
}
.sandbox-light .aq-status-badge.on .aq-status-v, .sandbox-light .aq-switch-state.on {
	color: #2967ba;
}
.sandbox-light .aq-set-card-icon {
	background-color: rgba(41, 103, 186, 0.12);
	color: #2967ba;
}
.sandbox-light .aq-seg-bar {
	background-color: #e6ebf0;
	border: 1px solid rgba(0, 0, 0, 0.10);
}
.sandbox-light .aq-seg-label {
	color: #444444;
}
.sandbox-light .aq-seg-btn.selected {
	background-color: #2967ba;
}
.sandbox-light .aq-seg-btn.selected .aq-seg-label {
	color: #ffffff;
}
.sandbox-light .aq-tier-btn {
	background-color: #ffffff;
	border: 1px solid rgba(0, 0, 0, 0.14);
}
.sandbox-light .aq-tier-btn.selected {
	background-color: rgba(41, 103, 186, 0.12);
}
.sandbox-light .aq-icon-action-btn {
	background-color: #ffffff;
	border: 1px solid rgba(0, 0, 0, 0.16);
}
.sandbox-light .aq-icon-action-btn:hover {
	background-color: #2967ba;
	border-color: #2967ba;
}
.sandbox-light .aq-icon-action-ico {
	color: #2967ba;
}
.sandbox-light .aq-icon-action-lbl {
	color: #333333;
}
.sandbox-light .aq-icon-action-btn:hover .aq-icon-action-lbl {
	color: #ffffff;
}
.sandbox-light .aq-attach-title, .sandbox-light .aq-opt-title {
	color: #333333;
}
.sandbox-light .aq-attach-cur {
	color: #2967ba;
}
.sandbox-light .aq-attach-card {
	background-color: #ffffff;
	border: 1px solid rgba(0, 0, 0, 0.16);
}
.sandbox-light .aq-attach-card:hover {
	background-color: #eef4fc;
	border-color: #3e83eb;
}
.sandbox-light .aq-attach-card.selected {
	background-color: #2967ba;
	border-color: #2967ba;
}
.sandbox-light .aq-attach-name {
	color: #333333;
}
.sandbox-light .aq-attach-card.selected .aq-attach-name {
	color: #ffffff;
}
.sandbox-light .aq-opt-desc, .sandbox-light .aq-empty-sub, .sandbox-light .aq-empty-inline {
	color: #666666;
}
.sandbox-light .aq-empty-title {
	color: #333333;
}
.sandbox-light .aq-switch {
	background-color: #d0d0d0;
	border: 1px solid #989898;
}
.sandbox-light .aq-switch.on {
	background-color: #3e83eb;
	border-color: #3e83eb;
}
";
}
