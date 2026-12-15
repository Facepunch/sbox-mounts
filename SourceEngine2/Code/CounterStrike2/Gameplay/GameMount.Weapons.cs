using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.Mounting;
using SourceEngine2.Base;
using SourceEngine2.Formats;
using System;
using KV = System.Collections.Generic.Dictionary<string, object>;

namespace SourceEngine2.CounterStrike2;

partial class GameMount
{
	private const string Weapons = "scripts/weapons.vdata";
	private const string ViewAnims = "animation/anims/viewmodel/";

	private readonly Dictionary<string, KV> soundEvents = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, string> soundPaths = new( StringComparer.OrdinalIgnoreCase );
	private List<string> files;

	internal string Uri( string path ) => $"mount://{Ident}/{path}";

	internal bool Has( string file ) => Assets?.Contains( file ) == true;

	internal override bool IncludeFile( string extension, string folder )
		=> extension == "vdata_c" && folder == "scripts"
			|| extension == "vsvg_c" && folder == "panorama/images/icons/equipment"
			|| extension == "vtex_c" && folder == "panorama/images/hud/scope";

	private void AddWeaponContent( MountContext context )
	{
		files = Assets.Files.ToList();
		try
		{
			AddSounds( context );
			AddIcons( context );
			AddFlashes( context );
			AddCasings( context );
			AddWeapons( context );
			AddKnives( context );
			AddGrenades( context );
			AddEquipment( context );
			AddAgents( context );
		}
		catch ( Exception e ) when ( e is System.IO.InvalidDataException or InvalidCastException or ArgumentException )
		{
			context.AddError( $"Could not add {Title} weapons: {e.Message}" );
		}
		files = null;
	}

	private KV ReadData( string file )
		=> Assets.Read( file ) is { } bytes ? CompiledResource.Read( bytes ).ReadData() : null;

	private IEnumerable<string> FilesUnder( string folder, string extension )
		=> files.Where( x => x.StartsWith( folder, StringComparison.Ordinal ) && x.EndsWith( extension, StringComparison.Ordinal ) );

	private void AddSounds( MountContext context )
	{
		soundEvents.Clear();
		soundPaths.Clear();
		foreach ( var path in FilesUnder( "soundevents/", ".vsndevts_c" ).Where( x => !x.Contains( "generated_vo" ) ) )
		{
			foreach ( var (name, value) in ReadData( path ) )
			{
				if ( value is not KV values || !soundEvents.TryAdd( name, values ) )
					continue;

				var resource = $"{path[..^".vsndevts_c".Length]}/{name}.sound";
				context.Add( ResourceType.GameResource, resource, new SoundEventLoader( this, soundEvents, name ) );
				soundPaths[name] = Uri( resource );
			}
		}
	}

	private void AddIcons( MountContext context )
	{
		foreach ( var path in FilesUnder( "panorama/images/icons/equipment/", ".vsvg_c" ) )
			context.Add( ResourceType.Texture, path[..^2], new SvgLoader( Assets, path ) );
	}

	internal IEnumerable<(float Time, string Sound)> ClipSounds( string file )
	{
		if ( ReadData( file ) is not { } data )
			yield break;

		var duration = data.Number( "m_flDuration" );
		foreach ( var item in data.Items( "m_events" ) )
		{
			if ( item is KV values && values.Text( "_class" ) == "CNmSoundEvent"
				&& values.Text( "m_name" ) is { } name && soundPaths.TryGetValue( name, out var sound ) )
				yield return (values.Input( "m_flStartTime" ).Number( "m_flValue" ) * duration, sound);
		}
	}

	private void AddWeapons( MountContext context )
	{
		if ( ReadData( $"{Weapons}_c" ) is not { } data )
			return;

		var pools = new HashSet<string>();
		foreach ( var key in data.Keys.Where( x => x.StartsWith( "weapon_", StringComparison.Ordinal ) ) )
		{
			var values = data.Input( key );
			var model = values?.Text( "m_szWorldModel" );
			var clip = values.Index( "m_iMaxClip1" );
			if ( clip <= 0 || model is null || !Has( $"{model}_c" ) )
				continue;

			var name = key["weapon_".Length..];
			var type = values.Text( "m_WeaponType" ) ?? "";
			var reserve = values.Index( "m_nPrimaryReserveAmmoMax" );
			if ( reserve <= 8 )
				reserve *= clip;

			var sounds = values.Input( "m_aShootSounds" );
			var shot = sounds?.Text( name.EndsWith( "_silencer", StringComparison.Ordinal ) ? "WEAPON_SOUND_SPECIAL1" : "WEAPON_SOUND_SINGLE" );
			var dry = sounds?.Text( "WEAPON_SOUND_EMPTY" ) ?? (type.Contains( "PISTOL" ) ? "Default.ClipEmpty_Pistol" : "Default.ClipEmpty_Rifle");
			var zoom = sounds?.Text( "WEAPON_SOUND_ZOOM_IN" );
			var zooms = values.Index( "m_nZoomLevels" );

			AddWeapon( context, new WeaponDefinition(
				name,
				$"CS2 {name.Replace( '_', ' ' ).ToUpperInvariant()}",
				model,
				shot is null ? null : soundPaths.GetValueOrDefault( shot ),
				type.Contains( "PISTOL" ) ? "pistol" : type.Contains( "SHOTGUN" ) ? "shotgun" : "rifle",
				(values.Text( "m_nPrimaryAmmoType" ) ?? key).ToLowerInvariant(),
				values.Number( "m_nDamage" ),
				First( values, "m_flCycleTime", 0.1f ),
				values.Number( "m_flRange", 8192 ),
				(First( values, "m_flSpread", 0 ) + First( values, "m_flInaccuracyStand", 0 )) * (180 / MathF.PI),
				values.Number( "m_flDisallowAttackAfterReloadStartDuration", 2 ),
				values.Index( "m_nNumBullets", 1 ),
				clip,
				reserve,
				values.Flag( "m_bIsFullAuto" ) )
			{
				ViewClips = GunClips( name ),
				DrySound = soundPaths.GetValueOrDefault( dry ),
				ZoomSound = zoom is null ? null : soundPaths.GetValueOrDefault( zoom ),
				ZoomLevels = [.. new[] { "m_nZoomFOV1", "m_nZoomFOV2" }.Take( zooms ).Select( x => values.Number( x, 90 ) )],
				HasScope = values.Flag( "m_bHideViewModelWhenZoomed" ),
				Flash = Flash( name, type ),
				Casing = Casing( name, type )
			}, pools );
		}
	}

	private void AddKnives( MountContext context )
	{
		foreach ( var path in FilesUnder( "weapons/models/knife/", ".vmdl_c" ) )
		{
			var file = System.IO.Path.GetFileName( path );
			if ( !file.StartsWith( "weapon_knife_", StringComparison.Ordinal ) || file.EndsWith( "_ag2.vmdl_c", StringComparison.Ordinal )
				|| path.Count( x => x == '/' ) != 4 )
				continue;

			var name = file["weapon_".Length..^".vmdl_c".Length];
			var title = $"CS2 {name["knife_".Length..].Replace( '_', ' ' ).ToUpperInvariant()} KNIFE";
			AddWeapon( context, new WeaponDefinition( name, title, path[..^2], null, "melee", null, 40, 0.4f, 64, 0, 0, 1, 0, 0, true )
			{
				ViewClips = KnifeClips( name )
			}, null );
		}
	}

	private void AddWeapon( MountContext context, WeaponDefinition weapon, HashSet<string> pools )
	{
		weapon = weapon with { NpcIdle = NpcClip( weapon.Name, "idle" ), NpcShoot = NpcClip( weapon.Name, "shoot" ), NpcReload = NpcClip( weapon.Name, "reload" ) };
		if ( weapon.Ammo is not null && pools.Add( weapon.Ammo ) )
			context.Add( ResourceType.GameResource, $"ammo/{weapon.Ammo}.ammo", new AmmoLoader( weapon.Title, weapon.Reserve ) );
		foreach ( var (role, path) in weapon.ViewClips ?? [] )
			context.Add( ResourceType.AnimationClip, $"entities/weapons/{weapon.Name}/{role}.anim", new WeaponClipLoader( Assets, path ) );
		context.Add( ResourceType.PrefabFile, $"entities/weapons/{weapon.Name}.prefab", new WeaponLoader( this, weapon ) { Tags = { "weapon" } } );
	}

	private void AddFlashes( MountContext context )
	{
		foreach ( var (kind, size) in new[] { ("pistol", 5f), ("shotgun", 12f), ("rifle", 8f) } )
			context.Add( ResourceType.PrefabFile, $"entities/effects/flash_{kind}.prefab",
				new MuzzleFlashLoader( Uri( "materials/effects/muzzleflashx.vtex" ), Uri( "materials/particle/fire_gas/fire_gas_batch_b_top.vtex" ), size ) );
	}

	private string Flash( string weapon, string type )
	{
		if ( weapon is "taser" or "mp5sd" || weapon.EndsWith( "_silencer", StringComparison.Ordinal ) )
			return null;

		var kind = type.Contains( "PISTOL" ) || type.Contains( "SUBMACHINEGUN" ) ? "pistol" : type.Contains( "SHOTGUN" ) ? "shotgun" : "rifle";
		return $"entities/effects/flash_{kind}.prefab";
	}

	private void AddCasings( MountContext context )
	{
		foreach ( var path in FilesUnder( "weapons/models/shared/shells/", "_casing.vmdl_c" ) )
		{
			var shotgun = path.Contains( "/shotgun/" );
			var sounds = Enumerable.Range( 1, shotgun ? 3 : 7 )
				.Select( x => shotgun ? $"sounds/weapons/fx/tink/shotgun_shell{x}.vsnd" : $"sounds/weapons/fx/tink/bullet_casing_0{x}.vsnd" )
				.Where( x => Has( $"{x}_c" ) )
				.Select( Uri )
				.ToList();
			var name = System.IO.Path.GetFileNameWithoutExtension( path );
			context.Add( ResourceType.PrefabFile, $"entities/effects/{name}.prefab", new CasingLoader( Uri( path[..^2] ), sounds ) );
		}
	}

	private string Casing( string weapon, string type )
	{
		var shell = weapon switch
		{
			"taser" => null,
			"awp" or "ssg08" or "g3sg1" or "scar20" => "awp",
			"deagle" or "revolver" => "deagle",
			"p90" => "p90",
			"mag7" or "xm1014" => weapon,
			"nova" or "sawedoff" => "nova",
			_ when type.Contains( "PISTOL" ) || type.Contains( "SUBMACHINEGUN" ) => "glock",
			_ => "ak47"
		};
		return shell is null ? null : $"entities/effects/{shell}_casing.prefab";
	}

	private Dictionary<string, string> GunClips( string weapon )
	{
		var alias = weapon switch
		{
			"m4a1" or "m4a1_silencer" => "m4a4",
			"usp_silencer" => "hkp2000",
			_ => weapon
		};
		var folder = FilesUnder( ViewAnims, ".vnmclip_c" )
			.Where( x => x.Contains( "/pistol/" ) || x.Contains( "/rifle/" ) )
			.GroupBy( x => x[..x.LastIndexOf( '/' )] )
			.Select( x => (Clips: x, Suffix: x.Key[(x.Key.LastIndexOf( '/' ) + 1)..].Split( '_', 2 )[^1]) )
			.Where( x => alias.StartsWith( x.Suffix, StringComparison.Ordinal ) || x.Suffix.StartsWith( alias, StringComparison.Ordinal ) )
			.OrderByDescending( x => x.Suffix == alias )
			.ThenByDescending( x => x.Suffix.Length )
			.FirstOrDefault().Clips;
		if ( folder is null )
			return null;

		return Pick( folder,
			("idle", ["idle_", "idle1_"]),
			("draw", ["draw_"]),
			("fire", ["shoot1_", "shoot_right1_"]),
			("fire_left", ["shoot_left1_"]),
			("reload", ["reload_"]),
			("idle_empty", ["idle_slide_back_", "idle_leftrightempty_"]),
			("fire_empty", ["shoot_empty_", "shoot_leftlast_"]),
			("reload_empty", ["reload_empty_"]),
			("inspect", ["lookat01_"]) );
	}

	private Dictionary<string, string> KnifeClips( string knife )
	{
		var folder = knife == "knife_default_ct" ? "_default_knife" : knife;
		return Pick( FilesUnder( $"{ViewAnims}knife/{folder}/", ".vnmclip_c" ),
			("idle", ["idle_", "idle1_"]),
			("draw", ["draw_"]),
			("light_hit", ["light_hit1_"]),
			("light_miss", ["light_miss1_"]),
			("heavy_hit", ["heavy_hit1_"]),
			("heavy_miss", ["heavy_miss1_"]),
			("inspect", ["lookat01_"]) );
	}

	private static Dictionary<string, string> Pick( IEnumerable<string> folder, params (string Name, string[] Prefixes)[] roles )
	{
		var clips = roles
			.Select( role => (role.Name, Path: folder
				.Where( x => role.Prefixes.Any( x[(x.LastIndexOf( '/' ) + 1)..].StartsWith ) )
				.OrderBy( x => x.Length )
				.FirstOrDefault()) )
			.Where( x => x.Path is not null )
			.ToDictionary( x => x.Name, x => x.Path );
		return clips.ContainsKey( "idle" ) ? clips : null;
	}

	private static float First( KV values, string key, float fallback )
		=> values.GetValueOrDefault( key ) is object[] { Length: > 0 } list ? Convert.ToSingle( list[0] ) : values.Number( key, fallback );
}
