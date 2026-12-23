using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO;
using System.Text.RegularExpressions;
using Respawn.Oodle;

namespace Respawn;

/// <summary>
/// Materials, textures, models, and wrapped map files from Apex Legends' RPak v8 archives (paks/Win64).
/// Indexes the core shared paks on mount (cached to disk) and loads per-map paks on demand.
/// </summary>
internal sealed partial class ApexAssets
{
	internal static readonly uint Matl = RPakFile.FourCC( "matl" );
	internal static readonly uint Txtr = RPakFile.FourCC( "txtr" );
	internal static readonly uint Msnp = RPakFile.FourCC( "msnp" );
	internal static readonly uint Shds = RPakFile.FourCC( "shds" );
	internal static readonly uint Shdr = RPakFile.FourCC( "shdr" );
	internal static readonly uint Mdl = RPakFile.FourCC( "mdl_" );
	internal static readonly uint Arig = RPakFile.FourCC( "arig" );
	internal static readonly uint Aseq = RPakFile.FourCC( "aseq" );
	internal static readonly uint Asqd = RPakFile.FourCC( "asqd" );
	internal static readonly uint Wrap = RPakFile.FourCC( "wrap" );
	internal static readonly uint Efct = RPakFile.FourCC( "efct" );
	internal static readonly uint Cube = RPakFile.FourCC( "cube" );
	internal static readonly uint Rmap = RPakFile.FourCC( "rmap" );
	internal static readonly uint Llyr = RPakFile.FourCC( "llyr" );

	internal readonly record struct RmapLayerInfo( string MaterialPath, Vector3 MacroTint );
	internal readonly record struct RmapLandscapeData(
		Vector2 Origin,
		Vector2 Size,
		byte[] LayerMap1024,
		RmapLayerInfo[] Layers );

	private static readonly string[] MaterialSuffixes =
	[
		"_wldc", "_wldu", "_rgdc", "_rgdp", "_rgdu", "_sknc", "_sknp", "_sknu", "_ptcu", "_ptcs", "_rgbs", ""
	];

	private static readonly Regex PakNamePattern = new( @"^(?<family>.+?)(\((?<patch>\d+)\))?\.rpak$", RegexOptions.IgnoreCase );

	private readonly BaseFileSystem _fileSystem;
	private readonly Dictionary<string, string> _pakFamilies = new( StringComparer.OrdinalIgnoreCase );
	private readonly List<string> _paks = [];
	private readonly Dictionary<string, int> _pakIndexByPath = new( StringComparer.OrdinalIgnoreCase );
	private readonly ConcurrentDictionary<ulong, (int Pak, RPakFile.Asset Asset)> _assets = new();
	private readonly ConcurrentDictionary<string, ulong> _modelGuidsByPath = new( StringComparer.OrdinalIgnoreCase );
	private readonly ConcurrentDictionary<ulong, string> _modelPathsByGuid = new();
	private readonly ConcurrentDictionary<string, (string PakPath, ulong Guid)> _mapModelCatalog = new( StringComparer.OrdinalIgnoreCase );
	private readonly ConcurrentDictionary<ulong, string> _mapModelPakByGuid = new();
	private readonly ConcurrentDictionary<string, Material> _materials = new( StringComparer.OrdinalIgnoreCase );
	private readonly ConcurrentDictionary<string, bool> _effectCards = new( StringComparer.OrdinalIgnoreCase );
	private readonly ConcurrentDictionary<string, byte> _windAnimatedMaterials = new( StringComparer.OrdinalIgnoreCase );
	private readonly ConcurrentDictionary<string, Material> _hlodStaticMaterials = new( StringComparer.OrdinalIgnoreCase );
	private readonly ConcurrentDictionary<ulong, Texture> _textures = new();
	private readonly ConcurrentDictionary<string, Texture> _colorLookups = new( StringComparer.OrdinalIgnoreCase );
	private readonly ConcurrentDictionary<string, Texture> _cloudMasks = new( StringComparer.OrdinalIgnoreCase );
	private readonly ConcurrentDictionary<ulong, ApexDxbc.ShaderProfile> _shaderProfiles = new();
	private readonly ConcurrentDictionary<int, Lazy<PakData>> _extracted = new();
	private readonly ConcurrentDictionary<string, Dictionary<string, byte[]>> _mapWraps = new( StringComparer.OrdinalIgnoreCase );
	private readonly ConcurrentDictionary<string, long> _mapWrapTicks = new( StringComparer.OrdinalIgnoreCase );
	private readonly ConcurrentDictionary<string, (object Lock, Stream Stream)> _starpakStreams = new( StringComparer.OrdinalIgnoreCase );
	private readonly object _pakLock = new();
	private readonly object _propIndexLock = new();
	private Dictionary<string, string> _propSeqToModel;
	private Dictionary<string, string> _propTailToModel;
	private bool _metadataDirty;

	// Single active map & active Legend RPak tracking (mirrors Apex Legends' selective RPak residency)
	private string _activeMap;
	private int _activeMapPakIndex = -1;
	private readonly List<(ulong Guid, (int Pak, RPakFile.Asset Asset)? Previous)> _activeMapAssetOverrides = [];
	private readonly List<(string Path, ulong Guid)> _activeMapModelPaths = [];
	private readonly ConcurrentDictionary<ulong, byte> _activeMapTextureGuids = new();
	private readonly ConcurrentDictionary<string, byte> _activeMapMaterialNames = new( StringComparer.OrdinalIgnoreCase );
	private readonly ConcurrentDictionary<string, ulong> _activeMapMatGuidsByName = new( StringComparer.OrdinalIgnoreCase );
	private volatile int _activeLegendPakIndex = -1;
	private volatile bool _isShutdown;
	private long _lastTrimTick;
	private static readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
	private static long NowMs => _clock.ElapsedMilliseconds;

	private enum PakCategory { CoreSmall, CoreLarge, Legend, Map, Other }

	private static PakCategory ClassifyPak( string pakPath )
	{
		var name = Path.GetFileName( pakPath );
		var m = PakNamePattern.Match( name );
		var family = m.Success ? m.Groups["family"].Value : Path.GetFileNameWithoutExtension( name );
		if ( family.Equals( "common", StringComparison.OrdinalIgnoreCase ) )
			return PakCategory.CoreLarge;
		if ( family.Equals( "common_early", StringComparison.OrdinalIgnoreCase )
			|| family.Equals( "common_mp", StringComparison.OrdinalIgnoreCase )
			|| family.Equals( "mp_lobby", StringComparison.OrdinalIgnoreCase )
			|| family.Equals( "effects", StringComparison.OrdinalIgnoreCase ) )
			return PakCategory.CoreSmall;
		if ( family.StartsWith( "root_lgnd_skins_", StringComparison.OrdinalIgnoreCase ) )
			return PakCategory.Legend;
		if ( family.StartsWith( "mp_", StringComparison.OrdinalIgnoreCase ) )
			return PakCategory.Map;
		return PakCategory.Other;
	}

	public IReadOnlyList<string> MapNames { get; }
	public IReadOnlyCollection<string> ModelPaths => (IReadOnlyCollection<string>)_modelGuidsByPath.Keys;
	public IReadOnlyCollection<string> MapModelPaths => (IReadOnlyCollection<string>)_mapModelCatalog.Keys;
	public int AssetCount => _assets.Count;

	public bool IsEffectCard( Material material ) => material?.Name is { } name && _effectCards.ContainsKey( name );

	/// <summary>
	/// Loads and caches an Apex Legends color-correction LUT (<c>materials/correction/*.raw_hdr</c> or <c>.raw</c>)
	/// resampled for s&amp;box's native <see cref="ColorGrading"/> post-process component.
	/// </summary>
	public Texture LoadColorLookup( string relativePath )
	{
		if ( string.IsNullOrWhiteSpace( relativePath ) )
			return null;
		var norm = relativePath.Replace( '\\', '/' ).TrimStart( '/' );
		return _colorLookups.GetOrAdd( norm, path =>
		{
			var resolved = path;
			if ( !_fileSystem.FileExists( resolved ) )
			{
				var fallback = $"materials/correction/{Path.GetFileName( resolved )}";
				if ( _fileSystem.FileExists( fallback ) )
					resolved = fallback;
				else
					return null;
			}
			try
			{
				using var stream = _fileSystem.OpenRead( resolved );
				return ApexColorLookup.LoadFromStream( $"r5/lut/{resolved}", stream );
			}
			catch ( Exception e )
			{
				Log.Warning( $"[R5] Failed to load color correction LUT '{resolved}': {e.Message}" );
				return null;
			}
		} );
	}

	/// <summary>
	/// Resolves and loads an Apex Legends directional sun cloud-mask texture (e.g.
	/// <c>world/cloud_masks/mp_rr_tropic_island_avt_cloud_mask_col</c>) from the active map RPak.
	/// </summary>
	public Texture LoadCloudMaskTexture( string cloudMaskPath )
	{
		if ( string.IsNullOrWhiteSpace( cloudMaskPath ) )
			return null;
		var norm = cloudMaskPath.Trim().Replace( '\\', '/' ).TrimStart( '/' ).ToLowerInvariant();
		if ( norm.StartsWith( "texture/", StringComparison.Ordinal ) )
			norm = norm["texture/".Length..];
		if ( norm.EndsWith( ".rpak", StringComparison.Ordinal ) )
			norm = norm[..^5];
		if ( _cloudMasks.TryGetValue( norm, out var cached ) && cached is not null && cached.IsValid )
			return cached;

		var guid = RPakFile.Guid( $"texture/{norm}.rpak" );
		if ( !_assets.ContainsKey( guid ) )
		{
			var alt = RPakFile.Guid( $"texture\\{norm.Replace( '/', '\\' )}.rpak" );
			if ( _assets.ContainsKey( alt ) )
				guid = alt;
		}
		if ( !_assets.ContainsKey( guid ) )
			return null;

		var tex = LoadTexture( guid );
		if ( tex is not null && tex.IsValid )
			_cloudMasks[norm] = tex;
		return tex;
	}

	/// <summary>
	/// Returns a wind-disabled static material copy for merged per-cell HLOD meshes when <paramref name="material"/>
	/// uses local <c>ObjectPosition.z</c> vertex wind sway, or returns <paramref name="material"/> unchanged otherwise.
	/// </summary>
	public Material GetHlodMaterial( Material material )
	{
		if ( material?.Name is not { } name || !_windAnimatedMaterials.ContainsKey( name ) )
			return material;
		return _hlodStaticMaterials.GetOrAdd( name, _ =>
		{
			var copy = material.CreateCopy();
			copy.Set( "g_vR5WindParams", Vector4.Zero );
			return copy;
		} );
	}

	private static readonly HashSet<string> AllowedLegendBasePaks = new( StringComparer.OrdinalIgnoreCase )
	{
		"root_lgnd_skins_humans_class_light_pilot_light_wraith",
		"root_lgnd_skins_humans_class_medium_pilot_medium_stim",
		"root_lgnd_skins_humans_class_heavy_pilot_heavy_pathfinder",
		"root_lgnd_skins_humans_class_medium_pilot_medium_nova_01",
		"root_lgnd_skins_humans_class_medium_pilot_medium_holo",
		"root_lgnd_skins_humans_class_medium_pilot_medium_valkyrie",
		"root_lgnd_skins_humans_class_heavy_pilot_heavy_revenant",
		"root_lgnd_skins_techart_mshop_characters_legends_alter_alter_base_w",
		"root_lgnd_skins_techart_mshop_characters_legends_bangalore_pilot_medium_bangalore",
		"root_lgnd_skins_humans_class_medium_pilot_medium_fuse",
		"root_lgnd_skins_techart_mshop_characters_legends_ash_ash_base_w",
		"root_lgnd_skins_techart_mshop_characters_legends_madmaggie_madmaggie_base_w",
		"root_lgnd_skins_techart_mshop_characters_legends_ballistic_ballistic_base_w",
		"root_lgnd_skins_humans_class_medium_pilot_medium_bloodhound",
		"root_lgnd_skins_humans_class_medium_pilot_medium_crypto",
		"root_lgnd_skins_techart_mshop_characters_legends_seer_seer_base_w",
		"root_lgnd_skins_techart_mshop_characters_legends_vantage_vantage_base_w",
		"root_lgnd_skins_humans_class_light_pilot_light_lifeline",
		"root_lgnd_skins_humans_class_heavy_pilot_heavy_gibraltar",
		"root_lgnd_skins_humans_class_medium_pilot_medium_loba",
		"root_lgnd_skins_techart_mshop_characters_legends_newcastle_newcastle_base_w",
		"root_lgnd_skins_techart_mshop_characters_legends_conduit_conduit_base_w",
		"root_lgnd_skins_humans_class_heavy_pilot_heavy_caustic",
		"root_lgnd_skins_humans_class_light_pilot_light_wattson",
		"root_lgnd_skins_humans_class_medium_pilot_medium_rampart",
		"root_lgnd_skins_techart_mshop_characters_legends_catalyst_catalyst_base_w",
		"root_lgnd_skins_techart_mshop_characters_legends_sparrow_sparrow_base_w",
		"root_lgnd_skins_techart_mshop_characters_legends_overdrive_overdrive_base_w",
		"root_lgnd_skins_humans_class_medium_dummy_v20_base_w",
		"root_lgnd_skins_humans_class_medium_pilot_medium_dummie",
		"root_lgnd_skins_humans_class_heavy_pilot_heavy_revenant_legacy",
	};

	/// <summary>
	/// Rejects cosmetic Legend skin RPaks, dev dummy RPaks, and heirloom/artifact RPaks while permitting
	/// base Legend models, Shadow Royale, and Firing Range color Dummies.
	/// </summary>
	internal static bool IsBlacklistedPakFamily( string family )
	{
		if ( string.IsNullOrEmpty( family ) )
			return false;
		if ( family.StartsWith( "root_lgnd_skins_", StringComparison.OrdinalIgnoreCase ) )
			return !AllowedLegendBasePaks.Contains( family );
		return family.Contains( "heirloom", StringComparison.OrdinalIgnoreCase )
			|| family.Contains( "artifact", StringComparison.OrdinalIgnoreCase )
			|| family.Contains( "titansword", StringComparison.OrdinalIgnoreCase )
			|| family.Contains( "dev_dummy", StringComparison.OrdinalIgnoreCase )
			|| family.Contains( "dummy_v20_temp", StringComparison.OrdinalIgnoreCase );
	}

	/// <summary>
	/// Blacklists all cosmetic weapon skins, cosmetic Legend skins, dev dummies, and heirlooms/artifacts.
	/// Allows base weapons, non-heirloom melees (Bolo Sword, Data Knife, Shadow Royale Claws), base Legends,
	/// Shadow Royale, and Firing Range color Dummies.
	/// </summary>
	internal static bool IsBlacklistedModelPath( string path )
	{
		if ( string.IsNullOrEmpty( path ) )
			return false;
		var n = NormalizeModelPath( path );

		// 1. Block all heirlooms, artifacts, and Titan Sword (Bolo Sword, Data Knife, and Shadow Claws do not match).
		if ( n.Contains( "/heirloom/", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "heirloom_", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "_heirloom", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "/artifact/", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "artifact_", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "_artifact", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "/titansword/", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "titansword", StringComparison.OrdinalIgnoreCase ) )
			return true;

		// 2. Block dev/temp dummy variants (only dummy_v20_base_w/v color dummies are allowed).
		if ( n.Contains( "dev_dummy", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "dummy_v20_temp", StringComparison.OrdinalIgnoreCase ) )
			return true;

		// 3. Block all non-base cosmetic weapon models under mshop/weapons/class/ (only *_base_v / *_base_w / *_base).
		if ( n.StartsWith( "mdl/techart/mshop/weapons/class/", StringComparison.OrdinalIgnoreCase ) )
		{
			return !n.EndsWith( "_base_v.rmdl", StringComparison.OrdinalIgnoreCase )
				&& !n.EndsWith( "_base_w.rmdl", StringComparison.OrdinalIgnoreCase )
				&& !n.EndsWith( "_base.rmdl", StringComparison.OrdinalIgnoreCase );
		}

		// 4. Block all non-base cosmetic Legend models under mshop/characters/legends/.
		if ( n.StartsWith( "mdl/techart/mshop/characters/legends/", StringComparison.OrdinalIgnoreCase ) )
		{
			return !n.EndsWith( "_base_w.rmdl", StringComparison.OrdinalIgnoreCase )
				&& !n.EndsWith( "_base_v.rmdl", StringComparison.OrdinalIgnoreCase )
				&& !n.EndsWith( "/pilot_medium_bangalore.rmdl", StringComparison.OrdinalIgnoreCase )
				&& !n.EndsWith( "/pov_pilot_medium_bangalore.rmdl", StringComparison.OrdinalIgnoreCase );
		}

		// 5. Block any cosmetic skin / gladcard / holospray models under weapons or character directories.
		if ( n.StartsWith( "mdl/weapons/", StringComparison.OrdinalIgnoreCase )
			|| n.StartsWith( "mdl/weapons_r5/", StringComparison.OrdinalIgnoreCase )
			|| n.StartsWith( "mdl/humans/", StringComparison.OrdinalIgnoreCase )
			|| n.StartsWith( "mdl/techart/mshop/", StringComparison.OrdinalIgnoreCase ) )
		{
			if ( n.Contains( "_lgnd", StringComparison.OrdinalIgnoreCase )
				|| n.Contains( "_mythic", StringComparison.OrdinalIgnoreCase )
				|| n.Contains( "_prestige", StringComparison.OrdinalIgnoreCase )
				|| n.Contains( "_epic_", StringComparison.OrdinalIgnoreCase )
				|| n.Contains( "_rare_", StringComparison.OrdinalIgnoreCase )
				|| n.Contains( "gladcard", StringComparison.OrdinalIgnoreCase )
				|| n.Contains( "holospray", StringComparison.OrdinalIgnoreCase ) )
				return true;
		}

		return false;
	}

	/// <summary>Refuses to load materials belonging to blacklisted heirlooms, artifacts, dev dummies, or cosmetic skins.</summary>
	internal static bool IsBlacklistedMaterialName( string name )
	{
		if ( string.IsNullOrEmpty( name ) )
			return false;
		var n = NormalizeMaterialName( name );

		if ( n.Contains( "/heirloom/", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "heirloom_", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "_heirloom", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "/artifact/", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "artifact_", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "/titansword/", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "titansword", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "dev_dummy", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "dummy_v20_temp", StringComparison.OrdinalIgnoreCase ) )
			return true;

		// Holospray artwork materials live under models/weapons_r5/misc_holo_sprays/ with _epic_/_lgnd_ naming;
		// never let the weapon/legend skin filter block holospray graphics!
		if ( n.Contains( "holo_spray", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "hspray", StringComparison.OrdinalIgnoreCase ) )
			return false;

		if ( n.Contains( "models/weapons", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "models/humans", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "techart/mshop/", StringComparison.OrdinalIgnoreCase ) )
		{
			if ( n.Contains( "_lgnd", StringComparison.OrdinalIgnoreCase )
				|| n.Contains( "/lgnd_", StringComparison.OrdinalIgnoreCase )
				|| n.Contains( "_mythic", StringComparison.OrdinalIgnoreCase )
				|| n.Contains( "_prestige", StringComparison.OrdinalIgnoreCase )
				|| n.Contains( "_epic_", StringComparison.OrdinalIgnoreCase )
				|| n.Contains( "_rare_", StringComparison.OrdinalIgnoreCase )
				|| n.Contains( "_cmn_", StringComparison.OrdinalIgnoreCase ) )
				return true;
		}

		return false;
	}

	internal static bool IsHiddenMaterialName( string name )
	{
		if ( string.IsNullOrEmpty( name ) )
			return false;
		var n = name.Replace( '\\', '/' );
		return n.StartsWith( "tools/", StringComparison.OrdinalIgnoreCase )
			|| n.StartsWith( "debug/", StringComparison.OrdinalIgnoreCase )
			|| n.StartsWith( "dev/", StringComparison.OrdinalIgnoreCase )
			|| n.StartsWith( "world/dev/", StringComparison.OrdinalIgnoreCase )
			|| n.StartsWith( "models/dev/", StringComparison.OrdinalIgnoreCase )
			|| n.StartsWith( "mdl/dev/", StringComparison.OrdinalIgnoreCase )
			|| n.StartsWith( "world/utility/ar_", StringComparison.OrdinalIgnoreCase )
			|| n.StartsWith( "world/utility/lockdown_", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "ar_arena_start_barrier", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "ar_control_objective", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "lockdown_objective", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "tools/tools", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "fogvolume", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "nodraw", StringComparison.OrdinalIgnoreCase );
	}

	internal static bool IsAtmosphereEffectCardName( string name )
	{
		if ( string.IsNullOrEmpty( name ) )
			return false;
		var n = name.Replace( '\\', '/' );
		return n.StartsWith( "world/fx/", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "/world/fx/", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "godray", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "god_ray", StringComparison.OrdinalIgnoreCase );
	}

	private bool ReadStarPakExact( string starpakPath, long offset, Span<byte> destination )
	{
		if ( _isShutdown || string.IsNullOrEmpty( starpakPath ) || offset < 0 )
			return false;
		var entry = _starpakStreams.GetOrAdd( starpakPath, p =>
			_fileSystem.FileExists( p ) ? (new object(), _fileSystem.OpenRead( p )) : (null, null) );
		if ( entry.Stream is null )
			return false;
		lock ( entry.Lock )
		{
			if ( _isShutdown || offset + destination.Length > entry.Stream.Length )
				return false;
			entry.Stream.Position = offset;
			entry.Stream.ReadExactly( destination );
			return true;
		}
	}

	private void ReadMipBatchStarPak( ref Stream batchStream, string starpakPath, long offset, Span<byte> destination )
	{
		if ( _isShutdown )
			throw new ObjectDisposedException( nameof( ApexAssets ) );
		if ( string.IsNullOrEmpty( starpakPath ) || offset < 0 )
			throw new IOException( $"Invalid StarPak mip location ({starpakPath ?? "<null>"} @ {offset})." );

		if ( batchStream is null )
		{
			if ( !_fileSystem.FileExists( starpakPath ) )
				throw new IOException( $"StarPak file not found: {starpakPath}" );
			batchStream = _fileSystem.OpenRead( starpakPath )
				?? throw new IOException( $"Failed to open StarPak stream: {starpakPath}" );
		}

		if ( offset + destination.Length > batchStream.Length )
			throw new IOException( $"StarPak mip range [{offset}..{offset + destination.Length}) exceeds '{starpakPath}' length ({batchStream.Length})." );

		batchStream.Position = offset;
		batchStream.ReadExactly( destination );
	}

	public ApexAssets( BaseFileSystem fileSystem )
	{
		_fileSystem = fileSystem;
		const string directory = "paks/Win64";
		if ( !fileSystem.DirectoryExists( directory ) )
		{
			MapNames = [];
			return;
		}

		// Pick the newest patch for each RPak family (e.g. common(01).rpak supersedes common.rpak).
		var families = new Dictionary<string, (int Patch, string Path)>( StringComparer.OrdinalIgnoreCase );
		var maps = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

		foreach ( var name in fileSystem.FindFile( directory, "*.rpak" ) )
		{
			var path = $"{directory}/{name}";
			var match = PakNamePattern.Match( Path.GetFileName( path ) );
			if ( !match.Success )
				continue;
			var patch = match.Groups["patch"].Success ? int.Parse( match.Groups["patch"].Value ) : 0;
			var family = match.Groups["family"].Value;
			if ( IsBlacklistedPakFamily( family ) )
				continue;
			if ( !families.TryGetValue( family, out var current ) || current.Patch < patch )
				families[family] = (patch, path);

			if ( family.StartsWith( "mp_", StringComparison.OrdinalIgnoreCase )
				&& family.EndsWith( "_client_perm", StringComparison.OrdinalIgnoreCase ) )
			{
				maps.Add( family[..^"_client_perm".Length].ToLowerInvariant() );
			}
		}

		foreach ( var (family, entry) in families )
			_pakFamilies[family] = entry.Path;

		MapNames = maps.OrderBy( m => m, StringComparer.OrdinalIgnoreCase ).ToArray();

		// Index core shared paks + base Legend, Shadow Royale, and Firing Range color Dummy paks.
		// Cosmetic Legend skin RPaks and dev dummies are excluded by IsBlacklistedPakFamily.
		string[] corePaks =
		[
			"common_early", "common", "common_mp", "effects", "mp_lobby",
			.. AllowedLegendBasePaks,
		];
		foreach ( var core in corePaks )
		{
			if ( _pakFamilies.TryGetValue( core, out var path ) )
				AddPakPath( path );
		}

		if ( !ReadMetadataCache() )
		{
			ReadWeapons();
			_metadataDirty = true;
		}
		var indexed = ReadIndexCache() ?? BuildCoreIndex();
		for ( var i = 0; i < indexed.Length; i++ )
		{
			foreach ( var entry in indexed[i] )
			{
				if ( entry.Asset.Type == Mdl )
				{
					if ( string.IsNullOrEmpty( entry.ModelPath ) || IsBlacklistedModelPath( entry.ModelPath ) )
						continue;
					_assets.TryAdd( entry.Asset.Guid, (i, entry.Asset) );
					var norm = NormalizeModelPath( entry.ModelPath );
					_modelGuidsByPath.TryAdd( norm, entry.Asset.Guid );
					_modelPathsByGuid.TryAdd( entry.Asset.Guid, norm );
				}
				else
				{
					_assets.TryAdd( entry.Asset.Guid, (i, entry.Asset) );
				}
			}
		}

		// Load lightweight disk-cached catalog of all map-only props (mp_*.rpak) so map props appear in the Spawnlist
		// with zero startup RAM overhead and extract their owning map RPak strictly on demand.
		LoadOrBuildMapModelCatalog();
	}

	private int AddPakPath( string path )
	{
		lock ( _pakLock )
		{
			if ( _pakIndexByPath.TryGetValue( path, out var existing ) )
				return existing;
			var idx = _paks.Count;
			_paks.Add( path );
			_pakIndexByPath[path] = idx;
			return idx;
		}
	}

	/// <summary>
	/// Loads a single map's main RPak into the asset registry on demand and automatically unloads any previously
	/// loaded map RPak (1:1 with Apex Legends' active-map RPak residency), preventing multi-GB RAM growth across map switches.
	/// </summary>
	public void EnsureMapLoaded( string mapName )
	{
		if ( string.IsNullOrWhiteSpace( mapName ) )
			return;

		int pakIndex;
		lock ( _pakLock )
		{
			if ( string.Equals( _activeMap, mapName, StringComparison.OrdinalIgnoreCase ) )
				return;

			UnloadActiveMapLocked();

			_activeMap = mapName;
			if ( !_pakFamilies.TryGetValue( mapName, out var mainPath ) )
			{
				_activeMapPakIndex = -1;
				return;
			}
			pakIndex = AddPakPath( mainPath );
			_activeMapPakIndex = pakIndex;
		}

		var data = Extract( pakIndex );
		var overrides = new List<(ulong, (int, RPakFile.Asset)?)>( data.Pak.Assets.Length / 2 );
		var addedModels = new List<(string, ulong)>();

		foreach ( var asset in data.Pak.Assets )
		{
			if ( asset.Type == Matl || asset.Type == Txtr || asset.Type == Msnp || asset.Type == Shds || asset.Type == Shdr
				|| asset.Type == Mdl || asset.Type == Arig || asset.Type == Aseq || asset.Type == Asqd || asset.Type == Efct || asset.Type == Cube )
			{
				if ( asset.Type == Mdl )
				{
					var name = data.Pak.ReadString( data.Pak.ReadPointer( asset.Header, 0x08 ) );
					if ( string.IsNullOrEmpty( name ) || IsBlacklistedModelPath( name ) )
						continue;
					var prev = _assets.TryGetValue( asset.Guid, out var existing ) ? ((int, RPakFile.Asset)?)existing : null;
					overrides.Add( (asset.Guid, prev) );
					_assets[asset.Guid] = (pakIndex, asset);
					var norm = NormalizeModelPath( name );
					if ( _modelGuidsByPath.TryAdd( norm, asset.Guid ) )
					{
						_modelPathsByGuid.TryAdd( asset.Guid, norm );
						addedModels.Add( (norm, asset.Guid) );
					}
					continue;
				}
				var prevAsset = _assets.TryGetValue( asset.Guid, out var existingAsset ) ? ((int, RPakFile.Asset)?)existingAsset : null;
				overrides.Add( (asset.Guid, prevAsset) );
				_assets[asset.Guid] = (pakIndex, asset);
				if ( asset.Type == Matl && asset.HeaderSize >= 192 )
				{
					var isSnap = asset.Version >= 23 && asset.HeaderSize <= 208;
					var matName = data.Pak.ReadString( data.Pak.ReadPointer( asset.Header, isSnap ? 0x18 : 0x10 ) );
					if ( !string.IsNullOrEmpty( matName )
						&& !matName.StartsWith( "depth/", StringComparison.OrdinalIgnoreCase )
						&& !matName.EndsWith( "_colpass", StringComparison.OrdinalIgnoreCase ) )
					{
						var clean = matName.Replace( '\\', '/' );
						_activeMapMatGuidsByName[clean] = asset.Guid;
						var norm = NormalizeMaterialName( clean );
						if ( !string.IsNullOrEmpty( norm ) )
							_activeMapMatGuidsByName.TryAdd( norm, asset.Guid );
					}
				}
			}
		}

		lock ( _pakLock )
		{
			if ( _activeMapPakIndex == pakIndex )
			{
				_activeMapAssetOverrides.AddRange( overrides );
				_activeMapModelPaths.AddRange( addedModels );
			}
		}
	}

	private void UnloadActiveMapLocked()
	{
		if ( string.IsNullOrEmpty( _activeMap ) )
			return;

		var oldMap = _activeMap;
		var oldPakIndex = _activeMapPakIndex;
		long freedBytes = 0;

		for ( var i = _activeMapAssetOverrides.Count - 1; i >= 0; i-- )
		{
			var (guid, prev) = _activeMapAssetOverrides[i];
			if ( prev is { } p )
				_assets[guid] = p;
			else
				_assets.TryRemove( guid, out _ );
		}
		_activeMapAssetOverrides.Clear();

		foreach ( var (path, guid) in _activeMapModelPaths )
		{
			_modelGuidsByPath.TryRemove( path, out _ );
			_modelPathsByGuid.TryRemove( guid, out _ );
		}
		_activeMapModelPaths.Clear();

		foreach ( var tg in _activeMapTextureGuids.Keys )
			_textures.TryRemove( tg, out _ );
		_activeMapTextureGuids.Clear();

		foreach ( var mn in _activeMapMaterialNames.Keys )
			_materials.TryRemove( mn, out _ );
		_activeMapMaterialNames.Clear();
		_activeMapMatGuidsByName.Clear();

		if ( oldPakIndex >= 0 && _extracted.TryRemove( oldPakIndex, out var oldLazy ) && oldLazy.IsValueCreated )
			freedBytes += oldLazy.Value.Pak.Size;

		if ( _mapWraps.TryRemove( oldMap, out var oldWraps ) )
		{
			foreach ( var buf in oldWraps.Values )
				freedBytes += buf?.Length ?? 0;
		}
		_mapWrapTicks.TryRemove( oldMap, out _ );
		_mapCubemaps.TryRemove( oldMap, out _ );

		_activeMap = null;
		_activeMapPakIndex = -1;

		CloseUnusedStarPaks();
		if ( freedBytes > 0 )
			Log.Info( $"Apex Legends: unloaded map '{oldMap}' (~{freedBytes / (1024f * 1024f):0.0} MB RPak/BSP buffers freed)" );
	}

	/// <summary>Drops raw decompressed BSP/lump/entity wrap buffers once a map and its 3D skybox have finished building.</summary>
	public void ReleaseMapWraps( string mapName )
	{
		if ( string.IsNullOrEmpty( mapName ) )
			return;
		if ( _mapWraps.TryRemove( mapName, out _ ) )
			_mapWrapTicks.TryRemove( mapName, out _ );
	}

	/// <summary>
	/// Drops one-shot map build buffers (decompressed 600MB–1.4GB map RPak CPU pages and transient cubemap arrays)
	/// once the map has finished constructing all GPU-resident meshes, textures, materials, and prop models.
	/// Core, weapon, and effects RPaks stay 100% resident so weapon/inspect animations never stall.
	/// </summary>
	public void ReleaseMapBuildBuffers( string mapName )
	{
		if ( string.IsNullOrEmpty( mapName ) )
			return;
		_mapCubemaps.TryRemove( mapName, out _ );
		var pakIdx = _activeMapPakIndex;
		if ( pakIdx >= 0 && string.Equals( _activeMap, mapName, StringComparison.OrdinalIgnoreCase )
			&& _extracted.TryRemove( pakIdx, out var lazy ) && lazy.IsValueCreated )
		{
			var mb = lazy.Value.Pak.Size / (1024f * 1024f);
			CloseUnusedStarPaks();
			Log.Info( $"Apex Legends: released {mb:0.0} MB build-time RPak CPU buffer for '{mapName}' (all GPU assets & core/weapon RPaks remain resident)" );
		}
	}

	/// <summary>Lists all material names indexed from the currently active map's RPak.</summary>
	public IReadOnlyCollection<string> GetActiveMapMaterialNames() => (IReadOnlyCollection<string>)_activeMapMatGuidsByName.Keys;

	/// <summary>
	/// Reads Apex Legends Season 24+ Landscape (<c>rmap</c> + <c>llyr</c> + 1024×1024 <c>RGBA32_UINT</c> splat cell table)
	/// from the active map RPak, giving 1:1 smooth per-cell biome layer assignments across World's Edge, Broken Moon, and Storm Point.
	/// </summary>
	public bool TryReadActiveMapLandscape( out RmapLandscapeData landscape )
	{
		landscape = default;
		var pakIdx = _activeMapPakIndex;
		if ( pakIdx < 0 )
			return false;

		var pak = Extract( pakIdx ).Pak;
		RPakFile.Asset? rmapAsset = null;
		Dictionary<ulong, RPakFile.Asset> byGuid = null;
		foreach ( var a in pak.Assets )
		{
			if ( a.Type == Rmap )
				rmapAsset = a;
		}
		if ( rmapAsset is not { } rmap || rmap.HeaderSize < 0x68 )
			return false;

		byGuid = new Dictionary<ulong, RPakFile.Asset>( pak.Assets.Length / 2 );
		foreach ( var a in pak.Assets )
		{
			if ( a.Type == Txtr || a.Type == Llyr )
				byGuid[a.Guid] = a;
		}

		try
		{
			var p60 = pak.ReadPointer( rmap.Header, 0x60 );
			if ( !p60.IsValid )
				return false;
			var hdr = pak.Read( p60, 0xD0 );
			var tex1Guid = BinaryPrimitives.ReadUInt64LittleEndian( hdr[0x08..] );
			var sizeX = BinaryPrimitives.ReadSingleLittleEndian( hdr[0x60..] );
			var sizeY = BinaryPrimitives.ReadSingleLittleEndian( hdr[0x64..] );
			var origX = BinaryPrimitives.ReadSingleLittleEndian( hdr[0x68..] );
			var origY = BinaryPrimitives.ReadSingleLittleEndian( hdr[0x6C..] );
			if ( !float.IsFinite( sizeX ) || !float.IsFinite( sizeY ) || sizeX <= 100f || sizeY <= 100f )
				return false;

			const int expectedBytes = 1024 * 1024 * 16;
			if ( !byGuid.TryGetValue( tex1Guid, out var tex1Asset ) || !tex1Asset.Cpu.IsValid )
				return false;
			if ( pak.PageSize( tex1Asset.Cpu.Index ) - tex1Asset.Cpu.Offset < expectedBytes )
				return false;
			var layerMap = pak.Read( tex1Asset.Cpu, expectedBytes ).ToArray();

			var pB0 = pak.ReadPointer( p60, 0xB0 );
			if ( !pB0.IsValid )
				return false;
			var rem = pak.ReadPageRemaining( pB0 );
			var layers = new List<RmapLayerInfo>( 48 );
			for ( var ofs = 0; ofs + 8 <= rem.Length; ofs += 8 )
			{
				var lg = BinaryPrimitives.ReadUInt64LittleEndian( rem[ofs..] );
				if ( !byGuid.TryGetValue( lg, out var la ) || la.Type != Llyr || la.HeaderSize < 0x6C )
					break;
				var matName = (pak.ReadString( pak.ReadPointer( la.Header, 8 ) ) ?? "").Replace( '\\', '/' );
				var lhdr = pak.Read( la.Header, 0x6C );
				var tint = new Vector3(
					BinaryPrimitives.ReadSingleLittleEndian( lhdr[0x60..] ),
					BinaryPrimitives.ReadSingleLittleEndian( lhdr[0x64..] ),
					BinaryPrimitives.ReadSingleLittleEndian( lhdr[0x68..] ) );
				if ( !float.IsFinite( tint.x ) || !float.IsFinite( tint.y ) || !float.IsFinite( tint.z ) )
					tint = Vector3.Zero;
				layers.Add( new RmapLayerInfo( matName, tint ) );
			}
			if ( layers.Count == 0 )
				return false;

			landscape = new RmapLandscapeData( new Vector2( origX, origY ), new Vector2( sizeX, sizeY ), layerMap, layers.ToArray() );
			return true;
		}
		catch ( Exception e ) when ( e is InvalidDataException or ArgumentOutOfRangeException )
		{
			Log.Warning( $"Apex Legends: failed parsing RMAP landscape: {e.Message}" );
			return false;
		}
	}

	/// <summary>Marks the selected Legend's skin RPak as active and immediately evicts all other Legend RPak buffers.</summary>
	public void SetActiveLegendModel( string modelPath )
	{
		if ( string.IsNullOrEmpty( modelPath ) )
			return;
		var newIdx = -1;
		if ( TryGetModelGuid( modelPath, out var guid ) && _assets.TryGetValue( guid, out var entry ) )
			newIdx = entry.Pak;
		_activeLegendPakIndex = newIdx;

		long freed = 0;
		foreach ( var (idx, lazy) in _extracted )
		{
			if ( idx == newIdx || !lazy.IsValueCreated ) continue;
			var data = lazy.Value;
			if ( data.Category == PakCategory.Legend && _extracted.TryRemove( idx, out _ ) )
				freed += data.Pak.Size;
		}
		if ( freed > 0 )
			CloseUnusedStarPaks();
	}

	/// <summary>Persists startup metadata cache and frees any temporary non-core RPak buffers while keeping core/weapon RPaks ready.</summary>
	public void FinishMountBootstrap()
	{
		if ( _metadataDirty )
		{
			WriteMetadataCache();
			_metadataDirty = false;
		}
		TrimIdlePaks( forceAll: false );
	}

	/// <summary>
	/// Evicts idle map RPaks, BSP wraps, and inactive Legend RPaks to keep RAM low, while keeping core &amp; weapon RPaks
	/// (<c>common</c>, <c>common_mp</c>, <c>common_early</c>, <c>effects</c>, <c>mp_lobby</c>) resident for instant weapon/anim access.
	/// Pass <paramref name="forceAll"/> = <c>true</c> to force-evict all RPak buffers on demand.
	/// </summary>
	public long TrimIdlePaks( bool forceAll = false )
	{
		var now = NowMs;
		if ( !forceAll && now - _lastTrimTick < 5000 )
			return 0;
		_lastTrimTick = now;

		long freed = 0;

		foreach ( var (map, tick) in _mapWrapTicks )
		{
			if ( forceAll || now - tick >= 15000 )
			{
				if ( _mapWraps.TryRemove( map, out var wraps ) )
				{
					foreach ( var b in wraps.Values ) freed += b?.Length ?? 0;
				}
				_mapWrapTicks.TryRemove( map, out _ );
			}
		}

		foreach ( var (idx, lazy) in _extracted )
		{
			if ( !lazy.IsValueCreated ) continue;
			var data = lazy.Value;
			var idleMs = now - data.LastAccessTick;
			if ( !forceAll && idleMs < 3000 ) continue;

			// Keep all core/weapon/effects/lobby RPaks, the currently active map RPak, and the active Legend RPak
			// resident in RAM so flying around the map or inspecting weapons never stalls to re-decompress an RPak from disk.
			// Map RPaks are still cleanly freed when switching maps (UnloadActiveMapLocked), and inactive Legend RPaks are freed when switching Legends.
			if ( !forceAll && (data.Category is PakCategory.CoreLarge or PakCategory.CoreSmall or PakCategory.Other
				|| idx == _activeMapPakIndex
				|| idx == _activeLegendPakIndex) )
				continue;

			var ttlMs = data.Category switch
			{
				PakCategory.Legend => 5_000L,
				_ => 25_000L,
			};

			if ( forceAll || idleMs >= ttlMs )
			{
				if ( _extracted.TryRemove( idx, out _ ) )
					freed += data.Pak.Size;
			}
		}

		if ( forceAll )
		{
			lock ( _uiPakLock )
			{
				if ( _uiPak is not null )
				{
					freed += _uiPak.Size;
					_uiPak = null;
				}
			}
		}

		if ( freed > 0 )
			CloseUnusedStarPaks();
		return freed;
	}

	private void EnforceMemoryBudget( int excludeIndex )
	{
		const long maxNonCoreBytes = 512L * 1024 * 1024; // 512 MB cap on non-core (map + legend) RPak buffers
		var now = NowMs;
		long nonCoreTotal = 0;
		var candidates = new List<(int Index, long LastTick, long Size)>();

		foreach ( var (idx, lazy) in _extracted )
		{
			if ( !lazy.IsValueCreated ) continue;
			var data = lazy.Value;
			if ( data.Category is PakCategory.CoreLarge or PakCategory.CoreSmall or PakCategory.Other
				|| idx == _activeMapPakIndex
				|| idx == _activeLegendPakIndex )
				continue;
			var size = data.Pak.Size;
			nonCoreTotal += size;
			var lastTick = data.LastAccessTick;
			if ( idx != excludeIndex && now - lastTick >= 3000 )
				candidates.Add( (idx, lastTick, size) );
		}

		if ( nonCoreTotal <= maxNonCoreBytes || candidates.Count == 0 )
			return;

		candidates.Sort( ( a, b ) => a.LastTick.CompareTo( b.LastTick ) );
		long freed = 0;
		foreach ( var (idx, _, size) in candidates )
		{
			if ( nonCoreTotal - freed <= maxNonCoreBytes * 3 / 4 )
				break;
			if ( _extracted.TryRemove( idx, out _ ) )
				freed += size;
		}
		if ( freed > 0 )
			CloseUnusedStarPaks();
	}

	private void CloseUnusedStarPaks()
	{
		var inUse = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var lazy in _extracted.Values )
		{
			if ( !lazy.IsValueCreated ) continue;
			var d = lazy.Value;
			foreach ( var sp in d.StarPaks )
				if ( ResolveStarPakPath( d.StarPaks, Array.IndexOf( d.StarPaks, sp ) ) is { } p ) inUse.Add( p );
			foreach ( var sp in d.OptStarPaks )
				if ( ResolveStarPakPath( d.OptStarPaks, Array.IndexOf( d.OptStarPaks, sp ) ) is { } p ) inUse.Add( p );
		}
		foreach ( var key in _starpakStreams.Keys )
		{
			if ( inUse.Contains( key ) ) continue;
			if ( _starpakStreams.TryRemove( key, out var entry ) && entry.Stream is not null )
			{
				lock ( entry.Lock )
					entry.Stream.Dispose();
			}
		}
	}

	/// <summary>Returns live resident RPak &amp; BSP wrap memory stats for diagnostics and the Apex Menu.</summary>
	public (int ResidentPaks, long ResidentPakBytes, long WrapBytes, int OpenStarPaks, string ActiveMap, string[] PakSummaries) GetMemoryStats()
	{
		long pakBytes = 0;
		var summaries = new List<string>();
		foreach ( var lazy in _extracted.Values )
		{
			if ( !lazy.IsValueCreated ) continue;
			var d = lazy.Value;
			pakBytes += d.Pak.Size;
			summaries.Add( $"{Path.GetFileName( d.PakPath )} ({d.Pak.Size / (1024f * 1024f):0.0} MB)" );
		}
		long wrapBytes = 0;
		foreach ( var dict in _mapWraps.Values )
			foreach ( var b in dict.Values )
				wrapBytes += b?.Length ?? 0;
		return (summaries.Count, pakBytes, wrapBytes, _starpakStreams.Count, _activeMap ?? "None", summaries.ToArray());
	}

	public void Shutdown()
	{
		_isShutdown = true;
		_extracted.Clear();
		_mapWraps.Clear();
		_mapWrapTicks.Clear();
		_mapCubemaps.Clear();
		_windAnimatedMaterials.Clear();
		_hlodStaticMaterials.Clear();
		lock ( _uiPakLock )
			_uiPak = null;
		foreach ( var key in _starpakStreams.Keys )
		{
			if ( _starpakStreams.TryRemove( key, out var entry ) && entry.Stream is not null )
			{
				lock ( entry.Lock )
					entry.Stream.Dispose();
			}
		}
	}

	private readonly ConcurrentDictionary<string, Dictionary<int, Texture>> _mapCubemaps = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Loads all baked HDR BC6H cubemaps for a map from its main RPak:
	/// supports modern Apex v52/v54 <c>cube</c> v3 assets (StarPak face-major BC6H with optional Oodle compression)
	/// and legacy v48–v51 <c>texture/maps/&lt;mapName&gt;/cubemaps_hdr.rpak</c> TXTR arrays.
	/// </summary>
	public Dictionary<int, Texture> LoadMapCubemaps( string mapName ) => _mapCubemaps.GetOrAdd( mapName, name =>
	{
		var result = new Dictionary<int, Texture>();
		if ( !_pakFamilies.TryGetValue( name, out var mainPath ) )
			return result;

		var pakIndex = AddPakPath( mainPath );
		var data = Extract( pakIndex );
		var pak = data.Pak;

		// Path 1: Apex v52/v54 individual `cube` v3 assets stored face-major in StarPak (e.g. 256x256 BC6H x 6 faces x 9 mips).
		foreach ( var asset in pak.Assets )
		{
			if ( asset.Type != Cube || asset.HeaderSize < 44 || asset.StarpakOffset < 0 )
				continue;
			try
			{
				var h = pak.Read( asset.Header, Math.Min( asset.HeaderSize, 56 ) );
				var width = BinaryPrimitives.ReadUInt16LittleEndian( h[0x10..] );
				var height = BinaryPrimitives.ReadUInt16LittleEndian( h[0x12..] );
				var probeIdx = BinaryPrimitives.ReadInt32LittleEndian( h[0x14..] );
				var storedBytes = BinaryPrimitives.ReadInt32LittleEndian( h[0x18..] );
				var compType = BinaryPrimitives.ReadUInt16LittleEndian( h[0x20..] );
				var faceStride = BinaryPrimitives.ReadInt32LittleEndian( h[0x28..] );
				if ( width < 16 || width > 1024 || width != height || faceStride <= 0 || probeIdx < 0 )
					continue;

				var mip0Blocks = (width + 3) / 4;
				var mip0Bytes = mip0Blocks * mip0Blocks * 16;
				if ( faceStride < mip0Bytes )
					continue;

				var spPath = ResolveStarPakPath( data.StarPaks, asset.StarpakIndex );
				if ( spPath is null )
					continue;

				var totalBytes = faceStride * 6;
				byte[] raw;
				if ( compType == 3 && storedBytes > 0 )
				{
					var compressed = new byte[storedBytes];
					if ( !ReadStarPakExact( spPath, asset.StarpakDataOffset, compressed ) )
						continue;
					raw = OodleDecompressor.Decompress( compressed, totalBytes );
				}
				else
				{
					raw = new byte[totalBytes];
					if ( !ReadStarPakExact( spPath, asset.StarpakDataOffset, raw ) )
						continue;
				}
				if ( raw is null || raw.Length < totalBytes )
					continue;

				// Apex cube v3 stores ALL pre-convolved BC6H mip levels contiguously per face (faceStride = sum of mips 0..N).
				// Re-pack into s&box TextureCubeBuilder order: smallest mip first (mip = mipCount-1 .. 0), 6 faces per mip,
				// so Source 2 PBR IBL roughness reflections work across all surfaces (glass, water, glossy metal, weapons).
				var mipOffsets = new List<int>( 10 );
				var mipSizes = new List<int>( 10 );
				var faceSum = 0;
				for ( var mw = width; ; mw >>= 1 )
				{
					var b = Math.Max( 1, (mw + 3) / 4 );
					var sz = b * b * 16;
					if ( faceSum + sz > faceStride )
						break;
					mipOffsets.Add( faceSum );
					mipSizes.Add( sz );
					faceSum += sz;
					if ( mw <= 1 )
						break;
				}
				var mipCount = mipSizes.Count;
				if ( mipCount <= 0 )
					continue;

				var cubeData = new byte[faceSum * 6];
				var dst = 0;
				for ( var m = mipCount - 1; m >= 0; m-- )
				{
					var mOfs = mipOffsets[m];
					var mSz = mipSizes[m];
					for ( var f = 0; f < 6; f++ )
					{
						Buffer.BlockCopy( raw, f * faceStride + mOfs, cubeData, dst, mSz );
						dst += mSz;
					}
				}

				var cubeTex = new TextureCubeBuilder()
					.WithFormat( ImageFormat.BC6H )
					.WithSize( width, height )
					.WithData( cubeData, cubeData.Length )
					.WithMips( mipCount )
					.WithStaticUsage()
					.Finish();
				if ( cubeTex is not null )
					result[probeIdx] = cubeTex;
			}
			catch ( Exception ex )
			{
				Log.Warning( $"Apex cubemap 0x{asset.Guid:X} in {name}: {ex.Message}" );
			}
		}

		if ( result.Count > 0 )
			return result;

		// Path 2: Legacy Apex v48-v51 cubemap array TXTR (`texture/maps/<mapName>/cubemaps_hdr.rpak`).
		var legacyGuid = RPakFile.Guid( $"texture/maps/{name}/cubemaps_hdr.rpak" );
		foreach ( var asset in pak.Assets )
		{
			if ( asset.Guid != legacyGuid || asset.Type != Txtr || asset.HeaderSize < 40 || !asset.Cpu.IsValid )
				continue;
			try
			{
				var h = pak.Read( asset.Header, Math.Min( asset.HeaderSize, 56 ) );
				var modern = asset.Version >= 9;
				var fmt = BinaryPrimitives.ReadUInt16LittleEndian( h[(modern ? 8 : 22)..] );
				var w = BinaryPrimitives.ReadUInt16LittleEndian( h[(modern ? 10 : 16)..] );
				var ht = BinaryPrimitives.ReadUInt16LittleEndian( h[(modern ? 12 : 18)..] );
				var faces = (int)(modern ? h[16] : h[30]);
				var mips = (int)(modern ? h[24] : h[33]);
				if ( (fmt != 10 && fmt != 11) || w < 16 || w != ht || faces < 6 || faces % 6 != 0 || mips <= 0 )
					continue;

				var probeCount = faces / 6;
				var smallerBytes = 0;
				for ( var m = mips - 1; m >= 1; --m )
				{
					var b = Math.Max( 1, ((w >> m) + 3) / 4 );
					smallerBytes += b * b * 16 * faces;
				}
				var topBlocks = Math.Max( 1, (w + 3) / 4 );
				var faceBytes = topBlocks * topBlocks * 16;
				var totalBytes = smallerBytes + faceBytes * faces;
				var pixels = pak.Read( asset.Cpu, totalBytes );
				for ( var p = 0; p < probeCount; p++ )
				{
					var cubeMip0 = pixels.Slice( smallerBytes + p * 6 * faceBytes, faceBytes * 6 ).ToArray();
					var cubeTex = new TextureCubeBuilder()
						.WithFormat( ImageFormat.BC6H )
						.WithSize( w, w )
						.WithData( cubeMip0, cubeMip0.Length )
						.WithMips( 1 )
						.WithStaticUsage()
						.Finish();
					if ( cubeTex is not null )
						result[p] = cubeTex;
				}
			}
			catch ( Exception ex )
			{
				Log.Warning( $"Apex legacy cubemap array in {name}: {ex.Message}" );
			}
			break;
		}

		return result;
	} );

	private readonly ConcurrentDictionary<string, Texture> _mapThumbnails = new( StringComparer.OrdinalIgnoreCase );
	private readonly ConcurrentDictionary<string, Texture> _uiIcons = new( StringComparer.OrdinalIgnoreCase );
	private readonly object _uiPakLock = new();
	private RPakFile _uiPak;
	private RPakFile _uiLobbyPak;
	private Dictionary<ulong, (RPakFile Pak, RPakFile.Asset Asset)> _uiImagesByGuid;
	private List<string> _uiPortraitCandidates;
	private bool _uiPakTried;

	private void EnsureUiPakLoaded()
	{
		if ( _uiPakTried ) return;
		lock ( _uiPakLock )
		{
			if ( _uiPakTried ) return;
			_uiPakTried = true;
			try
			{
				var uiia = RPakFile.FourCC( "uiia" );
				var dict = new Dictionary<ulong, (RPakFile Pak, RPakFile.Asset Asset)>( 14000 );
				foreach ( var family in new[] { "ui", "ui_lobby", "ui_ingame_core" } )
				{
					var pakPath = _pakFamilies.TryGetValue( family, out var p ) ? p : (family == "ui" ? "paks/Win64/ui.rpak" : null);
					if ( string.IsNullOrEmpty( pakPath ) || _fileSystem is null || !_fileSystem.FileExists( pakPath ) )
						continue;
					try
					{
						var pak = new RPakFile( _fileSystem, pakPath );
						if ( family == "ui" )
							_uiPak = pak;
						else if ( family == "ui_lobby" )
							_uiLobbyPak = pak;
						foreach ( var a in pak.Assets )
						{
							if ( a.Type == uiia )
								dict.TryAdd( a.Guid, (pak, a) );
						}
					}
					catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
					{
						Log.Trace( $"Apex Legends: failed opening {pakPath} for UI icons: {e.Message}" );
					}
				}
				_uiImagesByGuid = dict;
			}
			catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
			{
				Log.Trace( $"Apex Legends: failed opening ui.rpak for HUD icons: {e.Message}" );
			}
		}
	}

	/// <summary>
	/// Discovers all valid <c>rui/...</c> portrait/character icon paths present in mounted UI/settings RPaks
	/// whose <c>uiia</c> textures exist in <c>ui.rpak</c> or <c>ui_lobby.rpak</c>.
	/// </summary>
	public IReadOnlyList<string> GetDiscoveredPortraitPaths()
	{
		if ( _uiPortraitCandidates is not null )
			return _uiPortraitCandidates;
		EnsureUiPakLoaded();
		lock ( _uiPakLock )
		{
			if ( _uiPortraitCandidates is not null )
				return _uiPortraitCandidates;
			var found = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			if ( _uiImagesByGuid is not null && _uiImagesByGuid.Count > 0 )
			{
				void ScanPak( RPakFile pak )
				{
					if ( pak is null ) return;
					for ( var p = 0; ; p++ )
					{
						var sz = pak.PageSize( p );
						if ( sz <= 0 ) break;
						var span = pak.Read( new RPakFile.PagePtr( p, 0 ), sz );
						var i = 0;
						while ( i + 8 < span.Length )
						{
							// Fast scan for ASCII "rui/"
							if ( span[i] == (byte)'r' && span[i + 1] == (byte)'u' && span[i + 2] == (byte)'i' && span[i + 3] == (byte)'/' )
							{
								var end = i + 4;
								while ( end < span.Length && span[end] >= 0x20 && span[end] < 0x7F && span[end] != (byte)'"' && span[end] != (byte)'\'' && span[end] != (byte)' ' )
									end++;
								var len = end - i;
								if ( len is > 8 and < 180 )
								{
									var s = System.Text.Encoding.ASCII.GetString( span.Slice( i, len ) ).TrimEnd( '.', ',', ';', ')' );
									if ( s.EndsWith( ".rpak", StringComparison.OrdinalIgnoreCase ) )
										s = s[..^5];
									if ( (s.Contains( "portrait", StringComparison.OrdinalIgnoreCase )
										|| s.Contains( "character", StringComparison.OrdinalIgnoreCase )
										|| s.Contains( "char_select", StringComparison.OrdinalIgnoreCase )
										|| s.Contains( "legend", StringComparison.OrdinalIgnoreCase )
										|| s.Contains( "gcard", StringComparison.OrdinalIgnoreCase )
										|| s.Contains( "unitframe", StringComparison.OrdinalIgnoreCase ))
										&& _uiImagesByGuid.ContainsKey( RPakFile.Guid( $"ui_image/{s.ToLowerInvariant()}.rpak" ) ) )
									{
										found.Add( s.ToLowerInvariant() );
									}
								}
								i = end;
								continue;
							}
							i++;
						}
					}
				}

				ScanPak( _uiPak );
				ScanPak( _uiLobbyPak );
			}
			_uiPortraitCandidates = found.OrderBy( x => x, StringComparer.OrdinalIgnoreCase ).ToList();
			return _uiPortraitCandidates;
		}
	}

	/// <summary>
	/// Loads a real Apex Legends HUD / UI icon from <c>ui.rpak</c> or <c>ui_lobby.rpak</c> by its RUI path
	/// (e.g. <c>rui/weapon_icons/r5/weapon_r97</c>, <c>rui/hud/tactical_icons/tactical_wraith</c>,
	/// <c>rui/hud/loot/loot_stim_shield_large</c>), decoded at full HD resolution with alpha (cached).
	/// </summary>
	public Texture LoadUiIcon( string ruiPath )
	{
		if ( string.IsNullOrWhiteSpace( ruiPath ) )
			return null;
		var clean = ruiPath.Trim().Replace( '\\', '/' ).TrimStart( '/' ).ToLowerInvariant();
		if ( clean.EndsWith( ".rpak", StringComparison.OrdinalIgnoreCase ) )
			clean = clean[..^5];
		return _uiIcons.GetOrAdd( clean, key =>
		{
			EnsureUiPakLoaded();
			if ( _uiImagesByGuid is null )
				return null;
			var guid = RPakFile.Guid( $"ui_image/{key}.rpak" );
			if ( !_uiImagesByGuid.TryGetValue( guid, out var entry ) )
				return null;
			return ApexUiImage.LoadUiIcon( _fileSystem, entry.Pak, entry.Asset, $"respawn/r5/ui/{key}.vtex" );
		} );
	}

	/// <summary>Returns the official Apex <c>hud_icon</c> RUI path from a weapon's <c>wepn</c> asset.</summary>
	public string GetWeaponHudIconPath( string weaponScriptName ) =>
		WeaponData( weaponScriptName )?.Text( "hud_icon" )
		?? WeaponData( weaponScriptName )?.Text( "menu_icon" );

	/// <summary>Loads a map's official loadscreen art from its <c>&lt;mapName&gt;_loadscreen.rpak</c> (cached).</summary>
	public Texture LoadMapThumbnail( string mapName ) => _mapThumbnails.GetOrAdd( mapName, name =>
	{
		var texName = $"respawn/r5/loadscreens/{name}.vtex";
		if ( _pakFamilies.TryGetValue( $"{name}_loadscreen", out var pakPath )
			&& ApexUiImage.LoadMapThumbnail( _fileSystem, pakPath, texName ) is { } tex )
			return tex;
		if ( name.EndsWith( "_uh", StringComparison.OrdinalIgnoreCase )
			&& _pakFamilies.TryGetValue( $"{name[..^3]}_loadscreen", out var basePath )
			&& ApexUiImage.LoadMapThumbnail( _fileSystem, basePath, texName ) is { } baseTex )
			return baseTex;
		if ( _pakFamilies.TryGetValue( "loadscreen_custom_01", out var fallbackPath ) )
			return ApexUiImage.LoadMapThumbnail( _fileSystem, fallbackPath, texName );
		return null;
	} );

	private readonly Dictionary<string, ApexWeaponData> _weapons = new( StringComparer.OrdinalIgnoreCase );
	internal ApexWeaponData WeaponData( string name ) => name is null ? null : _weapons.GetValueOrDefault( name == "mp_weapon_sheila" ? "mp_weapon_mounted_turret_weapon" : name );

	private void ReadWeapons()
	{
		if ( !_pakFamilies.TryGetValue( "common", out var path ) ) return;
		var pak = Extract( AddPakPath( path ) ).Pak;
		var wepn = RPakFile.FourCC( "wepn" );
		foreach ( var asset in pak.Assets )
		{
			if ( asset.Type != wepn || asset.Version != 1 || asset.HeaderSize < 32 ) continue;
			try
			{
				var name = pak.ReadString( pak.ReadPointer( asset.Header, 0 ) );
				if ( !string.IsNullOrEmpty( name ) )
					_weapons[name] = ApexWeaponData.Read( pak, pak.ReadPointer( asset.Header, 8 ) );
			}
			catch ( Exception ex ) when ( ex is InvalidDataException or ArgumentOutOfRangeException )
			{
				Log.Warning( $"Invalid WEPN {asset.Guid:X} in {path}: {ex.Message}" );
			}
		}
	}

	/// <summary>Extracts all wrapped files (.bsp, .bsp_lump.client, .ent) for a map from its RPaks (briefly cached across main + skybox load).</summary>
	public Dictionary<string, byte[]> LoadMapWraps( string mapName )
	{
		_mapWrapTicks[mapName] = NowMs;
		return _mapWraps.GetOrAdd( mapName, name =>
	{
		var wraps = new Dictionary<string, byte[]>( StringComparer.OrdinalIgnoreCase );
		foreach ( var family in new[] { name, $"{name}_client_perm", $"{name}_client_temp" } )
		{
			if ( !_pakFamilies.TryGetValue( family, out var pakPath ) )
				continue;
			try
			{
				// Reuse the already-extracted main map RPak instead of decompressing hundreds of MBs a second time.
				RPakFile pak;
				int existingIdx;
				lock ( _pakLock )
					existingIdx = _pakIndexByPath.TryGetValue( pakPath, out var idx ) ? idx : -1;
				pak = existingIdx >= 0 ? Extract( existingIdx ).Pak : new RPakFile( _fileSystem, pakPath );

				foreach ( var asset in pak.Assets )
				{
					if ( asset.Type != Wrap )
						continue;
					var header = pak.Read( asset.Header, Math.Min( asset.HeaderSize, 40 ) );
					if ( header.Length < 36 )
						continue;
					var path = pak.ReadString( pak.ReadPointer( asset.Header, 0x00 ) );
					if ( string.IsNullOrEmpty( path ) )
						continue;
					var dataPtr = pak.ReadPointer( asset.Header, 0x08 );
					var cmpSize = (int)BinaryPrimitives.ReadUInt32LittleEndian( header[0x14..] );
					var dcmpSize = (int)BinaryPrimitives.ReadUInt32LittleEndian( header[0x18..] );
					var flags = BinaryPrimitives.ReadUInt16LittleEndian( header[0x22..] );
					// Small Oodle payloads (e.g. LmapHdr 0053) have cmpSize == dcmpSize + 2 because of the 2-byte Kraken header.
					var isCompressed = (flags & 1) != 0 && cmpSize > 0 && dcmpSize > 0;
					var readSize = isCompressed ? cmpSize : dcmpSize;
					if ( readSize <= 0 )
						continue;

					byte[] raw = null;
					if ( (flags & 0x10) != 0 && asset.StarpakOffset >= 0 )
					{
						var starpakPath = ResolveStarPakPath( pak.StarPaks, asset.StarpakIndex );
						if ( starpakPath is not null )
						{
							raw = new byte[readSize];
							if ( !ReadStarPakExact( starpakPath, asset.StarpakDataOffset, raw ) )
								raw = null;
						}
					}
					else if ( dataPtr.IsValid )
					{
						raw = pak.Read( dataPtr, readSize ).ToArray();
					}

					if ( raw is null )
						continue;

					byte[] output;
					if ( isCompressed && raw.Length >= 2 && (raw[0] == 0x8C || raw[0] == 0xCC) )
					{
						output = OodleDecompressor.Decompress( raw, dcmpSize );
					}
					else
					{
						output = (flags & 5) == 5 && raw.Length > 2 ? raw[2..] : raw;
					}
					wraps[path.Replace( '\\', '/' )] = output;
				}
			}
			catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
			{
				Log.Warning( $"Apex Legends: failed reading wraps from {pakPath}: {e.Message}" );
			}
		}
		return wraps;
	} );
	}

	private readonly record struct IndexEntry( RPakFile.Asset Asset, string ModelPath );

	private IndexEntry[][] BuildCoreIndex()
	{
		var timer = System.Diagnostics.Stopwatch.StartNew();
		var indexed = new IndexEntry[_paks.Count][];
		for ( var i = 0; i < _paks.Count; i++ )
		{
			try
			{
				var pak = new RPakFile( _fileSystem, _paks[i] );
				var list = new List<IndexEntry>();
				foreach ( var a in pak.Assets )
				{
					if ( a.Type == Matl || a.Type == Txtr || a.Type == Msnp || a.Type == Shds || a.Type == Shdr
						|| a.Type == Arig || a.Type == Aseq || a.Type == Asqd || a.Type == Efct )
						list.Add( new IndexEntry( a, null ) );
					else if ( a.Type == Mdl )
					{
						var name = pak.ReadString( pak.ReadPointer( a.Header, 0x08 ) );
						if ( !string.IsNullOrEmpty( name ) && !IsBlacklistedModelPath( name ) )
							list.Add( new IndexEntry( a, name ) );
					}
				}
				indexed[i] = list.ToArray();
			}
			catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
			{
				Log.Warning( $"{_paks[i]}: RPak was not indexed: {e.Message}" );
				indexed[i] = [];
			}
		}
		Log.Info( $"Apex Legends: indexed {_paks.Count} core RPaks in {timer.Elapsed.TotalSeconds:0.0}s" );
		WriteIndexCache( indexed );
		return indexed;
	}

	private const int CacheVersion = 6;
	private const string CachePath = "sbox-mounts/r5-rpak-index.bin";
	private const int MapCatalogCacheVersion = 1;
	private const string MapCatalogCachePath = "sbox-mounts/r5-map-models.bin";
	private const int MetadataCacheVersion = 3;
	private const string MetadataCachePath = "sbox-mounts/r5-metadata.bin";

	private void LoadOrBuildMapModelCatalog()
	{
		var mapPaks = new List<string>( MapNames.Count );
		foreach ( var mapName in MapNames )
		{
			if ( _pakFamilies.TryGetValue( mapName, out var mapPakPath ) )
				mapPaks.Add( mapPakPath );
		}
		if ( mapPaks.Count == 0 )
			return;

		if ( ReadMapModelCache( mapPaks ) )
			return;

		var timer = System.Diagnostics.Stopwatch.StartNew();
		var entries = new List<(string ModelPath, int PakSlot, ulong Guid)>( 8192 );
		var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

		for ( var i = 0; i < mapPaks.Count; i++ )
		{
			var pakPath = mapPaks[i];
			try
			{
				var pak = new RPakFile( _fileSystem, pakPath );
				foreach ( var a in pak.Assets )
				{
					if ( a.Type != Mdl )
						continue;
					var rawName = pak.ReadString( pak.ReadPointer( a.Header, 0x08 ) );
					if ( string.IsNullOrEmpty( rawName ) || IsBlacklistedModelPath( rawName ) )
						continue;
					var norm = NormalizeModelPath( rawName );
					if ( _modelGuidsByPath.ContainsKey( norm ) || !seen.Add( norm ) )
						continue;
					_mapModelCatalog[norm] = (pakPath, a.Guid);
					_mapModelPakByGuid.TryAdd( a.Guid, pakPath );
					entries.Add( (norm, i, a.Guid) );
				}
			}
			catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
			{
				Log.Trace( $"{pakPath}: map model catalog scan skipped: {e.Message}" );
			}
		}

		Log.Info( $"Apex Legends: cataloged {entries.Count:N0} map-specific models across {mapPaks.Count} map RPaks in {timer.Elapsed.TotalSeconds:0.0}s" );
		WriteMapModelCache( mapPaks, entries );
	}

	private bool ReadMapModelCache( List<string> mapPaks )
	{
		try
		{
			if ( FileSystem.Data is not { } data || !data.FileExists( MapCatalogCachePath ) )
				return false;
			using var reader = new BinaryReader( data.OpenRead( MapCatalogCachePath ) );
			if ( reader.ReadInt32() != MapCatalogCacheVersion || reader.ReadInt32() != mapPaks.Count )
				return false;
			for ( var i = 0; i < mapPaks.Count; i++ )
			{
				if ( (reader.ReadString(), reader.ReadInt64()) != Signature( mapPaks[i] ) )
					return false;
			}
			var count = reader.ReadInt32();
			for ( var i = 0; i < count; i++ )
			{
				var path = reader.ReadString();
				var pakSlot = reader.ReadInt32();
				var guid = reader.ReadUInt64();
				if ( (uint)pakSlot >= (uint)mapPaks.Count || IsBlacklistedModelPath( path ) || _modelGuidsByPath.ContainsKey( path ) )
					continue;
				var pakPath = mapPaks[pakSlot];
				_mapModelCatalog[path] = (pakPath, guid);
				_mapModelPakByGuid.TryAdd( guid, pakPath );
			}
			return true;
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException or EndOfStreamException )
		{
			_mapModelCatalog.Clear();
			_mapModelPakByGuid.Clear();
			return false;
		}
	}

	private void WriteMapModelCache( List<string> mapPaks, List<(string ModelPath, int PakSlot, ulong Guid)> entries )
	{
		try
		{
			if ( FileSystem.Data is not { } data )
				return;
			data.CreateDirectory( "sbox-mounts" );
			using var writer = new BinaryWriter( data.OpenWrite( MapCatalogCachePath ) );
			writer.Write( MapCatalogCacheVersion );
			writer.Write( mapPaks.Count );
			for ( var i = 0; i < mapPaks.Count; i++ )
			{
				var (name, len) = Signature( mapPaks[i] );
				writer.Write( name );
				writer.Write( len );
			}
			writer.Write( entries.Count );
			foreach ( var (path, pakSlot, guid) in entries )
			{
				writer.Write( path );
				writer.Write( pakSlot );
				writer.Write( guid );
			}
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException )
		{
			Log.Trace( $"Apex map model catalog cache was not written: {e.Message}" );
		}
	}

	private (string Path, long Length) Signature( string path ) => (Path.GetFileName( path ), _fileSystem.FileSize( path ));

	private bool ReadMetadataCache()
	{
		try
		{
			if ( FileSystem.Data is not { } data || !data.FileExists( MetadataCachePath ) )
				return false;
			if ( !_pakFamilies.TryGetValue( "common", out var commonPath ) )
				return false;
			_pakFamilies.TryGetValue( "common_mp", out var commonMpPath );

			using var reader = new BinaryReader( data.OpenRead( MetadataCachePath ) );
			if ( reader.ReadInt32() != MetadataCacheVersion )
				return false;
			if ( (reader.ReadString(), reader.ReadInt64()) != Signature( commonPath ) )
				return false;
			var mpSig = commonMpPath is not null ? Signature( commonMpPath ) : ("", 0L);
			if ( (reader.ReadString(), reader.ReadInt64()) != mpSig )
				return false;

			var weaponCount = reader.ReadInt32();
			for ( var i = 0; i < weaponCount; i++ )
			{
				var wName = reader.ReadString();
				var wd = new ApexWeaponData();
				var valCount = reader.ReadInt32();
				for ( var v = 0; v < valCount; v++ )
					wd.Values[reader.ReadString()] = reader.ReadString();
				var modCount = reader.ReadInt32();
				for ( var m = 0; m < modCount; m++ )
				{
					var mName = reader.ReadString();
					var md = new ApexWeaponData();
					var mvCount = reader.ReadInt32();
					for ( var mv = 0; mv < mvCount; mv++ )
						md.Values[reader.ReadString()] = reader.ReadString();
					wd.Mods[mName] = md;
				}
				var uiCount = reader.ReadInt32();
				for ( var u = 0; u < uiCount; u++ )
				{
					var slot = reader.ReadInt32();
					var uiName = reader.ReadString();
					var meshName = reader.ReadString();
					var argCount = reader.ReadInt32();
					var args = new Dictionary<string, string>( argCount, StringComparer.OrdinalIgnoreCase );
					for ( var a = 0; a < argCount; a++ )
						args[reader.ReadString()] = reader.ReadString();
					wd.UiEntries.Add( new( slot, uiName, meshName, args ) );
				}
				_weapons[wName] = wd;
			}
			return weaponCount > 0;
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException or EndOfStreamException )
		{
			_weapons.Clear();
			return false;
		}
	}

	private void WriteMetadataCache()
	{
		try
		{
			if ( FileSystem.Data is not { } data || !_pakFamilies.TryGetValue( "common", out var commonPath ) )
				return;
			_pakFamilies.TryGetValue( "common_mp", out var commonMpPath );
			data.CreateDirectory( "sbox-mounts" );

			using var writer = new BinaryWriter( data.OpenWrite( MetadataCachePath ) );
			writer.Write( MetadataCacheVersion );
			var cSig = Signature( commonPath );
			writer.Write( cSig.Path );
			writer.Write( cSig.Length );
			var (mpName, mpLen) = commonMpPath is not null ? Signature( commonMpPath ) : ("", 0L);
			writer.Write( mpName );
			writer.Write( mpLen );

			writer.Write( _weapons.Count );
			foreach ( var (wName, wd) in _weapons )
			{
				writer.Write( wName );
				writer.Write( wd.Values.Count );
				foreach ( var (k, v) in wd.Values ) { writer.Write( k ); writer.Write( v ?? "" ); }
				writer.Write( wd.Mods.Count );
				foreach ( var (mName, md) in wd.Mods )
				{
					writer.Write( mName );
					writer.Write( md.Values.Count );
					foreach ( var (mk, mv) in md.Values ) { writer.Write( mk ); writer.Write( mv ?? "" ); }
				}
				writer.Write( wd.UiEntries.Count );
				foreach ( var ui in wd.UiEntries )
				{
					writer.Write( ui.Slot );
					writer.Write( ui.Ui ?? "" );
					writer.Write( ui.Mesh ?? "" );
					writer.Write( ui.Args.Count );
					foreach ( var (ak, av) in ui.Args ) { writer.Write( ak ); writer.Write( av ?? "" ); }
				}
			}
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException )
		{
			Log.Trace( $"Apex metadata cache was not written: {e.Message}" );
		}
	}

	private IndexEntry[][] ReadIndexCache()
	{
		try
		{
			if ( FileSystem.Data is not { } data || !data.FileExists( CachePath ) )
				return null;
			using var reader = new BinaryReader( data.OpenRead( CachePath ) );
			if ( reader.ReadInt32() != CacheVersion || reader.ReadInt32() != _paks.Count )
				return null;
			var indexed = new IndexEntry[_paks.Count][];
			for ( var i = 0; i < _paks.Count; i++ )
			{
				if ( (reader.ReadString(), reader.ReadInt64()) != Signature( _paks[i] ) )
					return null;
				var count = reader.ReadInt32();
				indexed[i] = new IndexEntry[count];
				for ( var j = 0; j < count; j++ )
				{
					var asset = new RPakFile.Asset(
						reader.ReadUInt64(), reader.ReadUInt32(), reader.ReadInt32(),
						new RPakFile.PagePtr( reader.ReadInt32(), reader.ReadInt32() ),
						new RPakFile.PagePtr( reader.ReadInt32(), reader.ReadInt32() ),
						reader.ReadInt64(), reader.ReadInt32(), reader.ReadInt64() );
					var modelPath = asset.Type == Mdl ? reader.ReadString() : null;
					indexed[i][j] = new IndexEntry( asset, modelPath );
				}
			}
			return indexed;
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException or EndOfStreamException )
		{
			return null;
		}
	}

	private void WriteIndexCache( IndexEntry[][] indexed )
	{
		try
		{
			if ( FileSystem.Data is not { } data )
				return;
			data.CreateDirectory( "sbox-mounts" );
			using var writer = new BinaryWriter( data.OpenWrite( CachePath ) );
			writer.Write( CacheVersion );
			writer.Write( _paks.Count );
			for ( var i = 0; i < _paks.Count; i++ )
			{
				var (name, length) = Signature( _paks[i] );
				writer.Write( name );
				writer.Write( length );
				writer.Write( indexed[i].Length );
				foreach ( var entry in indexed[i] )
				{
					var a = entry.Asset;
					writer.Write( a.Guid );
					writer.Write( a.Type );
					writer.Write( a.Version );
					writer.Write( a.Header.Index );
					writer.Write( a.Header.Offset );
					writer.Write( a.Cpu.Index );
					writer.Write( a.Cpu.Offset );
					writer.Write( a.StarpakOffset );
					writer.Write( a.HeaderSize );
					writer.Write( a.OptStarpakOffset );
					if ( a.Type == Mdl )
						writer.Write( entry.ModelPath ?? "" );
				}
			}
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException )
		{
			Log.Trace( $"Apex RPak index cache was not written: {e.Message}" );
		}
	}

	internal sealed class ModelRecord
	{
		public string Name;
		public byte[] StudioHdr;
		public byte[] StaticStreamingData;
		public int StreamingDataSize;
		public Vector3 BBoxMin;
		public Vector3 BBoxMax;
		public long StarpakOffset;
		public long OptStarpakOffset;
		public int PakIndex;
		public bool HasPhysics;
		public ulong[] AnimRigGuids = [];
		public ulong[] AnimSeqGuids = [];
	}

	internal sealed class AnimRigRecord
	{
		public string Name;
		public byte[] StudioHdr;
		public ulong[] AnimSeqGuids = [];
	}

	internal sealed class AnimSeqRecord
	{
		public string Name;
		public int Version;
		public byte[] Data;
		public byte[] DataExtraPerm;
		public int DataExtraSize;
		public long StarpakOffset;
		public int PakIndex;
	}

	internal struct UvChannelData
	{
		public Vector4 RotScale;
		public Vector2 Translate;
		public bool IsWorldProjected;
		public bool IsScrolling;
		public bool IsNonIdentity;

		public static UvChannelData Identity => new() { RotScale = new Vector4( 1, 0, 0, 1 ) };
	}

	internal sealed class MaterialRecord
	{
		public int Version;
		public int HeaderSize;
		public string Name;
		public ulong SnapshotGuid;
		public ulong ShaderSetGuid;
		public ulong[] TextureGuids;
		public uint GlueFlags;
		public uint Blend0;
		public ushort RasterizerFlags;
		public bool HasInlineDxState;
		public bool HasCBuf;
		public Vector3 AlbedoTint = Vector3.One;
		public float Opacity = 1f;
		public Vector3 EmissiveTint = Vector3.Zero;
		public bool UseAlphaModulateEmissive;
		public float AlphaRef = 0.45f;
		public Vector3 AlphaEdgeFade;
		public Vector2 AlphaDistanceFade;
		public Vector3 EmissiveEdgeFade;
		public float AlphaDissolveSoftness;
		public Vector3 Layer2Tint = Vector3.One;
		public float BlendTightness = 0.5f;
		public uint UberFeatureFlags;
		public float ZUpMinAngleCos = 1f;
		public float ZUpMaxAngleCos = 1f;
		public float ZUpVertexAlpha;
		public float DepthFadeScale;
		public Vector3 PerfSpecColor0 = new( 0.038f );
		public float PerfGloss0 = 0.35f;
		public Vector3 PerfSpecColor1 = new( 0.038f );
		public float PerfGloss1 = 0.35f;
		public Vector2 DistortionStrength;
		public Vector2 Distortion2Strength;
		public float ScatterDistanceScale;
		public bool UseAlphaModulateSpecular;
		public Vector4 ScatterAmountAndRatio;
		public float TransmittanceIntensityScale;
		public float TransmittanceAmount;
		public Vector3 Layer2EmissiveTint;
		public Vector2 AnisoCosSinTheta;
		public float AnisoStretchAmount;
		public float FogScale = 1f;
		public Vector3 IridescentViewFacingColor;
		public float IridescentViewFacingFalloff = 1f;
		public float EmissiveExposureMode;
		public UvChannelData[] UvChannels = [UvChannelData.Identity, UvChannelData.Identity, UvChannelData.Identity, UvChannelData.Identity, UvChannelData.Identity];
	}

	internal readonly record struct SnapshotRecord( uint Blend0, ushort DepthStencil, ushort Rasterizer, ulong ShaderSetGuid );

	internal sealed class TextureRecord
	{
		public int Version;
		public byte[] Header;
		public string Name;
		public byte[] PermanentMips;
	}

	private sealed class PakData
	{
		public RPakFile Pak;
		public int PakIndex;
		public string PakPath;
		public PakCategory Category;
		public long LastAccessTick;
		public string[] StarPaks = [];
		public string[] OptStarPaks = [];
		public Dictionary<ulong, RPakFile.Asset> AssetsByGuid = [];
		public ConcurrentDictionary<ulong, MaterialRecord> Materials = new();
		public ConcurrentDictionary<ulong, SnapshotRecord?> Snapshots = new();
		public ConcurrentDictionary<ulong, string> ShaderSetNames = new();
		public ConcurrentDictionary<ulong, TextureRecord> Textures = new();
		public ConcurrentDictionary<ulong, ModelRecord> Models = new();
		public ConcurrentDictionary<ulong, AnimRigRecord> AnimRigs = new();
		public ConcurrentDictionary<ulong, AnimSeqRecord> AnimSeqs = new();
		public ConcurrentDictionary<ulong, byte[]> AnimSeqData = new();
		private Lazy<Dictionary<int, int[]>> _sliceStarts;

		public void InitSliceIndex()
		{
			_sliceStarts = new Lazy<Dictionary<int, int[]>>( () =>
			{
				var map = new Dictionary<int, List<int>>();
				foreach ( var a in Pak.Assets )
				{
					if ( a.Type == Asqd || a.Type == Aseq )
					{
						var ptr = Pak.ReadPointer( a.Header, 0x00 );
						if ( ptr.IsValid )
						{
							if ( !map.TryGetValue( ptr.Index, out var list ) )
								map[ptr.Index] = list = [];
							list.Add( ptr.Offset );
						}
					}
				}
				var result = new Dictionary<int, int[]>( map.Count );
				foreach ( var (page, list) in map )
				{
					list.Sort();
					result[page] = list.ToArray();
				}
				return result;
			} );
		}

		public int SliceExtent( RPakFile.PagePtr ptr, int maxSize )
		{
			var pageSize = Pak.PageSize( ptr.Index );
			var end = pageSize;
			if ( _sliceStarts.Value.TryGetValue( ptr.Index, out var arr ) )
			{
				var idx = Array.BinarySearch( arr, ptr.Offset );
				if ( idx >= 0 )
				{
					while ( idx + 1 < arr.Length && arr[idx + 1] == ptr.Offset ) idx++;
					if ( idx + 1 < arr.Length )
						end = arr[idx + 1];
				}
			}
			return Math.Clamp( end - ptr.Offset, 0, maxSize );
		}

		public MaterialRecord GetMaterial( ulong guid ) => Materials.GetOrAdd( guid, g =>
			AssetsByGuid.TryGetValue( g, out var a ) && a.Type == Matl ? ReadMaterialRecord( Pak, a ) : null );

		public SnapshotRecord? GetSnapshot( ulong guid ) => Snapshots.GetOrAdd( guid, g =>
		{
			if ( !AssetsByGuid.TryGetValue( g, out var a ) || a.Type != Msnp || a.HeaderSize < 56 )
				return null;
			var h = Pak.Read( a.Header, Math.Min( a.HeaderSize, 64 ) );
			return new SnapshotRecord(
				BinaryPrimitives.ReadUInt32LittleEndian( h ),
				BinaryPrimitives.ReadUInt16LittleEndian( h[0x24..] ),
				BinaryPrimitives.ReadUInt16LittleEndian( h[0x26..] ),
				BinaryPrimitives.ReadUInt64LittleEndian( h[0x30..] ) );
		} );

		public string GetShaderSetName( ulong guid ) => ShaderSetNames.GetOrAdd( guid, g =>
			AssetsByGuid.TryGetValue( g, out var a ) && a.Type == Shds
				? Pak.ReadString( Pak.ReadPointer( a.Header, a.Version == 15 ? 0 : 8 ) ) ?? "" : null );

		public TextureRecord GetTexture( ulong guid ) => Textures.GetOrAdd( guid, g =>
		{
			if ( !AssetsByGuid.TryGetValue( g, out var a ) || a.Type != Txtr || a.HeaderSize < 56 )
				return null;
			var header = Pak.Read( a.Header, 56 ).ToArray();
			var namePtrOffset = a.Version <= 8 ? 8 : 0;
			var name = Pak.ReadString( Pak.ReadPointer( a.Header, namePtrOffset ) ) ?? "";
			var permBytes = ComputePermanentMipBytes( a.Version, header );
			byte[] mips = [];
			if ( permBytes > 0 && a.Cpu.IsValid )
			{
				var avail = Pak.PageSize( a.Cpu.Index ) - a.Cpu.Offset;
				if ( avail >= permBytes )
					mips = Pak.Read( a.Cpu, permBytes ).ToArray();
			}
			return new TextureRecord
			{
				Version = a.Version,
				Header = header,
				Name = name,
				PermanentMips = mips,
			};
		} );

		public ModelRecord GetModel( ulong guid ) => Models.GetOrAdd( guid, g =>
			AssetsByGuid.TryGetValue( g, out var a ) && a.Type == Mdl ? ReadModelRecord( Pak, a, PakIndex ) : null );

		public AnimRigRecord GetAnimRig( ulong guid ) => AnimRigs.GetOrAdd( guid, g =>
			AssetsByGuid.TryGetValue( g, out var a ) && a.Type == Arig ? ReadAnimRigRecord( Pak, a ) : null );

		public AnimSeqRecord GetAnimSeq( ulong guid ) => AnimSeqs.GetOrAdd( guid, g =>
			AssetsByGuid.TryGetValue( g, out var a ) && a.Type == Aseq ? ReadAnimSeqRecord( Pak, a, PakIndex, SliceExtent ) : null );

		public byte[] GetAnimSeqData( ulong guid ) => AnimSeqData.GetOrAdd( guid, g =>
		{
			if ( !AssetsByGuid.TryGetValue( g, out var a ) || a.Type != Asqd )
				return null;
			var ptr = Pak.ReadPointer( a.Header, 0x00 );
			if ( !ptr.IsValid ) return null;
			var len = SliceExtent( ptr, 0x100000 );
			return len > 0 ? Pak.Read( ptr, len ).ToArray() : null;
		} );
	}

	private PakData Extract( int index )
	{
		var data = _extracted.GetOrAdd( index, i => new Lazy<PakData>( () => LoadPak( i ) ) ).Value;
		data.LastAccessTick = NowMs;
		return data;
	}

	private PakData LoadPak( int index )
	{
		var pakPath = _paks[index];
		var pak = new RPakFile( _fileSystem, pakPath );
		var byGuid = new Dictionary<ulong, RPakFile.Asset>( pak.Assets.Length );
		foreach ( var asset in pak.Assets )
			byGuid[asset.Guid] = asset;

		var data = new PakData
		{
			Pak = pak,
			PakIndex = index,
			PakPath = pakPath,
			Category = ClassifyPak( pakPath ),
			LastAccessTick = NowMs,
			StarPaks = pak.StarPaks,
			OptStarPaks = pak.OptStarPaks,
			AssetsByGuid = byGuid,
		};
		data.InitSliceIndex();
		EnforceMemoryBudget( index );
		return data;
	}

	private static MaterialRecord ReadMaterialRecord( RPakFile pak, RPakFile.Asset asset )
	{
		if ( asset.HeaderSize < 192 )
			return null;
		var h = pak.Read( asset.Header, asset.HeaderSize );

		// v23_1 (192B) and v23_2 (200B) move DX state into msnp; v15..v22 (240B/256B) inline it at 0x90.
		var isSnapshotVersion = asset.Version >= 23 && asset.HeaderSize <= 208;
		var rec = new MaterialRecord
		{
			Version = asset.Version,
			HeaderSize = asset.HeaderSize,
			Name = pak.ReadString( pak.ReadPointer( asset.Header, isSnapshotVersion ? 0x18 : 0x10 ) ) ?? "",
			SnapshotGuid = isSnapshotVersion ? BinaryPrimitives.ReadUInt64LittleEndian( h[0x08..] ) : 0,
			ShaderSetGuid = BinaryPrimitives.ReadUInt64LittleEndian( h[0x58..] ),
			GlueFlags = isSnapshotVersion
				? BinaryPrimitives.ReadUInt32LittleEndian( h[0x84..] )
				: BinaryPrimitives.ReadUInt32LittleEndian( h[0x88..] ),
		};

		if ( !isSnapshotVersion && asset.HeaderSize >= 0xC0 )
		{
			rec.HasInlineDxState = true;
			rec.Blend0 = BinaryPrimitives.ReadUInt32LittleEndian( h[0x90..] );
			rec.RasterizerFlags = BinaryPrimitives.ReadUInt16LittleEndian( h[0xB6..] );
		}

		// Parse CBufUberStatic from asset.Cpu ({ PagePtr ptr, uint len, uint ver }) for real Apex tints/emissives/opacity/blend.
		if ( asset.Cpu.IsValid && pak.PageSize( asset.Cpu.Index ) - asset.Cpu.Offset >= 16 )
		{
			var cpuHdr = pak.Read( asset.Cpu, 16 );
			var cpuPtr = pak.ReadPointer( asset.Cpu, 0 );
			var cpuLen = (int)BinaryPrimitives.ReadUInt32LittleEndian( cpuHdr[8..] );
			if ( cpuPtr.IsValid && cpuLen is 224 or 512 or 544 or 576 or 592 or 608
				&& pak.PageSize( cpuPtr.Index ) - cpuPtr.Offset >= cpuLen )
			{
				var cbuf = pak.Read( cpuPtr, cpuLen );
				static float Param( ReadOnlySpan<byte> buf, int index, float def = 0f )
				{
					var ofs = index * 4;
					if ( ofs < 0 || ofs + 4 > buf.Length ) return def;
					var f = BinaryPrimitives.ReadSingleLittleEndian( buf[ofs..] );
					return float.IsFinite( f ) && MathF.Abs( f ) <= 1e6f ? f : def;
				}
				var layered = cpuLen >= 512;
				var op = layered ? 36 : 27;
				var tintIdx = layered ? 89 : 24;
				rec.HasCBuf = true;
				rec.AlbedoTint = new Vector3(
					Math.Clamp( Param( cbuf, tintIdx, 1f ), 0f, 4f ),
					Math.Clamp( Param( cbuf, tintIdx + 1, 1f ), 0f, 4f ),
					Math.Clamp( Param( cbuf, tintIdx + 2, 1f ), 0f, 4f ) );
				rec.Opacity = Math.Clamp( Param( cbuf, op, 1f ), 0f, 1f );
				rec.AlphaRef = Math.Clamp( Param( cbuf, op + 11, 0.45f ), 0.01f, 0.99f );
				rec.AlphaEdgeFade = new Vector3( Param( cbuf, op + 2 ), Param( cbuf, op + 3 ), Param( cbuf, op + 4 ) );
				rec.AlphaDistanceFade = new Vector2( Param( cbuf, op + 9 ), Param( cbuf, op + 10 ) );
				if ( layered )
				{
					rec.EmissiveEdgeFade = new Vector3( Param( cbuf, 42 ), Param( cbuf, 43 ), Param( cbuf, 44 ) );
					rec.AlphaDissolveSoftness = Math.Clamp( Param( cbuf, 140 ), 0f, 0.999f );
				}
				rec.EmissiveTint = layered
					? new Vector3( MathF.Max( 0f, Param( cbuf, 93 ) ), MathF.Max( 0f, Param( cbuf, 94 ) ), MathF.Max( 0f, Param( cbuf, 95 ) ) )
					: new Vector3( MathF.Max( 0f, Param( cbuf, 40 ) ), MathF.Max( 0f, Param( cbuf, 41 ) ), MathF.Max( 0f, Param( cbuf, 42 ) ) );
				rec.UseAlphaModulateEmissive = layered && Param( cbuf, 41 ) != 0f;
				rec.BlendTightness = layered ? Math.Clamp( Param( cbuf, 35, 0.5f ), 0f, 32f ) : Math.Clamp( Param( cbuf, 23, 0.5f ), 0f, 32f );
				rec.Layer2Tint = layered
					? new Vector3(
						Math.Clamp( Param( cbuf, 101, 1f ), 0f, 4f ),
						Math.Clamp( Param( cbuf, 102, 1f ), 0f, 4f ),
						Math.Clamp( Param( cbuf, 103, 1f ), 0f, 4f ) )
					: rec.AlbedoTint;
				if ( layered )
				{
					rec.ZUpMinAngleCos = Math.Clamp( Param( cbuf, 86, 1f ), -1f, 1f );
					rec.ZUpMaxAngleCos = Math.Clamp( Param( cbuf, 87, 1f ), -1f, 1f );
					rec.ZUpVertexAlpha = Math.Clamp( Param( cbuf, 88, 0f ), 0f, 2f );
					rec.DepthFadeScale = Math.Clamp( Param( cbuf, 92, 0f ), 0f, 10f );
					rec.UberFeatureFlags = cbuf.Length >= 388 ? BinaryPrimitives.ReadUInt32LittleEndian( cbuf[384..] ) : 0u;
					rec.PerfSpecColor0 = new Vector3(
						Math.Clamp( Param( cbuf, 97, 0.038f ), 0f, 1f ),
						Math.Clamp( Param( cbuf, 98, 0.038f ), 0f, 1f ),
						Math.Clamp( Param( cbuf, 99, 0.038f ), 0f, 1f ) );
					rec.PerfGloss0 = Math.Clamp( Param( cbuf, 100, 0.35f ), 0.02f, 0.98f );
					rec.PerfSpecColor1 = new Vector3(
						Math.Clamp( Param( cbuf, 108, 0.038f ), 0f, 1f ),
						Math.Clamp( Param( cbuf, 109, 0.038f ), 0f, 1f ),
						Math.Clamp( Param( cbuf, 110, 0.038f ), 0f, 1f ) );
					rec.PerfGloss1 = Math.Clamp( Param( cbuf, 104, 0.35f ), 0.02f, 0.98f );
					rec.DistortionStrength = new Vector2(
						Math.Clamp( Param( cbuf, 30 ), -2f, 2f ),
						Math.Clamp( Param( cbuf, 31 ), -2f, 2f ) );
					rec.Distortion2Strength = new Vector2(
						Math.Clamp( Param( cbuf, 32 ), -2f, 2f ),
						Math.Clamp( Param( cbuf, 33 ), -2f, 2f ) );
					rec.ScatterDistanceScale = Math.Clamp( Param( cbuf, 34 ), 0f, 16f );
					rec.UseAlphaModulateSpecular = Param( cbuf, 37 ) != 0f;
					rec.ScatterAmountAndRatio = new Vector4(
						Math.Clamp( Param( cbuf, 76 ), 0f, 4f ),
						Math.Clamp( Param( cbuf, 77 ), 0f, 4f ),
						Math.Clamp( Param( cbuf, 78 ), 0f, 4f ),
						Math.Clamp( Param( cbuf, 79 ), 0f, 4f ) );
					rec.TransmittanceIntensityScale = Math.Clamp( Param( cbuf, 80 ), 0f, 16f );
					rec.TransmittanceAmount = Math.Clamp( Param( cbuf, 84 ), 0f, 4f );
					rec.Layer2EmissiveTint = new Vector3(
						MathF.Max( 0f, Param( cbuf, 105 ) ),
						MathF.Max( 0f, Param( cbuf, 106 ) ),
						MathF.Max( 0f, Param( cbuf, 107 ) ) );
					rec.AnisoCosSinTheta = new Vector2(
						Math.Clamp( Param( cbuf, 112 ), -1f, 1f ),
						Math.Clamp( Param( cbuf, 113 ), -1f, 1f ) );
					rec.AnisoStretchAmount = Math.Clamp( Param( cbuf, 116 ), 0f, 4f );
					rec.FogScale = Math.Clamp( Param( cbuf, 131, 1f ), 0f, 4f );
					rec.IridescentViewFacingColor = new Vector3(
						Math.Clamp( Param( cbuf, 141 ), 0f, 4f ),
						Math.Clamp( Param( cbuf, 142 ), 0f, 4f ),
						Math.Clamp( Param( cbuf, 143 ), 0f, 4f ) );
					rec.IridescentViewFacingFalloff = Math.Clamp( Param( cbuf, 144, 1f ), 0.05f, 32f );

					for ( var ch = 0; ch < 5; ch++ )
						rec.UvChannels[ch] = DecodeUvChannel( cbuf, ch * 6 );
				}
				else
				{
					rec.PerfSpecColor0 = new Vector3(
						Math.Clamp( Param( cbuf, 53, 0.038f ), 0f, 1f ),
						Math.Clamp( Param( cbuf, 54, 0.038f ), 0f, 1f ),
						Math.Clamp( Param( cbuf, 55, 0.038f ), 0f, 1f ) );
					rec.PerfGloss0 = Math.Clamp( Param( cbuf, 52, 0.35f ), 0.02f, 0.98f );
				}
				rec.EmissiveExposureMode = Param( cbuf, 146, 0f );
			}
		}

		var handles = pak.ReadPointer( asset.Header, 0x60 );
		var streaming = pak.ReadPointer( asset.Header, 0x68 );
		var count = handles.IsValid && streaming.IsValid && handles.Index == streaming.Index
			? (streaming.Offset - handles.Offset) / 8 : 0;
		if ( count is > 0 and <= 64 )
		{
			var bytes = pak.Read( handles, count * 8 );
			rec.TextureGuids = new ulong[count];
			for ( var i = 0; i < count; i++ )
				rec.TextureGuids[i] = BinaryPrimitives.ReadUInt64LittleEndian( bytes[(i * 8)..] );
		}
		else
		{
			rec.TextureGuids = [];
		}

		return rec;
	}

	private static UvChannelData DecodeUvChannel( ReadOnlySpan<byte> cbuf, int baseIdx )
	{
		static float P( ReadOnlySpan<byte> buf, int idx )
		{
			var ofs = idx * 4;
			if ( ofs < 0 || ofs + 4 > buf.Length ) return 0f;
			var f = BinaryPrimitives.ReadSingleLittleEndian( buf[ofs..] );
			return float.IsFinite( f ) && MathF.Abs( f ) <= 1e6f ? f : 0f;
		}

		var f0 = P( cbuf, baseIdx );
		var f1 = P( cbuf, baseIdx + 1 );
		var f2 = P( cbuf, baseIdx + 2 );
		var f3 = P( cbuf, baseIdx + 3 );
		var f4 = P( cbuf, baseIdx + 4 );
		var f5 = P( cbuf, baseIdx + 5 );

		// Season 18-24+ rotated/scrolling UV blocks store [angle_rad, scaleX, half2_pivot, scaleY, scrollX, scrollY]
		// (e.g. Kunai [0, 1, 0, 1, 0.05, 0], Water [0, 0.002, 0, 0.002, 0, 5], Algae [0, 0.001, 0, 0.001, 10, -10]).
		// Note: A 2x2 matrix with m00==0 && m10==0 is rank-1 singular (causes 1D stripes), so it is ALWAYS angle-scale!
		var abs1 = MathF.Abs( f1 );
		var abs3 = MathF.Abs( f3 );
		var zeroCol0 = MathF.Abs( f0 ) < 0.001f && MathF.Abs( f2 ) < 0.001f;
		var looksAngleScale = (zeroCol0 || (MathF.Abs( f0 ) <= 6.35f && MathF.Abs( f2 ) < 0.001f && (MathF.Abs( f4 ) > 1e-5f || MathF.Abs( f5 ) > 1e-5f)))
			&& abs1 >= 0.0001f && abs1 <= 512f
			&& abs3 >= 0.0001f && abs3 <= 512f;
		if ( looksAngleScale )
		{
			var (sn, cs) = MathF.SinCos( f0 );
			var b0 = f1 * cs;
			var b1 = -f1 * sn;
			var b2 = f3 * sn;
			var b3 = f3 * cs;
			var rx = b0 * f4 + b1 * f5;
			var ry = b2 * f4 + b3 * f5;
			var isWorldProj = abs1 <= 0.03125f && abs3 <= 0.03125f;
			var scrolling = MathF.Abs( rx ) > 1e-5f || MathF.Abs( ry ) > 1e-5f;
			var nonId = isWorldProj || scrolling || MathF.Abs( b0 - 1f ) > 1e-3f || MathF.Abs( b1 ) > 1e-3f || MathF.Abs( b2 ) > 1e-3f || MathF.Abs( b3 - 1f ) > 1e-3f;
			return new UvChannelData
			{
				RotScale = new Vector4( b0, b1, b2, b3 ),
				Translate = new Vector2( rx, ry ),
				IsWorldProjected = isWorldProj,
				IsScrolling = scrolling,
				IsNonIdentity = nonId,
			};
		}

		// Standard 2x2 matrix [m00, m01, m10, m11, tx, ty] (reject rank-1 singular matrices so textures never stripe)
		var det = MathF.Abs( f0 * f3 - f1 * f2 );
		var s0 = MathF.Sqrt( f0 * f0 + f1 * f1 );
		var s1 = MathF.Sqrt( f2 * f2 + f3 * f3 );
		if ( det > 1e-10f && s0 >= 0.0001f && s0 <= 0.03125f && s1 >= 0.0001f && s1 <= 0.03125f )
		{
			// World-projected UV matrix (inverse tile size in Hammer units, e.g. 1/256 = 0.00390625).
			return new UvChannelData
			{
				RotScale = new Vector4( f0, f1, f2, f3 ),
				Translate = new Vector2( f4, f5 ),
				IsWorldProjected = true,
				IsScrolling = false,
				IsNonIdentity = true,
			};
		}

		if ( det > 1e-10f && s0 >= 0.03125f && s0 <= 512f && s1 >= 0.03125f && s1 <= 512f )
		{
			var hasTrans = MathF.Abs( f4 ) > 1e-5f || MathF.Abs( f5 ) > 1e-5f;
			var nonId = hasTrans || MathF.Abs( f0 - 1f ) > 1e-3f || MathF.Abs( f1 ) > 1e-3f || MathF.Abs( f2 ) > 1e-3f || MathF.Abs( f3 - 1f ) > 1e-3f;
			return new UvChannelData
			{
				RotScale = new Vector4( f0, f1, f2, f3 ),
				Translate = new Vector2( f4, f5 ),
				IsWorldProjected = false,
				IsScrolling = false,
				IsNonIdentity = nonId,
			};
		}

		return UvChannelData.Identity;
	}

	private static ModelRecord ReadModelRecord( RPakFile pak, RPakFile.Asset asset, int pakIndex )
	{
		if ( asset.HeaderSize < 72 )
			return null;
		var h = pak.Read( asset.Header, asset.HeaderSize );
		var dataPtr = pak.ReadPointer( asset.Header, 0x00 );
		var name = pak.ReadString( pak.ReadPointer( asset.Header, 0x08 ) );
		if ( !dataPtr.IsValid || string.IsNullOrEmpty( name ) )
			return null;

		// ModelAssetCPU_v16_t: { PagePtr physics (8B), int dataSizePhys (4B), int dataSizeModel (4B) }
		var studioSize = 0;
		var physSize = 0;
		if ( asset.Cpu.IsValid && pak.PageSize( asset.Cpu.Index ) - asset.Cpu.Offset >= 16 )
		{
			var cpu = pak.Read( asset.Cpu, 16 );
			physSize = BinaryPrimitives.ReadInt32LittleEndian( cpu[8..] );
			studioSize = BinaryPrimitives.ReadInt32LittleEndian( cpu[12..] );
		}

		var avail = pak.PageSize( dataPtr.Index ) - dataPtr.Offset;
		if ( studioSize <= 0 || studioSize > avail )
			studioSize = Math.Min( avail, 0x200000 );
		if ( studioSize < 0xE0 )
			return null;

		var streamingDataSize = (int)BinaryPrimitives.ReadUInt32LittleEndian( h[0x2C..] );
		byte[] staticStreaming = null;
		if ( asset.StarpakOffset < 0 && streamingDataSize > 0 )
		{
			var staticPtr = pak.ReadPointer( asset.Header, 0x18 );
			if ( staticPtr.IsValid && pak.PageSize( staticPtr.Index ) - staticPtr.Offset >= streamingDataSize )
				staticStreaming = pak.Read( staticPtr, streamingDataSize ).ToArray();
		}

		ulong[] rigGuids = [];
		var numRigs = BinaryPrimitives.ReadUInt32LittleEndian( h[0x28..] );
		if ( numRigs > 0 && numRigs <= 128 )
		{
			var rigsPtr = pak.ReadPointer( asset.Header, 0x20 );
			if ( rigsPtr.IsValid && pak.PageSize( rigsPtr.Index ) - rigsPtr.Offset >= (int)numRigs * 8 )
			{
				var bytes = pak.Read( rigsPtr, (int)numRigs * 8 );
				rigGuids = new ulong[numRigs];
				for ( var i = 0; i < rigGuids.Length; i++ )
					rigGuids[i] = BinaryPrimitives.ReadUInt64LittleEndian( bytes[(i * 8)..] );
			}
		}

		ulong[] seqGuids = [];
		if ( asset.HeaderSize >= 0x58 )
		{
			var numSeqs = BinaryPrimitives.ReadUInt16LittleEndian( h[0x4A..] );
			if ( numSeqs > 0 && numSeqs <= 4096 )
			{
				var seqsPtr = pak.ReadPointer( asset.Header, 0x50 );
				if ( seqsPtr.IsValid && pak.PageSize( seqsPtr.Index ) - seqsPtr.Offset >= numSeqs * 8 )
				{
					var bytes = pak.Read( seqsPtr, numSeqs * 8 );
					seqGuids = new ulong[numSeqs];
					for ( var i = 0; i < seqGuids.Length; i++ )
						seqGuids[i] = BinaryPrimitives.ReadUInt64LittleEndian( bytes[(i * 8)..] );
				}
			}
		}

		return new ModelRecord
		{
			Name = name,
			StudioHdr = pak.Read( dataPtr, studioSize ).ToArray(),
			StaticStreamingData = staticStreaming,
			StreamingDataSize = streamingDataSize,
			BBoxMin = new Vector3(
				BinaryPrimitives.ReadSingleLittleEndian( h[0x30..] ),
				BinaryPrimitives.ReadSingleLittleEndian( h[0x34..] ),
				BinaryPrimitives.ReadSingleLittleEndian( h[0x38..] ) ),
			BBoxMax = new Vector3(
				BinaryPrimitives.ReadSingleLittleEndian( h[0x3C..] ),
				BinaryPrimitives.ReadSingleLittleEndian( h[0x40..] ),
				BinaryPrimitives.ReadSingleLittleEndian( h[0x44..] ) ),
			StarpakOffset = asset.StarpakOffset,
			OptStarpakOffset = asset.OptStarpakOffset,
			PakIndex = pakIndex,
			HasPhysics = physSize > 0,
			AnimRigGuids = rigGuids,
			AnimSeqGuids = seqGuids,
		};
	}

	private static AnimRigRecord ReadAnimRigRecord( RPakFile pak, RPakFile.Asset asset )
	{
		if ( asset.HeaderSize < 0x20 )
			return null;
		var h = pak.Read( asset.Header, asset.HeaderSize );
		var dataPtr = pak.ReadPointer( asset.Header, 0x00 );
		var name = pak.ReadString( pak.ReadPointer( asset.Header, 0x08 ) ) ?? "";
		if ( !dataPtr.IsValid )
			return null;

		var avail = pak.PageSize( dataPtr.Index ) - dataPtr.Offset;
		if ( avail < 0xE0 )
			return null;

		// Compute exact studiohdr size for arig v5/v7 (linearbone + per-bone data).
		var probe = pak.Read( dataPtr, Math.Min( avail, 0x100 ) );
		var boneCount = BinaryPrimitives.ReadUInt16LittleEndian( probe[0x74..] );
		var lbRaw = BinaryPrimitives.ReadUInt16LittleEndian( probe[0xDA..] );
		var lbOfs = (lbRaw & 0xFFFE) << (4 * (lbRaw & 1));
		var estSize = lbOfs > 0 ? lbOfs + 32 + boneCount * 140 : 0x10000;
		var readLen = Math.Clamp( estSize, 0x100, Math.Min( avail, 0x100000 ) );

		var numSeqs = BinaryPrimitives.ReadUInt16LittleEndian( h[0x12..] );
		ulong[] seqGuids = [];
		if ( numSeqs > 0 && numSeqs <= 8192 )
		{
			var seqPtr = pak.ReadPointer( asset.Header, 0x18 );
			if ( seqPtr.IsValid && pak.PageSize( seqPtr.Index ) - seqPtr.Offset >= numSeqs * 8 )
			{
				var bytes = pak.Read( seqPtr, numSeqs * 8 );
				seqGuids = new ulong[numSeqs];
				for ( var i = 0; i < seqGuids.Length; i++ )
					seqGuids[i] = BinaryPrimitives.ReadUInt64LittleEndian( bytes[(i * 8)..] );
			}
		}

		return new AnimRigRecord
		{
			Name = name,
			StudioHdr = pak.Read( dataPtr, readLen ).ToArray(),
			AnimSeqGuids = seqGuids,
		};
	}

	private static AnimSeqRecord ReadAnimSeqRecord( RPakFile pak, RPakFile.Asset asset, int pakIndex, Func<RPakFile.PagePtr, int, int> sliceExtent )
	{
		if ( asset.HeaderSize < 0x38 )
			return null;
		var h = pak.Read( asset.Header, asset.HeaderSize );
		var dataPtr = pak.ReadPointer( asset.Header, 0x00 );
		var name = pak.ReadString( pak.ReadPointer( asset.Header, 0x08 ) ) ?? "";
		if ( !dataPtr.IsValid )
			return null;

		var len = sliceExtent( dataPtr, 0x40000 );
		if ( len < 0x64 )
			return null;

		var extraSize = (int)BinaryPrimitives.ReadUInt32LittleEndian( h[0x1C..] );
		byte[] extraPerm = null;
		if ( extraSize > 0 && asset.StarpakOffset < 0 && asset.HeaderSize >= 0x40 )
		{
			var extraPtr = pak.ReadPointer( asset.Header, 0x38 );
			if ( extraPtr.IsValid && pak.PageSize( extraPtr.Index ) - extraPtr.Offset >= extraSize )
				extraPerm = pak.Read( extraPtr, extraSize ).ToArray();
		}

		return new AnimSeqRecord
		{
			Name = name,
			Version = asset.Version,
			Data = pak.Read( dataPtr, len ).ToArray(),
			DataExtraPerm = extraPerm,
			DataExtraSize = extraSize,
			StarpakOffset = asset.StarpakOffset,
			PakIndex = pakIndex,
		};
	}

	public AnimRigRecord GetAnimRig( ulong guid ) =>
		_assets.TryGetValue( guid, out var entry ) && entry.Asset.Type == Arig
			? Extract( entry.Pak ).GetAnimRig( guid ) : null;

	public AnimSeqRecord GetAnimSeq( ulong guid ) =>
		_assets.TryGetValue( guid, out var entry ) && entry.Asset.Type == Aseq
			? Extract( entry.Pak ).GetAnimSeq( guid ) : null;

	public byte[] GetAnimSeqData( ulong guid ) =>
		_assets.TryGetValue( guid, out var entry ) && entry.Asset.Type == Asqd
			? Extract( entry.Pak ).GetAnimSeqData( guid ) : null;

	public byte[] ReadAnimSeqExtra( AnimSeqRecord seq )
	{
		if ( seq.DataExtraPerm is not null )
			return seq.DataExtraPerm;
		if ( seq.DataExtraSize <= 0 || seq.StarpakOffset < 0 )
			return null;

		var pak = Extract( seq.PakIndex );
		var spIdx = (int)(seq.StarpakOffset & 0xFFF);
		var dataOfs = seq.StarpakOffset & ~0xFFFL;
		var spPath = ResolveStarPakPath( pak.StarPaks, spIdx );
		if ( spPath is null )
			return null;

		var buf = new byte[seq.DataExtraSize];
		return ReadStarPakExact( spPath, dataOfs, buf ) ? buf : null;
	}

	public bool TryGetModelGuid( string modelPath, out ulong guid )
	{
		var norm = NormalizeModelPath( modelPath );
		if ( IsBlacklistedModelPath( norm ) )
		{
			guid = 0;
			return false;
		}
		if ( _modelGuidsByPath.TryGetValue( norm, out guid ) )
			return true;
		if ( _mapModelCatalog.TryGetValue( norm, out var mapEntry ) )
		{
			guid = mapEntry.Guid;
			return true;
		}
		// Direct RTech GUID hash lookup handles models loaded from map paks or referenced by BSPs.
		guid = RPakFile.Guid( norm );
		if ( _assets.TryGetValue( guid, out var entry ) && entry.Asset.Type == Mdl )
			return true;
		guid = 0;
		return false;
	}

	public ModelRecord GetModelRecord( ulong guid )
	{
		if ( _assets.TryGetValue( guid, out var entry ) && entry.Asset.Type == Mdl )
		{
			var record = Extract( entry.Pak ).GetModel( guid );
			if ( record is null || IsBlacklistedModelPath( record.Name ) )
				return null;
			return record;
		}
		// On-demand spawnlist load for map-specific props (auto-evicted by EnforceMemoryBudget / TrimIdlePaks).
		if ( _mapModelPakByGuid.TryGetValue( guid, out var mapPakPath ) )
		{
			var pakIdx = AddPakPath( mapPakPath );
			var record = Extract( pakIdx ).GetModel( guid );
			if ( record is null || IsBlacklistedModelPath( record.Name ) )
				return null;
			return record;
		}
		return null;
	}

	/// <summary>Reads a model's streaming VG buffer from its StarPak (or inline static buffer).</summary>
	public byte[] ReadModelStreamingData( ModelRecord model )
	{
		if ( model.StaticStreamingData is not null )
			return model.StaticStreamingData;
		if ( model.StreamingDataSize <= 0 || model.StarpakOffset < 0 )
			return null;

		var pak = Extract( model.PakIndex );
		var starpakIndex = (int)(model.StarpakOffset & 0xFFF);
		var dataOffset = model.StarpakOffset & ~0xFFFL;
		var starpakPath = ResolveStarPakPath( pak.StarPaks, starpakIndex );
		if ( starpakPath is null )
			return null;

		var buffer = new byte[model.StreamingDataSize];
		return ReadStarPakExact( starpakPath, dataOffset, buffer ) ? buffer : null;
	}

	internal static string NormalizeModelPath( string path )
	{
		path = (path ?? "").Replace( '\\', '/' ).TrimStart( '/' );
		if ( path.EndsWith( ".vmdl", StringComparison.OrdinalIgnoreCase ) )
			path = path[..^5];
		return path;
	}

	internal static string NormalizeMaterialName( string name )
	{
		name = (name ?? "").Replace( '\\', '/' ).TrimStart( '/' );
		if ( name.StartsWith( "materials/", StringComparison.OrdinalIgnoreCase ) )
			name = name[10..];
		else if ( name.StartsWith( "material/", StringComparison.OrdinalIgnoreCase ) )
			name = name[9..];
		if ( name.EndsWith( ".vmt", StringComparison.OrdinalIgnoreCase ) )
			name = name[..^4];
		else if ( name.EndsWith( ".rpak", StringComparison.OrdinalIgnoreCase ) )
			name = name[..^5];
		return name;
	}

	public bool TryFindMaterial( string name, out ulong guid )
	{
		var norm = NormalizeMaterialName( name );
		foreach ( var suffix in MaterialSuffixes )
		{
			guid = RPakFile.Guid( $"material/{norm}{suffix}.rpak" );
			if ( _assets.TryGetValue( guid, out var entry ) && entry.Asset.Type == Matl )
				return true;
		}
		var raw = (name ?? "").Replace( '\\', '/' ).TrimStart( '/' );
		if ( (_activeMapMatGuidsByName.TryGetValue( raw, out guid ) || _activeMapMatGuidsByName.TryGetValue( norm, out guid ))
			&& _assets.TryGetValue( guid, out var byName ) && byName.Asset.Type == Matl )
			return true;
		guid = 0;
		return false;
	}

	private readonly ConcurrentDictionary<string, Texture> _effectTextures = new( StringComparer.OrdinalIgnoreCase );

	public sealed class ApexEffectLayer
	{
		public string Name;
		public Texture SpriteTexture;
		public Texture ColorRampTexture;
		public bool IsAdditive;
		public bool IsPremultiplied;
		public Vector3 Tint = Vector3.One;
		public Color ColorMin = Color.White;
		public Color ColorMax = Color.White;
		public bool HasOperatorColor;
		public float Opacity = 1f;
		public int MaxParticles = 16;
		public float EstimatedRadius = 16f;
		public float RadiusMin;
		public float RadiusMax;
		public float LifetimeMin;
		public float LifetimeMax;
		public Vector3 VelocityMin;
		public Vector3 VelocityMax;
		public bool HasOperatorVelocity;
		public float LightRadius;
		public bool IsSmoke;
		public bool IsFire;
		public bool IsSpark;
		public bool IsLight;
	}

	private readonly ConcurrentDictionary<string, ApexEffectLayer[]> _effectDefs = new( StringComparer.OrdinalIgnoreCase );
	private readonly ConcurrentDictionary<string, ApexVfxParser.ApexVfxNode> _vfxTrees = new( StringComparer.OrdinalIgnoreCase );
	private readonly ConcurrentDictionary<string, Model> _vfxModels = new( StringComparer.OrdinalIgnoreCase );

	public Model LoadEffectModel( string modelPath )
	{
		if ( string.IsNullOrWhiteSpace( modelPath ) )
			return null;
		var norm = NormalizeModelPath( modelPath );
		if ( IsBlacklistedModelPath( norm ) )
			return null;
		return _vfxModels.GetOrAdd( norm, p =>
		{
			if ( !TryGetModelGuid( p, out var guid ) || GetModelRecord( guid ) is not { } record )
				return null;
			return ApexModelBuilder.Build( this, record, $"respawn/r5/fx_models/{p}.vmdl", fastMapProp: false );
		} );
	}

	public ApexVfxParser.ApexVfxNode LoadEffectTree( string effectName )
	{
		if ( string.IsNullOrWhiteSpace( effectName ) )
			return null;
		return _vfxTrees.GetOrAdd( effectName, name =>
		{
			var guid = EffectGuid( name );
			if ( !_assets.TryGetValue( guid, out var entry ) || entry.Asset.Type != Efct )
				return null;

			var visited = new HashSet<ulong>();
			return ApexVfxParser.ParseNode(
				this,
				Extract( entry.Pak ).Pak,
				entry.Asset,
				guid,
				g => _assets.TryGetValue( g, out var e ) && e.Asset.Type == Efct ? (e.Pak, e.Asset) : null,
				pi => Extract( pi ).Pak,
				ResolveCompiledParticleMaterial,
				visited,
				depth: 0 );
		} );
	}

	private ApexVfxParser.ParticleMaterialInfo ResolveCompiledParticleMaterial( ulong matGuid )
	{
		if ( matGuid == 0 || !_assets.TryGetValue( matGuid, out var matEntry ) || matEntry.Asset.Type != Matl )
			return null;
		var pakData = Extract( matEntry.Pak );
		var rec = pakData.GetMaterial( matGuid );
		if ( rec?.TextureGuids is not { Length: > 0 } )
			return null;

		uint blend0 = 0;
		var shaderSetGuid = rec.ShaderSetGuid;
		if ( rec.SnapshotGuid != 0 && ResolveSnapshot( rec.SnapshotGuid, matEntry.Pak ) is { } snap )
		{
			blend0 = snap.Blend0;
			if ( shaderSetGuid == 0 )
				shaderSetGuid = snap.ShaderSetGuid;
		}
		else if ( rec.HasInlineDxState )
		{
			blend0 = rec.Blend0;
		}

		var shaderProfile = ResolveShaderProfile( shaderSetGuid, matEntry.Pak );
		var pak = pakData.Pak;
		var asset = matEntry.Asset;
		var overbright = 1f;
		var isRefract = shaderProfile?.IsRefract == true;
		var additiveBlendWeight = 0f;
		var depthFeatherScale = 0f;
		var alphaErosion = 0f;
		var alphaTestRef = 0f;
		var fogColorFactor = 0f;
		var refractScale = 1f;
		var refractTint = Vector3.One;
		var hasRefractTint = false;
		var uv1 = UvChannelData.Identity;
		var uv2 = UvChannelData.Identity;

		// Resolve CBuf descriptor: v15..v22 store it in asset.Cpu, while v23 spritecards store it at matlHdr+0xB8!
		var cpuDesc = asset.Cpu;
		if ( !cpuDesc.IsValid && asset.Version >= 23 && asset.HeaderSize >= 0xC0 )
			cpuDesc = pak.ReadPointer( asset.Header, 0xB8 );

		if ( cpuDesc.IsValid && pak.PageSize( cpuDesc.Index ) - cpuDesc.Offset >= 16 )
		{
			var cpuHdr = pak.Read( cpuDesc, 16 );
			var cpuPtr = pak.ReadPointer( cpuDesc, 0 );
			var cpuLen = (int)BinaryPrimitives.ReadUInt32LittleEndian( cpuHdr[8..] );
			static float PF( ReadOnlySpan<byte> b, int byteOfs, float def = 0f )
			{
				if ( byteOfs < 0 || byteOfs + 4 > b.Length ) return def;
				var f = BinaryPrimitives.ReadSingleLittleEndian( b[byteOfs..] );
				return float.IsFinite( f ) && MathF.Abs( f ) <= 1e6f ? f : def;
			}

			if ( cpuLen == 192 && shaderProfile?.IsSpriteCard != true )
				isRefract = true;

			if ( isRefract && cpuPtr.IsValid && cpuLen >= 64 && pak.PageSize( cpuPtr.Index ) - cpuPtr.Offset >= cpuLen )
			{
				// Exact DXIL CBufRefractStatic (192 bytes: 32400682AC72953E / 1755C59F755C137C)
				var cbuf = pak.Read( cpuPtr, cpuLen );
				uv1 = DecodeUvChannel( cbuf, 0 );
				uv2 = DecodeUvChannel( cbuf, 6 );
				refractTint = new Vector3(
					Math.Clamp( PF( cbuf, 48, 1f ), 0f, 4f ),
					Math.Clamp( PF( cbuf, 52, 1f ), 0f, 4f ),
					Math.Clamp( PF( cbuf, 56, 1f ), 0f, 4f ) );
				hasRefractTint = (refractTint.x + refractTint.y + refractTint.z) > 0.01f;
				refractScale = Math.Clamp( MathF.Abs( PF( cbuf, 60, 0.25f ) ) * 8f, 0.5f, 6f );
			}
			else if ( !isRefract && cpuPtr.IsValid && cpuLen >= 44 && cpuLen < 512 && cpuLen != 192 && pak.PageSize( cpuPtr.Index ) - cpuPtr.Offset >= cpuLen )
			{
				// Exact DXIL CBufSpriteCard (all sizes >= 44B: 80/128/144/240B across 988 FX shaders)
				var cbuf = pak.Read( cpuPtr, cpuLen );
				fogColorFactor = Math.Clamp( PF( cbuf, 28, 0f ), 0f, 1f );
				var feather = PF( cbuf, 32, 0f );
				if ( feather > 1e-5f && feather <= 4f && shaderProfile?.ReadsDepthBuffer != false )
					depthFeatherScale = feather;
				var ob = PF( cbuf, 36, 1f );
				if ( ob >= 0.05f && ob <= 64f )
					overbright = ob;
				var abw = PF( cbuf, 40, 0f );
				if ( abw >= 0f && abw <= 1f )
					additiveBlendWeight = abw;
				if ( cpuLen >= 84 )
				{
					var aRef = PF( cbuf, 80, 0f );
					if ( aRef > 0.001f && aRef < 0.99f )
						alphaTestRef = aRef;
				}
				if ( cpuLen >= 120 )
					uv1 = DecodeUvChannel( cbuf, 24 );
				if ( cpuLen >= 144 )
					uv2 = DecodeUvChannel( cbuf, 30 );
			}
		}

		// Read optional distance & edge fades from CBufSpriteCard
		var alphaEdgeFade = new Vector4( 0f, 1f, 1f, 0f );
		var alphaDistFade = new Vector4( 0f, 1f, 0f, refractScale );
		if ( !isRefract && cpuDesc.IsValid && pak.PageSize( cpuDesc.Index ) - cpuDesc.Offset >= 16 )
		{
			var cpuHdr = pak.Read( cpuDesc, 16 );
			var cpuPtr = pak.ReadPointer( cpuDesc, 0 );
			var cpuLen = (int)BinaryPrimitives.ReadUInt32LittleEndian( cpuHdr[8..] );
			if ( cpuPtr.IsValid && cpuLen >= 64 && cpuLen < 512 && cpuLen != 192 && pak.PageSize( cpuPtr.Index ) - cpuPtr.Offset >= cpuLen )
			{
				var cbuf = pak.Read( cpuPtr, cpuLen );
				static float PF2( ReadOnlySpan<byte> b, int o ) => o + 4 <= b.Length && float.IsFinite( BinaryPrimitives.ReadSingleLittleEndian( b[o..] ) ) ? BinaryPrimitives.ReadSingleLittleEndian( b[o..] ) : 0f;
				var dScale = PF2( cbuf, 56 );
				var dBias = PF2( cbuf, 60 );
				if ( MathF.Abs( dScale ) > 1e-6f && MathF.Abs( dScale ) < 1f && MathF.Abs( dBias ) < 100f )
					alphaDistFade = new Vector4( dScale, dBias, 1f, refractScale );
				var eExp = PF2( cbuf, 64 );
				var eIn = PF2( cbuf, 68 );
				var eOut = PF2( cbuf, 72 );
				if ( eExp > 0.01f && eExp < 64f && (MathF.Abs( eIn - 1f ) > 0.01f || MathF.Abs( eOut - 1f ) > 0.01f) )
					alphaEdgeFade = new Vector4( eExp, Math.Clamp( eIn, 0f, 4f ), Math.Clamp( eOut, 0f, 4f ), 1f );
			}
		}

		Texture sprite = null;
		Texture ramp = null;
		Texture albedoMultiply = null;
		Texture refractNormal = null;
		var blackBorder = false;
		int spriteCols = 1, spriteRows = 1, spriteFrames = 1;
		var hasReflected = shaderProfile is { RawTextureNames.Count: > 0 };

		for ( var ti = 0; ti < rec.TextureGuids.Length; ti++ )
		{
			var tg = rec.TextureGuids[ti];
			if ( tg == 0 || !_assets.TryGetValue( tg, out var txEntry ) || txEntry.Asset.Type != Txtr )
				continue;
			var txRec = Extract( txEntry.Pak ).GetTexture( tg );
			if ( txRec is null || TextureLayout.Read( txRec.Version, txRec.Header ) is not { } layout )
				continue;
			var loaded = LoadTexture( tg );
			if ( loaded is null )
				continue;

			if ( hasReflected && shaderProfile.RawTextureNames.TryGetValue( ti, out var rawName ) )
			{
				if ( rawName == "colorRampTexture" )
				{
					ramp ??= loaded;
					continue;
				}
				if ( rawName == "albedoMultiplyTexture" )
				{
					albedoMultiply ??= loaded;
					continue;
				}
				if ( rawName is "normalTexture" or "normal2Texture" )
				{
					refractNormal ??= loaded;
					continue;
				}
				if ( rawName == "opacityMultiplyTexture" && isRefract )
				{
					sprite ??= loaded;
					continue;
				}
				if ( rawName != "albedoTexture" && rawName != "opacityMultiplyTexture" )
					continue;
			}
			else if ( !layout.IsAtlasArray && layout.Height <= 32 && layout.Width >= layout.Height * 8 )
			{
				ramp ??= loaded;
				continue;
			}
			else if ( isRefract && TextureRoleType( txRec ) == 12 )
			{
				refractNormal ??= loaded;
				continue;
			}

			var (cols, rows) = layout.AtlasGrid();
			if ( sprite is null )
			{
				// Avoid synchronous GPU Texture.GetPixels() readback stalls (36ms+ Vulkan sync per sprite!):
				// use DXIL reflected slot + format alpha presence directly!
				var formatHasAlpha = layout.SourceFormat is 2 or 3 or 4 or 5 or 12 or 13 or 31 or 32;
				var isTinyDummy = !layout.IsAtlasArray && layout.Width <= 8 && layout.Height <= 8;
				if ( isRefract )
				{
					sprite = loaded;
					spriteCols = cols;
					spriteRows = rows;
					spriteFrames = layout.IsAtlasArray ? layout.ArraySize : 1;
				}
				else if ( !isTinyDummy )
				{
					sprite = loaded;
					spriteCols = cols;
					spriteRows = rows;
					spriteFrames = layout.IsAtlasArray ? layout.ArraySize : 1;
					blackBorder = !formatHasAlpha;
				}
			}
		}

		var dstBlend = ((blend0 >> 7) & 31) + 1;
		var matName = rec.Name ?? "";
		var nameIsAdditive = matName.EndsWith( "_add", StringComparison.OrdinalIgnoreCase )
			|| matName.Contains( "_add_", StringComparison.OrdinalIgnoreCase )
			|| matName.Contains( "additive", StringComparison.OrdinalIgnoreCase )
			|| matName.Contains( "afterburner", StringComparison.OrdinalIgnoreCase );
		// MaterialGlueFlags bit 0x04 marks additive spritecards (afterburner_white_db5, glow_pointlight_ob_noz,
		// glow_soft_linear_noz, flash_core_card_add, sniper_trail_add), and high-overbright plasma/glow cards
		// (afterburner_center_db1_ob6 ob=6.0) are also additive; translucent R8 smoke (smoke_puff_01, ob=1.0)
		// clears bit 0x04 and stays translucent with AlphaFromLuma rather than being forced additive!
		var glueIsAdditive = (rec.GlueFlags & 4u) != 0;
		var highOverbrightAdditive = overbright >= 2.0f && additiveBlendWeight <= 0.001f;
		var fallbackBlackAdditive = rec.GlueFlags == 0 && blackBorder;
		var isAdditive = !isRefract && (glueIsAdditive || highOverbrightAdditive || nameIsAdditive || fallbackBlackAdditive || ((blend0 & 2) != 0 && dstBlend == 2));
		// When CBufSpriteCard specifies an explicit hybrid c_additiveBlendWeight in (0, 1], use unified premult+additive!
		if ( additiveBlendWeight > 0.001f && !isRefract )
			isAdditive = false;

		var tint = hasRefractTint
			? refractTint
			: ((rec.AlbedoTint.x + rec.AlbedoTint.y + rec.AlbedoTint.z) > 0.01f ? rec.AlbedoTint : Vector3.One);
		if ( !hasRefractTint && (rec.EmissiveTint.x + rec.EmissiveTint.y + rec.EmissiveTint.z) > 0.05f )
			tint = rec.EmissiveTint;
		var opacity = rec.HasCBuf ? Math.Clamp( rec.Opacity, 0f, 1f ) : 1f;
		if ( rec.HasCBuf && rec.AlphaDissolveSoftness > 0.001f )
			alphaErosion = rec.AlphaDissolveSoftness;

		// Additive sprites with an alpha mask (!blackBorder) or a 1D color ramp LUT MUST multiply by texAlpha
		// so transparent quad corners don't render as solid squares (only pure black-border un-ramped sprites skip it).
		var multiplyAlpha = !blackBorder || ramp is not null;

		return new ApexVfxParser.ParticleMaterialInfo
		{
			Sprite = sprite,
			Ramp = ramp,
			AlbedoMultiply = albedoMultiply,
			RefractNormal = refractNormal,
			Additive = isAdditive,
			Refract = isRefract,
			AlphaFromLuma = blackBorder && !isRefract,
			MultiplyAlpha = multiplyAlpha,
			Overbright = overbright,
			Tint = tint,
			Opacity = opacity,
			SpriteCols = spriteCols,
			SpriteRows = spriteRows,
			SpriteFrames = spriteFrames,
			AdditiveBlendWeight = additiveBlendWeight,
			DepthFeatherScale = depthFeatherScale,
			AlphaErosion = alphaErosion,
			AlphaTestRef = alphaTestRef,
			Uv1RotScale = uv1.IsNonIdentity ? uv1.RotScale : new Vector4( 1f, 0f, 0f, 1f ),
			Uv1Translate = new Vector4( uv1.Translate.x, uv1.Translate.y, uv1.IsScrolling ? 1f : 0f, fogColorFactor ),
			Uv2RotScale = uv2.IsNonIdentity ? uv2.RotScale : new Vector4( 1f, 0f, 0f, 1f ),
			Uv2Translate = new Vector4( uv2.Translate.x, uv2.Translate.y, uv2.IsScrolling ? 1f : 0f, 0f ),
			AlphaEdgeFade = alphaEdgeFade,
			AlphaDistFade = alphaDistFade,
		};
	}

	private static ulong EffectGuid( string name )
	{
		var clean = name.Trim().Replace( '\\', '/' ).TrimStart( '/' );
		if ( clean.StartsWith( "effect/", StringComparison.OrdinalIgnoreCase ) )
			clean = clean[7..];
		if ( clean.EndsWith( ".pcf", StringComparison.OrdinalIgnoreCase ) )
			clean = clean[..^4];
		else if ( clean.EndsWith( ".rpak", StringComparison.OrdinalIgnoreCase ) )
			clean = clean[..^5];
		return RPakFile.Guid( $"effect/{clean}.rpak" );
	}

	public bool HasEffect( string name ) => _assets.TryGetValue( EffectGuid( name ), out var entry ) && entry.Asset.Type == Efct;

	/// <summary>
	/// Decodes an Apex Legends <c>efct</c> v38 particle system and all of its child emitters from RPak headers
	/// (<c>Header+0</c> child GUIDs, <c>Header+8</c> material GUIDs, <c>Cpu+40</c> maxParticles, <c>Cpu+80/92</c> bounds).
	/// </summary>
	public ApexEffectLayer[] LoadEffectDefinition( string effectName )
	{
		if ( string.IsNullOrEmpty( effectName ) )
			return [];
		return _effectDefs.GetOrAdd( effectName, name =>
		{
			var efctGuid = EffectGuid( name );
			if ( !_assets.TryGetValue( efctGuid, out var entry ) || entry.Asset.Type != Efct )
				return [];

			var layers = new List<ApexEffectLayer>();
			var visited = new HashSet<ulong>();
			CollectEffectLayers( efctGuid, entry.Pak, entry.Asset, layers, visited, depth: 0 );
			return layers.ToArray();
		} );
	}

	private static bool IsSolidDummySprite( Texture tex, out bool blackBorder, int atlasCols = 1, int atlasRows = 1 )
	{
		blackBorder = false;
		if ( tex is null || tex.Width <= 0 || tex.Height <= 0 )
			return true;
		try
		{
			var px = tex.GetPixels();
			if ( px is null || px.Length == 0 )
				return true;
			var w = tex.Width;
			var h = tex.Height;
			// Inspect cell 0 when the texture is a packed flipbook atlas so unused trailing cells never skew detection.
			var cw = Math.Max( 1, w / Math.Max( 1, atlasCols ) );
			var ch = Math.Max( 1, h / Math.Max( 1, atlasRows ) );
			var c00 = px[0];
			var c10 = px[cw - 1];
			var c01 = px[(ch - 1) * w];
			var c11 = px[(ch - 1) * w + (cw - 1)];
			static bool Black( Color32 c ) => c.a >= 64 && c.r < 12 && c.g < 12 && c.b < 12;
			blackBorder = Black( c00 ) && Black( c01 ) && Black( c10 ) && Black( c11 );
			static bool IsOpaqueBright( Color32 c ) => c.a > 220 && (c.r > 200 || c.g > 200 || c.b > 200);
			// Solid white / opaque-corner square placeholder (e.g. P_env_TD2_nose_fireball_idle 128x128 all-255).
			if ( IsOpaqueBright( c00 ) && IsOpaqueBright( c10 ) && IsOpaqueBright( c01 ) && IsOpaqueBright( c11 ) )
				return true;
			// Sample an 8x8 interior grid across cell 0 so hollow ring/hoop sprites (black center + black corners) aren't false-rejected.
			var maxDiff = 0;
			for ( var gy = 0; gy < 8; gy++ )
			{
				var py = (gy * ch) / 8 + ch / 16;
				if ( py >= ch ) py = ch - 1;
				var row = py * w;
				for ( var gx = 0; gx < 8; gx++ )
				{
					var pxX = (gx * cw) / 8 + cw / 16;
					if ( pxX >= cw ) pxX = cw - 1;
					var s = px[row + pxX];
					var d = Math.Abs( s.r - c00.r ) + Math.Abs( s.g - c00.g ) + Math.Abs( s.b - c00.b ) + Math.Abs( s.a - c00.a );
					if ( d > maxDiff ) maxDiff = d;
				}
			}
			if ( maxDiff < 6 && c00.a > 200 )
				return true;
			return false;
		}
		catch
		{
			return false;
		}
	}

	private void CollectEffectLayers( ulong guid, int pakIndex, RPakFile.Asset efct, List<ApexEffectLayer> layers, HashSet<ulong> visited, int depth )
	{
		if ( depth > 8 || layers.Count >= 64 || !visited.Add( guid ) || efct.HeaderSize < 24 )
			return;

		var pak = Extract( pakIndex ).Pak;
		var hdr = pak.Read( efct.Header, 24 );
		var childCnt = BinaryPrimitives.ReadUInt32LittleEndian( hdr[16..] );
		var matCnt = BinaryPrimitives.ReadUInt32LittleEndian( hdr[20..] );

		var sysName = "";
		var maxParticles = 16;
		var estRadius = 16f;
		float opRadiusMin = 0f, opRadiusMax = 0f;
		float opLifeMin = 0f, opLifeMax = 0f;
		float opLightRadius = 0f;
		var opHasColor = false;
		var opColorMin = Color.White;
		var opColorMax = Color.White;
		var opHasVel = false;
		var opVelMin = Vector3.Zero;
		var opVelMax = Vector3.Zero;

		var cpuAvail = efct.Cpu.IsValid ? pak.PageSize( efct.Cpu.Index ) - efct.Cpu.Offset : 0;
		if ( cpuAvail >= 104 )
		{
			sysName = pak.ReadString( pak.ReadPointer( efct.Cpu, 0 ) ) ?? "";
			var cpu = pak.Read( efct.Cpu, Math.Min( cpuAvail, 400 ) );
			maxParticles = Math.Clamp( (int)BinaryPrimitives.ReadUInt32LittleEndian( cpu[40..] ), 1, 200 );
			var bMin = new Vector3(
				BinaryPrimitives.ReadSingleLittleEndian( cpu[80..] ),
				BinaryPrimitives.ReadSingleLittleEndian( cpu[84..] ),
				BinaryPrimitives.ReadSingleLittleEndian( cpu[88..] ) );
			var bMax = new Vector3(
				BinaryPrimitives.ReadSingleLittleEndian( cpu[92..] ),
				BinaryPrimitives.ReadSingleLittleEndian( cpu[96..] ),
				BinaryPrimitives.ReadSingleLittleEndian( cpu[100..] ) );
			if ( float.IsFinite( bMin.x ) && float.IsFinite( bMax.x ) )
			{
				var ext = (bMax - bMin).Length * 0.25f;
				if ( ext > 1f && ext < 512f )
					estRadius = ext;
			}

			// Parse real EFCT v5/v38 operator streams (Cpu+304, 6 stages x 16B: { PagePtr list, uint32 count })
			// Standard R5 effect GUID hashing: prefix with "effect/", append ".pcf", normalize slashes.
			if ( cpu.Length >= 400 )
			{
				for ( var stage = 0; stage < 6; stage++ )
				{
					var stageOfs = 304 + stage * 16;
					var opCount = BinaryPrimitives.ReadUInt32LittleEndian( cpu[(stageOfs + 8)..] );
					if ( opCount == 0 || opCount > 128 ) continue;
					var listPtr = pak.ReadPointer( efct.Cpu, stageOfs );
					if ( !listPtr.IsValid || pak.PageSize( listPtr.Index ) - listPtr.Offset < (int)opCount * 8 ) continue;

					for ( var oi = 0; oi < (int)opCount; oi++ )
					{
						var opPtr = pak.ReadPointer( listPtr, oi * 8 );
						if ( !opPtr.IsValid ) continue;
						var opAvail = pak.PageSize( opPtr.Index ) - opPtr.Offset;
						if ( opAvail < 16 ) continue;
						var opHdr = pak.Read( opPtr, Math.Min( opAvail, 16 ) );
						var opType = BinaryPrimitives.ReadUInt16LittleEndian( opHdr );
						var opSize = BinaryPrimitives.ReadUInt16LittleEndian( opHdr[2..] );
						var opStart = BinaryPrimitives.ReadUInt16LittleEndian( opHdr[8..] );
						if ( opStart == 0 ) opStart = 96;
						if ( opSize == 0 || opStart + opSize > opAvail ) continue;
						var pbuf = pak.Read( opPtr, opStart + opSize )[opStart..];

						static float RF( ReadOnlySpan<byte> b, int o ) => o + 4 <= b.Length ? BinaryPrimitives.ReadSingleLittleEndian( b[o..] ) : 0f;

						switch ( opType )
						{
							case 91 when opSize >= 8: // Radius Random
							{
								var r0 = RF( pbuf, 0 );
								var r1 = RF( pbuf, 4 );
								if ( float.IsFinite( r0 ) && float.IsFinite( r1 ) && r0 >= 0.05f && r1 >= 0.05f && r1 <= 2048f )
								{
									opRadiusMin = MathF.Min( r0, r1 );
									opRadiusMax = MathF.Max( r0, r1 );
								}
								break;
							}
							case 46 when opSize >= 8: // Lifetime Random
							{
								var l0 = RF( pbuf, 0 );
								var l1 = RF( pbuf, 4 );
								if ( float.IsFinite( l0 ) && float.IsFinite( l1 ) && l0 > 0.02f && l1 > 0.02f && l1 <= 30f )
								{
									opLifeMin = MathF.Min( l0, l1 );
									opLifeMax = MathF.Max( l0, l1 );
								}
								break;
							}
							case 13 when opSize >= 32: // Color Random (two float4 linear/srgb colors or byte RGBA)
							case 12 when opSize >= 32: // Color Lit Per Particle
							{
								var c0r = RF( pbuf, 0 ); var c0g = RF( pbuf, 4 ); var c0b = RF( pbuf, 8 );
								var c1r = RF( pbuf, 16 ); var c1g = RF( pbuf, 20 ); var c1b = RF( pbuf, 24 );
								if ( float.IsFinite( c0r ) && float.IsFinite( c1r ) && c0r is >= 0f and <= 10f && c1r is >= 0f and <= 10f
									&& (c0r + c0g + c0b + c1r + c1g + c1b) > 0.05f )
								{
									opHasColor = true;
									opColorMin = new Color( Math.Clamp( c0r, 0f, 2f ), Math.Clamp( c0g, 0f, 2f ), Math.Clamp( c0b, 0f, 2f ), 1f );
									opColorMax = new Color( Math.Clamp( c1r, 0f, 2f ), Math.Clamp( c1g, 0f, 2f ), Math.Clamp( c1b, 0f, 2f ), 1f );
								}
								break;
							}
							case 177 when opSize >= 24: // Velocity Random
							{
								var vx0 = RF( pbuf, 0 ); var vy0 = RF( pbuf, 4 ); var vz0 = RF( pbuf, 8 );
								var vx1 = RF( pbuf, 12 ); var vy1 = RF( pbuf, 16 ); var vz1 = RF( pbuf, 20 );
								if ( float.IsFinite( vx0 + vz1 ) && MathF.Abs( vx0 ) <= 4000f && MathF.Abs( vz1 ) <= 4000f )
								{
									opHasVel = true;
									opVelMin = new Vector3( vx0, vy0, vz0 );
									opVelMax = new Vector3( vx1, vy1, vz1 );
								}
								break;
							}
							case 126 when opSize >= 12: // Render light source
							{
								var lr = RF( pbuf, 8 );
								if ( float.IsFinite( lr ) && lr > 4f && lr < 4096f )
									opLightRadius = lr;
								break;
							}
						}
					}
				}
			}
		}

		// Extract real material(s) from Header+8 (matl GUID list).
		if ( matCnt > 0 && matCnt <= 16 )
		{
			var matPtr = pak.ReadPointer( efct.Header, 8 );
			if ( matPtr.IsValid && pak.PageSize( matPtr.Index ) - matPtr.Offset >= (int)matCnt * 8 )
			{
				var matBytes = pak.Read( matPtr, (int)matCnt * 8 );
				for ( var i = 0; i < matCnt; i++ )
				{
					var mg = BinaryPrimitives.ReadUInt64LittleEndian( matBytes[(i * 8)..] );
					if ( mg == 0 || !_assets.TryGetValue( mg, out var matEntry ) || matEntry.Asset.Type != Matl )
						continue;
					var rec = Extract( matEntry.Pak ).GetMaterial( mg );
					if ( rec?.TextureGuids is not { Length: > 0 } )
						continue;

					Texture sprite = null;
					bool blackBorder = false;
					Texture ramp = null;
					for ( var ti = 0; ti < rec.TextureGuids.Length; ti++ )
					{
						var tg = rec.TextureGuids[ti];
						if ( tg == 0 || !_assets.TryGetValue( tg, out var txEntry ) || txEntry.Asset.Type != Txtr )
							continue;
						var txRec = Extract( txEntry.Pak ).GetTexture( tg );
						if ( txRec is null || TextureLayout.Read( txRec.Version, txRec.Header ) is not { } layout )
							continue;
						var loaded = LoadTexture( tg );
						if ( loaded is null )
							continue;
						if ( !layout.IsAtlasArray && layout.Height <= 32 && layout.Width >= layout.Height * 8 )
						{
							ramp ??= loaded;
							continue;
						}
						if ( sprite is null && (layout.IsAtlasArray || layout.Width > 8 || layout.Height > 8) )
						{
							sprite = loaded;
							blackBorder = layout.SourceFormat is not (2 or 3 or 4 or 5 or 12 or 13 or 31 or 32);
						}
					}

					var lower = sysName.ToLowerInvariant();
					var isSmoke = lower.Contains( "smk" ) || lower.Contains( "smoke" ) || lower.Contains( "mist" ) || lower.Contains( "steam" ) || lower.Contains( "fog" ) || lower.Contains( "dust" ) || lower.Contains( "cloud" );
					var isFire = lower.Contains( "fire" ) || lower.Contains( "flame" ) || lower.Contains( "burn" ) || lower.Contains( "flash" ) || lower.Contains( "core" ) || lower.Contains( "exp" ) || lower.Contains( "thermite" );
					var isSpark = lower.Contains( "spark" ) || lower.Contains( "ember" ) || lower.Contains( "trail" ) || lower.Contains( "arc" ) || lower.Contains( "elec" ) || lower.Contains( "confetti" );
					var isLight = lower.Contains( "light" ) || lower.Contains( "glow" ) || lower.Contains( "flare" ) || lower.Contains( "spot" ) || lower.Contains( "runway" );

					// If every texture in this EFCT material is a solid-white placeholder (e.g. P_env_TD2_nose_fireball_idle),
					// leave SpriteTexture null so ApexParticleEmitter uses its rich procedural flame/smoke/glow sprite instead of a solid square!
					if ( sprite is null && !isFire && !isSmoke && !isSpark && !isLight )
						continue;

					uint blend0 = 0;
					if ( rec.SnapshotGuid != 0 && ResolveSnapshot( rec.SnapshotGuid, matEntry.Pak ) is { } snap )
						blend0 = snap.Blend0;
					else if ( rec.HasInlineDxState )
						blend0 = rec.Blend0;

					var dstBlend = ((blend0 >> 7) & 31) + 1;
					var isAdditive = dstBlend == 2; // D3D11_BLEND_ONE

					var tint = (rec.AlbedoTint.x + rec.AlbedoTint.y + rec.AlbedoTint.z) > 0.01f ? rec.AlbedoTint : Vector3.One;
					if ( (rec.EmissiveTint.x + rec.EmissiveTint.y + rec.EmissiveTint.z) > 0.05f )
						tint = rec.EmissiveTint;

					layers.Add( new ApexEffectLayer
					{
						Name = sysName,
						SpriteTexture = sprite,
						ColorRampTexture = ramp,
						IsAdditive = blackBorder || ((blend0 & 2) != 0 ? isAdditive : !isSmoke && (isFire || isSpark || isLight)),
						IsPremultiplied = !isAdditive,
						Tint = tint,
						ColorMin = opColorMin,
						ColorMax = opColorMax,
						HasOperatorColor = opHasColor,
						Opacity = rec.HasCBuf ? Math.Clamp( rec.Opacity, 0f, 1f ) : 1f,
						MaxParticles = maxParticles,
						EstimatedRadius = estRadius,
						RadiusMin = opRadiusMin,
						RadiusMax = opRadiusMax,
						LifetimeMin = opLifeMin,
						LifetimeMax = opLifeMax,
						VelocityMin = opVelMin,
						VelocityMax = opVelMax,
						HasOperatorVelocity = opHasVel,
						LightRadius = opLightRadius,
						IsSmoke = isSmoke,
						IsFire = isFire,
						IsSpark = isSpark,
						IsLight = isLight,
					} );
					break;
				}
			}
		}

		// Recurse into child EFCT systems (Header+0).
		if ( childCnt > 0 && childCnt <= 32 )
		{
			var chPtr = pak.ReadPointer( efct.Header, 0 );
			if ( chPtr.IsValid && pak.PageSize( chPtr.Index ) - chPtr.Offset >= (int)childCnt * 8 )
			{
				var chBytes = pak.Read( chPtr, (int)childCnt * 8 );
				for ( var i = 0; i < childCnt && layers.Count < 64; i++ )
				{
					var cg = BinaryPrimitives.ReadUInt64LittleEndian( chBytes[(i * 8)..] );
					if ( cg != 0 && _assets.TryGetValue( cg, out var ce ) && ce.Asset.Type == Efct )
						CollectEffectLayers( cg, ce.Pak, ce.Asset, layers, visited, depth + 1 );
				}
			}
		}
	}

	/// <summary>
	/// Resolves an Apex <c>efct</c> v38 particle system (e.g. <c>wpn_muzzleflash_smg</c>, <c>P_impact_flesh</c>) or
	/// particle material name to its real RPak particle sprite texture.
	/// </summary>
	public Texture LoadEffectTexture( string effectName, string fallbackMaterial = null )
	{
		if ( string.IsNullOrEmpty( effectName ) )
			return null;
		return _effectTextures.GetOrAdd( effectName, name =>
		{
			var def = LoadEffectDefinition( name );
			foreach ( var layer in def )
				if ( layer.SpriteTexture is { } sprite )
					return sprite;
			// Fallback: look up real Apex particle material by name (material/particle/...).
			if ( !string.IsNullOrEmpty( fallbackMaterial ) && TryFindMaterial( fallbackMaterial, out var matGuid )
				&& _assets.TryGetValue( matGuid, out var matEntry ) )
			{
				var rec = Extract( matEntry.Pak ).GetMaterial( matGuid );
				if ( rec?.TextureGuids is { Length: > 0 } )
				{
					foreach ( var tg in rec.TextureGuids )
						if ( tg != 0 && LoadTexture( tg ) is { } loaded )
							return loaded;
				}
			}
			return null;
		} );
	}

	private readonly ConcurrentDictionary<string, bool> _waterSurfaces = new( StringComparer.OrdinalIgnoreCase );
	private readonly ConcurrentDictionary<string, bool> _skyboxOceanMaterials = new( StringComparer.OrdinalIgnoreCase );
	public bool IsWaterSurface( Material material ) => _waterSurfaces.ContainsKey( material.Name );
	public bool IsSkyboxOceanMaterial( Material material ) => material?.Name is { } name && _skyboxOceanMaterials.ContainsKey( name );

	private static bool WaterName( string name )
	{
		if ( string.IsNullOrEmpty( name ) ) return false;
		var n = name.Replace( '\\', '/' );
		// Solid underwater ground/floors, mud/wall blends, puddles/decals, and water props are NOT water surfaces!
		if ( n.Contains( "under_water", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "underwater", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "mud_", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "_mud", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "/mud/", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "/dirt/", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "/walls/", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "/wood/", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "lava", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "puddle", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "waterfall", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "water_foam", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "_foam", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "water_stain", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "waterpipe", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "water_dispenser", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "water_strip_light", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "water_storage", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "water_irrigation", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "waterbreak", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "/decal/", StringComparison.OrdinalIgnoreCase )
			|| n.StartsWith( "decals/", StringComparison.OrdinalIgnoreCase ) )
			return false;
		var leaf = n[(n.LastIndexOf( '/' ) + 1)..];
		return Regex.IsMatch( leaf, @"(?i)(^|[_-])(water|ocean|river|lake)[0-9]*([_.-]|$)" )
			|| n.Contains( "/water/", StringComparison.OrdinalIgnoreCase );
	}

	public Material LoadMaterial( string name, string resourceName )
	{
		if ( IsBlacklistedMaterialName( name ) || IsBlacklistedMaterialName( resourceName ) )
			return null;
		if ( !TryFindMaterial( name, out var guid ) )
			return null;
		return LoadMaterial( guid, resourceName );
	}

	public Material LoadMaterial( ulong guid, string resourceName, int preferredPak = -1 )
	{
		if ( IsBlacklistedMaterialName( resourceName ) )
			return null;
		if ( guid == 0 )
			return null;

		int pakIdx;
		if ( _assets.TryGetValue( guid, out var entry ) && entry.Asset.Type == Matl )
		{
			pakIdx = entry.Pak;
		}
		else if ( preferredPak >= 0 && Extract( preferredPak ).AssetsByGuid.TryGetValue( guid, out var localAsset ) && localAsset.Type == Matl )
		{
			pakIdx = preferredPak;
		}
		else
		{
			return null;
		}

		if ( pakIdx == _activeMapPakIndex )
			_activeMapMaterialNames.TryAdd( resourceName, 0 );
		return _materials.GetOrAdd( resourceName, _ => CreateMaterial( guid, pakIdx, resourceName ) );
	}

	public Material SolidMaterial( string resourceName, float level = 0.5f, float gloss = 0.3f ) => _materials.GetOrAdd( resourceName, _ =>
	{
		var material = Material.Create( resourceName, "shaders/respawn/r5_model.shader", anonymous: false );
		material.Set( "g_tColor", SolidTexture( level ) );
		material.Set( "g_tNormal", FlatNormal );
		material.Set( "g_tGloss", SolidTexture( gloss ) );
		material.Set( "g_tSpecular", SolidSrgbColorTexture( new Vector3( 0.04f ) ) );
		material.Set( "g_tEmissive", Texture.Black );
		foreach ( var attribute in new[] { "g_tOcclusion", "g_tCavity", "g_tOpacity" } )
			material.Set( attribute, Texture.White );
		material.Attributes.Set( "NeedsLightProbe", true );
		material.Attributes.Set( "UsesBakedLightingFromProbe", true );
		return material;
	} );

	internal readonly record struct LandscapeLayerPbr(
		Texture Color,
		Texture Normal,
		Texture Gloss,
		Texture Specular,
		Texture Occlusion,
		Texture Cavity );

	/// <summary>
	/// Creates an opaque, probe-lit Source 2 full-resolution PBR landscape material (single-layer or smooth
	/// 2-layer <c>F_R5BLEND</c> vertex-alpha blend) using world-space triplanar projection at native Apex texel density.
	/// </summary>
	public Material CreateRmapBlendMaterial( string resourceName, LandscapeLayerPbr layerA, LandscapeLayerPbr layerB, bool isBlend, float tileUnits = 256f )
	{
		var material = Material.Create( resourceName, "shaders/respawn/r5_model.shader", anonymous: false );
		var inv = tileUnits > 1f ? 1f / tileUnits : 1f / 256f;
		var rotScale = new Vector4( inv, 0f, 0f, inv );

		material.Set( "g_tColor", layerA.Color ?? SolidTexture( 0.35f ) );
		material.Set( "g_tNormal", layerA.Normal ?? FlatNormal );
		material.Set( "g_tGloss", layerA.Gloss ?? SolidTexture( 0.22f ) );
		material.Set( "g_tSpecular", layerA.Specular ?? SolidSrgbColorTexture( new Vector3( 0.04f ) ) );
		material.Set( "g_tOcclusion", layerA.Occlusion ?? Texture.White );
		material.Set( "g_tCavity", layerA.Cavity ?? Texture.White );
		material.Set( "g_tEmissive", Texture.Black );
		material.Set( "g_tOpacity", Texture.White );
		material.Set( "g_vR2UvRotScale", rotScale );
		material.Set( "g_vR2UvTranslate", Vector3.Zero );

		if ( isBlend )
		{
			material.SetFeature( "F_R5BLEND", 1 );
			material.Set( "g_tColor2", layerB.Color ?? layerA.Color ?? SolidTexture( 0.35f ) );
			material.Set( "g_tNormal2", layerB.Normal ?? layerA.Normal ?? FlatNormal );
			material.Set( "g_tGloss2", layerB.Gloss ?? layerA.Gloss ?? SolidTexture( 0.22f ) );
			material.Set( "g_tSpecular2", layerB.Specular ?? layerA.Specular ?? SolidSrgbColorTexture( new Vector3( 0.04f ) ) );
			material.Set( "g_tR5Occlusion2", layerB.Occlusion ?? layerA.Occlusion ?? Texture.White );
			material.Set( "g_tR5Cavity2", layerB.Cavity ?? layerA.Cavity ?? Texture.White );
			material.Set( "g_vR5Uv2RotScale", rotScale );
			material.Set( "g_vR5Uv2Translate", Vector4.Zero );
			material.Set( "g_vR5BlendParams", new Vector4( 0.5f, 0f, 0f, 1f ) ); // smooth vertex-alpha blend + Normal2
			material.Set( "g_vR5UvFlags", new Vector4( 1f, 1f, 0f, 0f ) );       // world-space triplanar on both Layer 0 & Layer 1
		}
		else
		{
			material.Set( "g_vR5UvFlags", new Vector4( 1f, 0f, 0f, 0f ) );       // world-space triplanar on Layer 0
		}

		material.Attributes.Set( "NeedsLightProbe", true );
		material.Attributes.Set( "UsesBakedLightingFromProbe", true );
		return material;
	}

	/// <summary>
	/// Creates a single-pass per-pixel RMAP landscape material (<c>r5_terrain.shader</c>) packing all map PBR biomes
	/// into padded 512x512-per-slot Texture2D atlases (albedo+spec, normal+gloss+AO) and uploading a 2048x2048
	/// multi-biome splat texture for seamless C1-continuous blending across arbitrary biome junctions.
	/// </summary>
	internal Material CreateRmapTerrainMaterial( string resourceName, IReadOnlyList<LandscapeLayerPbr> biomes,
		RmapLandscapeData rmap, byte[] layerToBiome, byte defaultBiome, float tileUnits = 256f )
	{
		const int SlotSize = 512;
		const int Gutter = 16;
		const int CoreSize = SlotSize - Gutter * 2; // 480
		const int SplatSize = 4096;

		var rawCount = biomes.Count;
		int cols, rows;
		if ( rawCount <= 4 ) { cols = 2; rows = 2; }
		else if ( rawCount <= 8 ) { cols = 4; rows = 2; }
		else if ( rawCount <= 16 ) { cols = 4; rows = 4; }
		else if ( rawCount <= 32 ) { cols = 8; rows = 4; }
		else { cols = 8; rows = 8; }

		var biomeCount = Math.Min( rawCount, cols * rows );
		var atlasW = cols * SlotSize;
		var atlasH = rows * SlotSize;
		var colorAtlas = new byte[atlasW * atlasH * 4];
		var normPbrAtlas = new byte[atlasW * atlasH * 4];

		static Color32[] ReadPixelsNear512( Texture tex, out int sw, out int sh )
		{
			sw = 0; sh = 0;
			if ( tex is null || !tex.IsValid || tex.Width <= 0 || tex.Height <= 0 )
				return null;
			var mip = 0;
			while ( (tex.Width >> mip) > SlotSize && (tex.Height >> mip) > SlotSize && mip + 1 < tex.Mips )
				mip++;
			var w = Math.Max( 1, tex.Width >> mip );
			var h = Math.Max( 1, tex.Height >> mip );
			var px = tex.GetPixels( mip );
			if ( px is null || px.Length < w * h )
			{
				w = tex.Width;
				h = tex.Height;
				px = tex.GetPixels();
			}
			if ( px is null || px.Length < w * h )
				return null;
			sw = w;
			sh = h;
			return px;
		}

		static Color32 SampleWrapBilinear( Color32[] px, int sw, int sh, float u, float v )
		{
			if ( sw == 1 && sh == 1 )
				return px[0];
			var fx = u * sw - 0.5f;
			var fy = v * sh - 0.5f;
			var x0 = (int)MathF.Floor( fx );
			var y0 = (int)MathF.Floor( fy );
			var tx = fx - x0;
			var ty = fy - y0;
			var ix0 = ((x0 % sw) + sw) % sw;
			var iy0 = ((y0 % sh) + sh) % sh;
			var ix1 = ix0 + 1 < sw ? ix0 + 1 : 0;
			var iy1 = iy0 + 1 < sh ? iy0 + 1 : 0;

			var c00 = px[iy0 * sw + ix0];
			var c10 = px[iy0 * sw + ix1];
			var c01 = px[iy1 * sw + ix0];
			var c11 = px[iy1 * sw + ix1];
			var w00 = (1f - tx) * (1f - ty);
			var w10 = tx * (1f - ty);
			var w01 = (1f - tx) * ty;
			var w11 = tx * ty;
			return new Color32(
				(byte)Math.Clamp( (int)(c00.r * w00 + c10.r * w10 + c01.r * w01 + c11.r * w11 + 0.5f), 0, 255 ),
				(byte)Math.Clamp( (int)(c00.g * w00 + c10.g * w10 + c01.g * w01 + c11.g * w11 + 0.5f), 0, 255 ),
				(byte)Math.Clamp( (int)(c00.b * w00 + c10.b * w10 + c01.b * w01 + c11.b * w11 + 0.5f), 0, 255 ),
				255 );
		}

		// Precompute periodic wrapped [0,1) coordinates for every pixel in a 512x512 padded slot.
		var uvTable = new float[SlotSize];
		for ( var i = 0; i < SlotSize; i++ )
		{
			var k = ((i - Gutter) % CoreSize + CoreSize) % CoreSize;
			uvTable[i] = (k + 0.5f) / CoreSize;
		}

		for ( var bid = 0; bid < biomeCount; bid++ )
		{
			var b = biomes[bid];
			var colPx = ReadPixelsNear512( b.Color, out var cw, out var ch );
			var nrmPx = ReadPixelsNear512( b.Normal, out var nw, out var nh );
			var glsPx = ReadPixelsNear512( b.Gloss, out var gw, out var gh );
			var spcPx = ReadPixelsNear512( b.Specular, out var spw, out var sph );
			var occPx = ReadPixelsNear512( b.Occlusion, out var ow, out var oh );
			var cavPx = ReadPixelsNear512( b.Cavity, out var cvw, out var cvh );

			var ox = (bid % cols) * SlotSize;
			var oy = (bid / cols) * SlotSize;

			for ( var py = 0; py < SlotSize; py++ )
			{
				var v = uvTable[py];
				var rowBase = ((oy + py) * atlasW + ox) * 4;
				for ( var px = 0; px < SlotSize; px++ )
				{
					var u = uvTable[px];
					var c = colPx is not null ? SampleWrapBilinear( colPx, cw, ch, u, v ) : new Color32( 90, 90, 90, 255 );
					var n = nrmPx is not null ? SampleWrapBilinear( nrmPx, nw, nh, u, v ) : new Color32( 128, 128, 255, 255 );
					var g = glsPx is not null ? SampleWrapBilinear( glsPx, gw, gh, u, v ) : new Color32( 56, 56, 56, 255 );

					byte specByte = 10;
					if ( spcPx is not null )
					{
						var sp = SampleWrapBilinear( spcPx, spw, sph, u, v );
						var spLuma = (0.2126f * sp.r + 0.7152f * sp.g + 0.0722f * sp.b) * (1f / 255f);
						specByte = (byte)Math.Clamp( (int)MathF.Round( MathF.Pow( spLuma, 2.2f ) * 255f ), 5, 42 );
					}

					byte aoByte = 255;
					if ( occPx is not null || cavPx is not null )
					{
						int oc = occPx is not null ? SampleWrapBilinear( occPx, ow, oh, u, v ).r : 255;
						int cv = cavPx is not null ? SampleWrapBilinear( cavPx, cvw, cvh, u, v ).r : 255;
						aoByte = (byte)((oc * cv + 127) / 255);
					}

					var dst = rowBase + px * 4;
					colorAtlas[dst + 0] = c.r;
					colorAtlas[dst + 1] = c.g;
					colorAtlas[dst + 2] = c.b;
					colorAtlas[dst + 3] = specByte;

					normPbrAtlas[dst + 0] = n.r;
					normPbrAtlas[dst + 1] = n.g;
					normPbrAtlas[dst + 2] = g.r;
					normPbrAtlas[dst + 3] = aoByte;
				}
			}
		}

		// Build full-resolution 4096x4096 RGBA8 RMAP splat texture (1:1 lossless encoding of every RMAP sub-cell:
		// up to 3 active biome indices in R, G, B + packed 4-bit weights in A = (w1 << 4) | w2).
		var splatBytes = new byte[SplatSize * SplatSize * 4];
		var map = rmap.LayerMap1024;
		var layerCount = layerToBiome.Length;
		var safeDefault = (byte)Math.Clamp( (int)defaultBiome, 0, Math.Max( 0, biomeCount - 1 ) );
		ReadOnlySpan<int> slotOfs = [12, 13, 14, 15, 11];
		Span<byte> tileBiomes = stackalloc byte[5];
		Span<byte> cellIds = stackalloc byte[5];
		Span<int> cellWts = stackalloc int[5];

		for ( var ty = 0; ty < 1024; ty++ )
		{
			var cyBase = ty * 4;
			for ( var tx = 0; tx < 1024; tx++ )
			{
				var cxBase = tx * 4;
				var tOfs = (ty * 1024 + tx) * 16;
				var word0 = BinaryPrimitives.ReadUInt32LittleEndian( map.AsSpan( tOfs ) );
				var word1 = BinaryPrimitives.ReadUInt32LittleEndian( map.AsSpan( tOfs + 4 ) );
				var word2 = BinaryPrimitives.ReadUInt32LittleEndian( map.AsSpan( tOfs + 8 ) );

				for ( var s = 0; s < 5; s++ )
				{
					var lid = map[tOfs + slotOfs[s]];
					tileBiomes[s] = lid < layerCount ? (byte)Math.Min( (int)layerToBiome[lid], Math.Max( 0, biomeCount - 1 ) ) : (byte)255;
				}
				var fallbackBid = tileBiomes[0] < biomeCount ? tileBiomes[0] : safeDefault;

				for ( var ly = 0; ly < 4; ly++ )
				{
					var rowOfs = ((cyBase + ly) * SplatSize + cxBase) * 4;
					for ( var lx = 0; lx < 4; lx++ )
					{
						var k = (ly << 2) | lx;
						uint mask = k < 6 ? ((word0 >> (k * 5)) & 31u)
							: (k < 12 ? ((word1 >> ((k - 6) * 5)) & 31u)
							: ((word2 >> ((k - 12) * 5)) & 31u));

						var cc = 0;
						for ( var b = 0; b < 5; b++ )
						{
							if ( (mask & (1u << b)) == 0 ) continue;
							var bid = tileBiomes[b];
							if ( bid >= biomeCount ) continue;
							var merged = false;
							for ( var ci = 0; ci < cc; ci++ )
							{
								if ( cellIds[ci] == bid ) { cellWts[ci]++; merged = true; break; }
							}
							if ( !merged )
							{
								cellIds[cc] = bid;
								cellWts[cc] = 1;
								cc++;
							}
						}

						var dst = rowOfs + lx * 4;
						if ( cc <= 1 )
						{
							var b0 = cc == 1 ? cellIds[0] : fallbackBid;
							splatBytes[dst + 0] = b0;
							splatBytes[dst + 1] = b0;
							splatBytes[dst + 2] = b0;
							splatBytes[dst + 3] = 0;
						}
						else if ( cc == 2 )
						{
							// Put heavier biome in b0 if unequal.
							int i0 = cellWts[0] >= cellWts[1] ? 0 : 1;
							int i1 = 1 - i0;
							var tot = cellWts[0] + cellWts[1];
							var q1 = Math.Clamp( (int)MathF.Round( 15f * cellWts[i1] / tot ), 1, 14 );
							splatBytes[dst + 0] = cellIds[i0];
							splatBytes[dst + 1] = cellIds[i1];
							splatBytes[dst + 2] = cellIds[i0];
							splatBytes[dst + 3] = (byte)(q1 << 4);
						}
						else
						{
							var tot = cellWts[0] + cellWts[1] + cellWts[2];
							var q1 = Math.Clamp( (int)MathF.Round( 15f * cellWts[1] / tot ), 1, 13 );
							var q2 = Math.Clamp( (int)MathF.Round( 15f * cellWts[2] / tot ), 1, 14 - q1 );
							splatBytes[dst + 0] = cellIds[0];
							splatBytes[dst + 1] = cellIds[1];
							splatBytes[dst + 2] = cellIds[2];
							splatBytes[dst + 3] = (byte)((q1 << 4) | q2);
						}
					}
				}
			}
		}

		var colorTex = Texture.Create( atlasW, atlasH, ImageFormat.RGBA8888 )
			.WithName( $"{resourceName}_biome_col" )
			.WithMips( 6 )
			.WithData( colorAtlas )
			.Finish();
		var normPbrTex = Texture.Create( atlasW, atlasH, ImageFormat.RGBA8888 )
			.WithName( $"{resourceName}_biome_nrmpbr" )
			.WithMips( 6 )
			.WithData( normPbrAtlas )
			.Finish();
		var splatTex = Texture.Create( SplatSize, SplatSize, ImageFormat.RGBA8888 )
			.WithName( $"{resourceName}_rmap_splat" )
			.WithMips( 1 )
			.WithData( splatBytes )
			.Finish();

		var material = Material.Create( resourceName, "shaders/respawn/r5_terrain.shader", anonymous: false );
		material.Set( "g_tBiomeColor", colorTex );
		material.Set( "g_tBiomeNormPbr", normPbrTex );
		material.Set( "g_tRmapSplat", splatTex );
		material.Set( "g_vRmapBounds", new Vector4( rmap.Origin.x, rmap.Origin.y, rmap.Size.x, rmap.Size.y ) );
		material.Set( "g_vTerrainParams", new Vector4( SplatSize, SplatSize, tileUnits > 1f ? tileUnits : 256f, Math.Max( 0, biomeCount - 1 ) ) );
		material.Set( "g_vAtlasParams", new Vector4( cols, rows, (float)CoreSize / SlotSize, (float)Gutter / SlotSize ) );
		material.Set( "g_bFogEnabled", true );
		material.Attributes.Set( "NeedsLightProbe", true );
		material.Attributes.Set( "UsesBakedLightingFromProbe", true );
		return material;
	}

	/// <summary>
	/// Creates a dynamic ocean water simulation material (<c>r5_ocean.shader</c>) populated with the map's authored
	/// ocean material textures (scatter, coastal mask, wave/detail normals, foam, caustics) and BSP wave-parameter map.
	/// </summary>
	public Material CreateOceanWaterMaterial( string materialName, string resourceName, Texture waveParamTexture,
		Vector4 waterMaskBounds, Vector4 oceanWaveParams )
	{
		var material = Material.Create( resourceName, "shaders/respawn/r5_ocean.shader", anonymous: false );
		material.SetFeature( "F_TRANSLUCENT", 1 );
		material.SetFeature( "F_DOUBLE_SIDED", 1 );

		Texture scatter = null, mask = null, displace = null, waveCol = null, waveNrm = null;
		Texture foamCol = null, foamNrm = null, foamH = null, detailCol = null, detailNrm = null, caustics = null;

		if ( !string.IsNullOrWhiteSpace( materialName ) && TryFindMaterial( materialName, out var guid )
			&& _assets.TryGetValue( guid, out var entry ) && entry.Asset.Type == Matl )
		{
			var pakIndex = entry.Pak;
			if ( Extract( pakIndex ).GetMaterial( guid ) is { } mat )
			{
				var shdsGuid = mat.ShaderSetGuid;
				if ( shdsGuid == 0 && mat.SnapshotGuid != 0 && ResolveSnapshot( mat.SnapshotGuid, pakIndex ) is { } snap )
					shdsGuid = snap.ShaderSetGuid;
				var profile = ResolveShaderProfile( shdsGuid, pakIndex );

				Texture LoadSlot( int idx ) => (uint)idx < mat.TextureGuids.Length && mat.TextureGuids[idx] != 0
					? LoadTexture( mat.TextureGuids[idx], pakIndex )
					: null;

				if ( profile is { RawTextureNames.Count: > 0 } )
				{
					foreach ( var (slotIdx, rawName) in profile.RawTextureNames )
					{
						var loaded = LoadSlot( slotIdx );
						if ( loaded is null ) continue;
						var lower = rawName.ToLowerInvariant();
						if ( lower.Contains( "waterscatter" ) ) scatter ??= loaded;
						else if ( lower == "masktexture" || lower.Contains( "watermask" ) ) mask ??= loaded;
						else if ( lower.Contains( "wavedisplace" ) ) displace ??= loaded;
						else if ( lower.Contains( "wavealbedo" ) ) waveCol ??= loaded;
						else if ( lower.Contains( "wavenormal" ) ) waveNrm ??= loaded;
						else if ( lower.Contains( "foamalbedo" ) ) foamCol ??= loaded;
						else if ( lower.Contains( "foamnormal" ) ) foamNrm ??= loaded;
						else if ( lower.Contains( "foamheight" ) ) foamH ??= loaded;
						else if ( lower.Contains( "waterdetailcol" ) ) detailCol ??= loaded;
						else if ( lower.Contains( "waterdetailnrm" ) ) detailNrm ??= loaded;
						else if ( lower.Contains( "caustics" ) ) caustics ??= loaded;
					}
				}

				scatter ??= LoadSlot( 0 );
				mask ??= LoadSlot( 1 );
				displace ??= LoadSlot( 2 );
				waveCol ??= LoadSlot( 3 );
				waveNrm ??= LoadSlot( 4 );
				foamCol ??= LoadSlot( 8 );
				foamNrm ??= LoadSlot( 9 );
				foamH ??= LoadSlot( 10 );
				detailCol ??= LoadSlot( 11 );
				detailNrm ??= LoadSlot( 12 );
				caustics ??= LoadSlot( 13 );
			}
		}

		material.Set( "g_tWaterScatter", scatter ?? Texture.White );
		material.Set( "g_tWaterMask", mask ?? Texture.White );
		material.Set( "g_tWaveDisplace", displace ?? FlatNormal );
		material.Set( "g_tWaveAlbedo", waveCol ?? Texture.White );
		material.Set( "g_tWaveNormal", waveNrm ?? FlatNormal );
		material.Set( "g_tFoamAlbedo", foamCol ?? Texture.White );
		material.Set( "g_tFoamNormal", foamNrm ?? FlatNormal );
		material.Set( "g_tFoamHeight", foamH ?? SolidTexture( 0.5f ) );
		material.Set( "g_tDetailColor", detailCol ?? SolidTexture( 0.25f ) );
		material.Set( "g_tDetailNormal", detailNrm ?? FlatNormal );
		material.Set( "g_tCaustics", caustics ?? Texture.Black );
		material.Set( "g_tWaveParam", waveParamTexture ?? Texture.Black );
		material.Set( "g_vWaterMaskBounds", waterMaskBounds );
		material.Set( "g_vOceanWaveParams", oceanWaveParams );
		material.Set( "g_bFogEnabled", true );
		material.Attributes.Set( "NeedsLightProbe", true );
		material.Attributes.Set( "UsesBakedLightingFromProbe", true );
		_waterSurfaces[material.Name] = true;
		return material;
	}

	private ApexDxbc.ShaderProfile ResolveShaderProfile( ulong shdsGuid, int preferredPak )
	{
		if ( shdsGuid == 0 )
			return null;
		return _shaderProfiles.GetOrAdd( shdsGuid, g =>
		{
			PakData shdsPak = null;
			RPakFile.Asset shdsAsset = default;
			var local = Extract( preferredPak );
			if ( local.AssetsByGuid.TryGetValue( g, out var la ) && la.Type == Shds )
			{
				shdsPak = local;
				shdsAsset = la;
			}
			else if ( _assets.TryGetValue( g, out var reg ) && reg.Asset.Type == Shds )
			{
				shdsPak = Extract( reg.Pak );
				shdsAsset = reg.Asset;
			}
			if ( shdsPak is null || shdsAsset.HeaderSize < 32 )
				return null;

			var h = shdsPak.Pak.Read( shdsAsset.Header, shdsAsset.HeaderSize );
			var vsGuid = BinaryPrimitives.ReadUInt64LittleEndian( h[(shdsAsset.HeaderSize - 16)..] );
			var psGuid = BinaryPrimitives.ReadUInt64LittleEndian( h[(shdsAsset.HeaderSize - 8)..] );
			var vsDxbc = ReadShaderDxbc( vsGuid, shdsPak.PakIndex );
			var psDxbc = ReadShaderDxbc( psGuid, shdsPak.PakIndex );
			if ( vsDxbc.Length == 0 && psDxbc.Length == 0 )
				return null;
			return ApexDxbc.Reflect( vsDxbc, psDxbc );
		} );
	}

	private byte[] ReadShaderDxbc( ulong shdrGuid, int preferredPak )
	{
		for ( var depth = 0; depth < 3 && shdrGuid != 0; depth++ )
		{
			PakData data = null;
			RPakFile.Asset asset = default;
			var local = Extract( preferredPak );
			if ( local.AssetsByGuid.TryGetValue( shdrGuid, out var la ) && la.Type == Shdr )
			{
				data = local;
				asset = la;
			}
			else if ( _assets.TryGetValue( shdrGuid, out var reg ) && reg.Asset.Type == Shdr )
			{
				data = Extract( reg.Pak );
				asset = reg.Asset;
			}
			if ( data is null )
				return [];

			var pak = data.Pak;
			if ( asset.Version == 15 && !asset.Cpu.IsValid && asset.HeaderSize >= 32 )
			{
				shdrGuid = BinaryPrimitives.ReadUInt64LittleEndian( pak.Read( asset.Header, 32 )[24..] );
				continue;
			}
			if ( !asset.Cpu.IsValid )
				return [];
			var avail = pak.PageSize( asset.Cpu.Index ) - asset.Cpu.Offset;
			if ( avail < 12 )
				return [];
			var cpu = pak.Read( asset.Cpu, Math.Min( avail, 64 ) );
			// SHDR v15/v21 stores { PagePtr dxbcPtr (+0), uint32 dxbcSize (+8) } per permutation at cpu.
			var dxbcPtr = pak.ReadPointer( asset.Cpu, 0 );
			var dxbcSize = (int)BinaryPrimitives.ReadUInt32LittleEndian( cpu[8..] );
			if ( dxbcPtr.IsValid && dxbcSize >= 32 && dxbcSize <= 1024 * 1024
				&& pak.PageSize( dxbcPtr.Index ) - dxbcPtr.Offset >= dxbcSize )
			{
				var blob = pak.Read( dxbcPtr, dxbcSize );
				if ( BinaryPrimitives.ReadUInt32LittleEndian( blob ) == 0x43425844u )
					return blob.ToArray();
			}
			return [];
		}
		return [];
	}

	private string ResolveShaderSetName( ulong guid, int preferredPak )
	{
		if ( guid == 0 )
			return null;
		if ( Extract( preferredPak ).GetShaderSetName( guid ) is { Length: > 0 } local )
			return local;
		if ( _assets.TryGetValue( guid, out var entry ) && entry.Asset.Type == Shds )
		{
			var name = Extract( entry.Pak ).GetShaderSetName( guid );
			if ( !string.IsNullOrEmpty( name ) )
				return name;
		}
		return null;
	}

	private SnapshotRecord? ResolveSnapshot( ulong guid, int preferredPak )
	{
		if ( guid == 0 )
			return null;
		if ( Extract( preferredPak ).GetSnapshot( guid ) is { } local )
			return local;
		if ( _assets.TryGetValue( guid, out var entry ) && entry.Asset.Type == Msnp )
		{
			if ( Extract( entry.Pak ).GetSnapshot( guid ) is { } remote )
				return remote;
		}
		return null;
	}

	private static byte TextureRoleType( TextureRecord txtr ) =>
		txtr.Version >= 9 && txtr.Header.Length >= 32
			? (txtr.Version >= 10 ? txtr.Header[0x1D] : txtr.Header[0x1B])
			: (byte)0;

	private static string AttributeForTexture( TextureRecord txtr )
	{
		// Apex v9/v10 strips texture filenames and encodes the slot role in eTextureType.
		if ( txtr.Version >= 9 && txtr.Header.Length >= 32 )
		{
			var type = TextureRoleType( txtr );
			var byType = type switch
			{
				4 or 45 => "g_tColor",
				12 => "g_tNormal",
				16 => "g_tUvDistortion",
				17 => "g_tGloss",
				13 => "g_tSpecular",
				25 => "g_tOcclusion",
				26 => "g_tCavity",
				19 or 23 => "g_tEmissive",
				5 or 8 or 39 or 44 => "g_tOpacity",
				37 => "g_tBlendMod",
				6 => "g_tDetail",
				_ => null,
			};
			if ( byType is not null )
				return byType;
		}

		if ( !string.IsNullOrEmpty( txtr.Name ) )
		{
			if ( txtr.Name.EndsWith( "_col", StringComparison.OrdinalIgnoreCase ) ) return "g_tColor";
			if ( txtr.Name.EndsWith( "_nml", StringComparison.OrdinalIgnoreCase ) ) return "g_tNormal";
			if ( txtr.Name.EndsWith( "_gls", StringComparison.OrdinalIgnoreCase ) ) return "g_tGloss";
			if ( txtr.Name.EndsWith( "_spc", StringComparison.OrdinalIgnoreCase ) ) return "g_tSpecular";
			if ( txtr.Name.EndsWith( "_ao", StringComparison.OrdinalIgnoreCase ) ) return "g_tOcclusion";
			if ( txtr.Name.EndsWith( "_cav", StringComparison.OrdinalIgnoreCase ) ) return "g_tCavity";
			if ( txtr.Name.EndsWith( "_ilm", StringComparison.OrdinalIgnoreCase ) ) return "g_tEmissive";
			if ( txtr.Name.EndsWith( "_opa", StringComparison.OrdinalIgnoreCase ) ) return "g_tOpacity";
			if ( txtr.Name.EndsWith( "_bm", StringComparison.OrdinalIgnoreCase ) ) return "g_tBlendMod";
		}

		return null;
	}

	private Material CreateMaterial( ulong guid, int pakIndex, string resourceName )
	{
		var mat = Extract( pakIndex ).GetMaterial( guid );
		if ( mat is null )
			return SolidMaterial( resourceName );
		if ( IsBlacklistedMaterialName( mat.Name ) )
			return null;

		// Render state from MaterialSnapshot (v23) or inline DX state (v15-v22).
		uint blend0 = 0;
		ushort rasterizer = 0;
		var shaderSetGuid = mat.ShaderSetGuid;
		if ( mat.SnapshotGuid != 0 && ResolveSnapshot( mat.SnapshotGuid, pakIndex ) is { } snap )
		{
			blend0 = snap.Blend0;
			rasterizer = snap.Rasterizer;
			if ( shaderSetGuid == 0 )
				shaderSetGuid = snap.ShaderSetGuid;
		}
		else if ( mat.HasInlineDxState )
		{
			blend0 = mat.Blend0;
			rasterizer = mat.RasterizerFlags;
		}

		// Inspect texture slots first so we can detect sky cubemap materials (e.g. Thunderdome hex sky wall) and 2-layer terrain blends.
		var slots = new List<(int Index, ulong Guid, TextureRecord Rec, TextureLayout Layout, string Attr)>( mat.TextureGuids.Length );
		for ( var i = 0; i < mat.TextureGuids.Length; i++ )
		{
			var texGuid = mat.TextureGuids[i];
			if ( texGuid == 0 )
				continue;
			int texPakIdx;
			if ( _assets.TryGetValue( texGuid, out var texEntry ) && texEntry.Asset.Type == Txtr )
				texPakIdx = texEntry.Pak;
			else if ( Extract( pakIndex ).AssetsByGuid.TryGetValue( texGuid, out var localTex ) && localTex.Type == Txtr )
				texPakIdx = pakIndex;
			else
				continue;
			if ( Extract( texPakIdx ).GetTexture( texGuid ) is not { } txtr )
				continue;
			if ( TextureLayout.Read( txtr.Version, txtr.Header ) is not { } layout )
				continue;
			slots.Add( (i, texGuid, txtr, layout, AttributeForTexture( txtr )) );
		}

		var shaderProfile = ResolveShaderProfile( shaderSetGuid, pakIndex );
		// When the DXIL/DXBC pixel shader reflects explicit register bindings, trust them 100%
		// (clear unreflected slots so heuristics never steal DetailNormal/Detail2 into wrong slots or hide PerfGloss/PerfSpec!).
		if ( shaderProfile is { HasReflectedTextures: true } )
		{
			var hasAnyDetailSlot = slots.Any( s => s.Attr == "g_tDetail" )
				|| shaderProfile.TextureSlots.ContainsValue( "g_tDetail" );
			var shaderBindsOpacity = shaderProfile.TextureSlots.ContainsValue( "g_tOpacity" );
			for ( var i = 0; i < slots.Count; i++ )
			{
				var slot = slots[i];
				// Apex _colpass alpha-cutout materials (AlphaRef >= 0.08) skip sampling g_tOpacity in the color-pass DXIL
				// because Apex relied on Early-Z from _prepass; preserve their unbound role=5/8/39/44 g_tOpacity cutout!
				var keepColpassOpacity = !shaderBindsOpacity && !hasAnyDetailSlot
					&& slot.Attr == "g_tOpacity" && mat.HasCBuf && mat.AlphaRef >= 0.08f;
				slot.Attr = shaderProfile.TextureSlots.TryGetValue( slot.Index, out var role )
					? role
					: (keepColpassOpacity ? "g_tOpacity" : null);
				slots[i] = slot;
			}
		}

		// Sky cubemap fake-sky dome / window material (slot 0 is a 6-face BC6H cubemap, optional slot 1 overlay like Thunderdome hex grid).
		if ( slots.Count > 0 && (slots[0].Layout.IsCube || shaderProfile?.CubeAlbedo == true) && LoadTexture( slots[0].Guid, pakIndex ) is { } skyCube )
		{
			var layered = Material.Create( resourceName, "shaders/respawn/r5_layers.shader", anonymous: false );
			Texture overlay = null;
			for ( var i = 1; i < slots.Count; i++ )
			{
				if ( !slots[i].Layout.IsCube && LoadTexture( slots[i].Guid, pakIndex ) is { } ov )
				{
					overlay = ov;
					break;
				}
			}
			layered.SetFeature( "F_TEXTURE2CUBE", 1 );
			layered.Set( "g_tTexture2Cube", skyCube );
			layered.Set( "g_tColor", overlay ?? Texture.Black );
			layered.Set( "g_tTexture2", Texture.Black );
			var hasEmTint = mat.HasCBuf && (mat.EmissiveTint.x + mat.EmissiveTint.y + mat.EmissiveTint.z) > 0.001f;
			layered.Set( "g_vLayer1Color", overlay is not null ? (hasEmTint ? mat.EmissiveTint : new Vector3( 0.25f )) : Vector3.Zero );
			var skyTint = mat.HasCBuf && (mat.AlbedoTint.x + mat.AlbedoTint.y + mat.AlbedoTint.z) > 0.05f ? mat.AlbedoTint : Vector3.One;
			layered.Set( "g_vLayer2Color", skyTint );
			if ( mat.HasCBuf && overlay is not null && mat.UvChannels[0].IsNonIdentity )
			{
				var ovUv = mat.UvChannels[0];
				layered.Set( "g_vLayer1UvRotScale", ovUv.RotScale );
				layered.Set( "g_vLayer1UvTranslate", new Vector3( ovUv.Translate.x, ovUv.Translate.y, ovUv.IsScrolling ? 1f : 0f ) );
			}
			// Proven from DXIL 7E74B8B4544C1406 (skies/freedm_cubemap_skulltown & firingrange):
			// scrolling cyan scanline overlay uses EmissiveEdgeFade (cb0[10].zw = exp/inner, cb0[11].x = outer) with pow(1 - facing, exp)!
			if ( mat.HasCBuf && overlay is not null && mat.EmissiveEdgeFade.x > 0.01f )
			{
				layered.Set( "g_vLayer1Fresnel", mat.EmissiveEdgeFade );
				layered.Set( "g_flLayer1EdgePower", 1f );
			}
			else
			{
				layered.Set( "g_vLayer1Fresnel", Vector3.One );
			}
			layered.Set( "g_vLayer2Fresnel", Vector3.One );
			layered.Set( "g_bFogEnabled", false );
			if ( (rasterizer & 0b110) == 0b010 )
				layered.SetFeature( "F_DOUBLE_SIDED", 1 );
			return layered;
		}

		var material = Material.Create( resourceName, "shaders/respawn/r5_model.shader", anonymous: false );

		if ( IsHiddenMaterialName( resourceName ) || IsHiddenMaterialName( mat.Name ) )
		{
			_effectCards[material.Name] = true;
			material.Set( "g_flR2Hidden", 1f );
		}

		var bound = new HashSet<string>();
		var hasLayer2 = false;
		var hasNormal2 = false;
		var hasBlendMod = false;
		var hasEmissiveMultiply = false;
		var hasUvDistortion = false;
		var hasUvDistortion2 = false;
		var hasDetail = false;
		var hasDetailNormal = false;
		var hasDetail2 = false;
		var hasDetailNormal2 = false;
		var hasScatter = false;
		var hasTransmittanceTint = false;
		var hasAniso = false;
		var hasIridescence = false;
		var hasEmissive2 = false;
		var hasEmissiveMultiply2 = false;
		var albedoHasAlpha = false;
		var albedoHasExplicit1BitAlpha = false;

		const int D3D11BlendOne = 2;
		var isBlended = (blend0 & 2) != 0 || (mat.GlueFlags & 2) != 0;
		var additive = isBlended && (blend0 & 2) != 0 && ((blend0 >> 7) & 31) + 1 == D3D11BlendOne;
		var shaderName = ResolveShaderSetName( shaderSetGuid, pakIndex );
		var isWater = !additive && (shaderProfile?.IsWater == true || WaterName( shaderName ) || WaterName( mat.Name ) || WaterName( resourceName ));
		var isPuddleDecal = !isWater && (mat.Name.Contains( "puddle", StringComparison.OrdinalIgnoreCase )
			|| resourceName.Contains( "puddle", StringComparison.OrdinalIgnoreCase ));
		// Distant vista/skybox ocean sheets (e.g. E-District district_mu1_ocean_water_skybox_01_depth_blend) must render
		// opaque so the deep ocean never becomes translucent glass exposing cut-off floating sea-cliff bottoms.
		if ( isWater && (mat.Name.Contains( "ocean_water_skybox", StringComparison.OrdinalIgnoreCase )
			|| resourceName.Contains( "ocean_water_skybox", StringComparison.OrdinalIgnoreCase )) )
			isBlended = false;
		// Wildcard Virtual Stadium projection screen backing (DXIL 682186007FF17C44, virtual_stadium_*_bg):
		// during gameplay prop_uvanim holds the wipe curtain at solid 1.0; render opaque so it writes depth and
		// cleanly occludes distant vista islands, clouds, and the Cleo planet behind the screen!
		var isStadiumBgMat = shaderSetGuid == 0x682186007FF17C44UL
			|| mat.Name.Contains( "virtual_stadium_start_01_bg", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "virtual_stadium_end_01_bg", StringComparison.OrdinalIgnoreCase );
		if ( isStadiumBgMat )
			isBlended = false;
		if ( isWater )
		{
			_waterSurfaces[material.Name] = true;
			material.Set( "g_vR5Distortion", new Vector4( 0, 0, 0, 1 ) );
		}

		// Pre-scan to see if this material has 2 albedo layers and whether an explicit r37 layerBlendTexture exists.
		var colorSlotCount = 0;
		var hasExplicitBlendMod = false;
		foreach ( var s in slots )
		{
			if ( s.Layout.IsCube ) continue;
			if ( s.Attr == "g_tColor2" ) colorSlotCount += 2;
			else if ( s.Attr == "g_tColor" || (s.Attr is null && s.Index == 0) ) colorSlotCount++;
			if ( s.Attr == "g_tBlendMod" ) hasExplicitBlendMod = true;
		}
		var expectsLayer2 = colorSlotCount >= 2;
		// Thunderdome holographic water screen (td2_wetlands_water_screen_01_bm, DXIL 6CC9143ACCF421B0):
		// 100% opaque deferred 2-layer emissive water-screen floor (never force translucency or it cuts holes to skybox).
		var isWaterScreen = isWater && !isBlended && expectsLayer2 && hasExplicitBlendMod &&
			(shaderSetGuid == 0x6CC9143ACCF421B0UL
				|| resourceName.Contains( "water_screen", StringComparison.OrdinalIgnoreCase )
				|| mat.Name.Contains( "water_screen", StringComparison.OrdinalIgnoreCase ));

		var bindingOrder = shaderProfile is { HasReflectedTextures: true }
			? slots.OrderByDescending( s => shaderProfile.TextureSlots.ContainsKey( s.Index ) ).AsEnumerable()
			: slots;

		foreach ( var s in bindingOrder )
		{
			if ( s.Layout.IsCube )
				continue;

			var attribute = s.Attr;
			if ( attribute is "g_tRamp" or "g_tRefract" )
				continue;
			if ( attribute == "g_tDetail" && shaderProfile is not { HasReflectedTextures: true } )
			{
				// Unreflected fallback: only repurpose r6 as BlendMod when no explicit r37 layerBlendTexture exists.
				if ( !hasExplicitBlendMod && (expectsLayer2 || isBlended) )
					attribute = "g_tBlendMod";
			}
			if ( attribute is null && s.Index == 0 && !bound.Contains( "g_tColor" ) && shaderProfile is not { HasReflectedTextures: true } )
				attribute = "g_tColor";
			if ( attribute is null )
				continue;

			// Second occurrence of textures (only needed when DXIL reflection wasn't available).
			if ( bound.Contains( attribute ) )
			{
				if ( shaderProfile is { HasReflectedTextures: true } )
					continue;
				string secondaryAttr = null;
				if ( attribute == "g_tColor" ) secondaryAttr = "g_tColor2";
				else if ( attribute == "g_tOcclusion" && expectsLayer2 ) secondaryAttr = "g_tR5Occlusion2";
				else if ( attribute == "g_tCavity" && expectsLayer2 ) secondaryAttr = "g_tR5Cavity2";
				else if ( attribute == "g_tGloss" ) secondaryAttr = "g_tGloss2";
				else if ( attribute == "g_tSpecular" ) secondaryAttr = "g_tSpecular2";
				else if ( attribute == "g_tEmissive" ) secondaryAttr = "g_tEmissiveMultiply";
				else if ( attribute == "g_tDetail" ) secondaryAttr = "g_tDetail2";
				else if ( attribute == "g_tNormal" )
				{
					if ( (expectsLayer2 || isWater) && !bound.Contains( "g_tNormal2" ) && !(isWater && s.Layout.Width <= 32 && s.Layout.Height <= 32) )
						secondaryAttr = "g_tNormal2";
					else if ( !bound.Contains( "g_tDetailNormal" ) && (bound.Contains( "g_tDetail" ) || expectsLayer2) )
						secondaryAttr = "g_tDetailNormal";
					else if ( !bound.Contains( "g_tDetailNormal2" ) && expectsLayer2 )
						secondaryAttr = "g_tDetailNormal2";
					else if ( bound.Contains( "g_tEmissive" ) || isWater || additive )
					{
						if ( isWater && s.Layout.Width <= 32 && s.Layout.Height <= 32 )
							continue;
						if ( !bound.Contains( "g_tUvDistortion" ) && LoadTexture( s.Guid, pakIndex ) is { } distLoaded )
						{
							bound.Add( "g_tUvDistortion" );
							material.Set( "g_tUvDistortion", distLoaded );
							hasUvDistortion = true;
						}
						continue;
					}
				}
				if ( secondaryAttr is null || bound.Contains( secondaryAttr ) )
					continue;
				if ( LoadTexture( s.Guid, pakIndex ) is { } loaded2 )
				{
					bound.Add( secondaryAttr );
					material.Set( secondaryAttr, loaded2 );
					if ( secondaryAttr == "g_tColor2" ) hasLayer2 = true;
					else if ( secondaryAttr == "g_tNormal2" ) hasNormal2 = true;
					else if ( secondaryAttr == "g_tEmissiveMultiply" ) hasEmissiveMultiply = true;
					else if ( secondaryAttr == "g_tUvDistortion" ) hasUvDistortion = true;
					else if ( secondaryAttr == "g_tDetail2" ) hasDetail2 = true;
					else if ( secondaryAttr == "g_tDetailNormal" ) hasDetailNormal = true;
					else if ( secondaryAttr == "g_tDetailNormal2" ) hasDetailNormal2 = true;
				}
				continue;
			}

			if ( LoadTexture( s.Guid, pakIndex ) is { } loaded )
			{
				bound.Add( attribute );
				material.Set( attribute, loaded );
				if ( attribute == "g_tColor" )
				{
					var roleType = TextureRoleType( s.Rec );
					albedoHasAlpha = roleType == 45 || s.Layout.SourceFormat is 2 or 3 or 4 or 5 or 12 or 13 or 31 or 32;
					albedoHasExplicit1BitAlpha = roleType == 45 || s.Layout.SourceFormat is 2 or 3;
				}
				else if ( attribute == "g_tColor2" ) hasLayer2 = true;
				else if ( attribute == "g_tNormal2" ) hasNormal2 = true;
				else if ( attribute == "g_tEmissiveMultiply" ) hasEmissiveMultiply = true;
				else if ( attribute == "g_tBlendMod" ) hasBlendMod = true;
				else if ( attribute == "g_tUvDistortion" ) hasUvDistortion = true;
				else if ( attribute == "g_tUvDistortion2" ) hasUvDistortion2 = true;
				else if ( attribute == "g_tDetail" ) hasDetail = true;
				else if ( attribute == "g_tDetailNormal" ) hasDetailNormal = true;
				else if ( attribute == "g_tDetail2" ) hasDetail2 = true;
				else if ( attribute == "g_tDetailNormal2" ) hasDetailNormal2 = true;
				else if ( attribute == "g_tScatterThickness" ) hasScatter = true;
				else if ( attribute == "g_tTransmittanceTint" ) { hasTransmittanceTint = true; hasScatter = true; }
				else if ( attribute == "g_tAnisoSpecDir" ) hasAniso = true;
				else if ( attribute == "g_tIridescenceRamp" ) hasIridescence = true;
				else if ( attribute == "g_tEmissive2" ) hasEmissive2 = true;
				else if ( attribute == "g_tEmissiveMultiply2" ) hasEmissiveMultiply2 = true;
			}
		}

		if ( !bound.Contains( "g_tNormal" ) )
			material.Set( "g_tNormal", FlatNormal );
		if ( !bound.Contains( "g_tDetail" ) )
			material.Set( "g_tDetail", SolidTexture( 0.5f ) );
		if ( !bound.Contains( "g_tDetail2" ) )
			material.Set( "g_tDetail2", SolidTexture( 0.5f ) );
		if ( !bound.Contains( "g_tDetailNormal" ) )
			material.Set( "g_tDetailNormal", FlatNormal );
		if ( !bound.Contains( "g_tDetailNormal2" ) )
			material.Set( "g_tDetailNormal2", FlatNormal );
		if ( !bound.Contains( "g_tGloss" ) || (mat.HasCBuf && shaderProfile?.FixedGloss0 == true && !shaderProfile.TextureSlots.ContainsValue( "g_tGloss" )) )
			material.Set( "g_tGloss", SolidTexture( isPuddleDecal ? 0.90f : (mat.HasCBuf ? mat.PerfGloss0 : 0.35f) ) );
		if ( !bound.Contains( "g_tSpecular" ) || (mat.HasCBuf && shaderProfile?.FixedSpecular0 == true && !shaderProfile.TextureSlots.ContainsValue( "g_tSpecular" )) )
			material.Set( "g_tSpecular", SolidSrgbColorTexture( mat.HasCBuf ? mat.PerfSpecColor0 : new Vector3( 0.04f ) ) );
		if ( !bound.Contains( "g_tEmissive" ) )
			material.Set( "g_tEmissive", Texture.Black );
		if ( !bound.Contains( "g_tEmissive2" ) )
			material.Set( "g_tEmissive2", Texture.Black );
		if ( !bound.Contains( "g_tEmissiveMultiply" ) )
			material.Set( "g_tEmissiveMultiply", Texture.White );
		if ( !bound.Contains( "g_tEmissiveMultiply2" ) )
			material.Set( "g_tEmissiveMultiply2", Texture.White );
		if ( !bound.Contains( "g_tUvDistortion" ) )
			material.Set( "g_tUvDistortion", FlatNormal );
		if ( !bound.Contains( "g_tUvDistortion2" ) )
			material.Set( "g_tUvDistortion2", FlatNormal );
		if ( !bound.Contains( "g_tScatterThickness" ) )
			material.Set( "g_tScatterThickness", Texture.White );
		if ( !bound.Contains( "g_tTransmittanceTint" ) )
			material.Set( "g_tTransmittanceTint", Texture.White );
		if ( !bound.Contains( "g_tAnisoSpecDir" ) )
			material.Set( "g_tAnisoSpecDir", FlatNormal );
		if ( !bound.Contains( "g_tIridescenceRamp" ) )
			material.Set( "g_tIridescenceRamp", Texture.White );
		foreach ( var attribute in new[] { "g_tColor", "g_tOcclusion", "g_tCavity", "g_tOpacity", "g_tOpacity2", "g_tBlendMod" } )
		{
			if ( !bound.Contains( attribute ) )
				material.Set( attribute, Texture.White );
		}

		// Determine real per-vertex RGB tinting from DXIL/DXBC shader ISG1 reflection.
		var nameHasVc = resourceName.Contains( "_vc", StringComparison.OrdinalIgnoreCase )
			|| resourceName.Contains( "vert_color", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "_vc", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "vert_color", StringComparison.OrdinalIgnoreCase );
		var useVertexTint = (shaderProfile?.UsesVertexColor == true && (!hasLayer2 || shaderProfile.PixelReadsVertexRgb))
			|| (nameHasVc && !hasLayer2 && shaderProfile?.PixelHasNoVertexColor != true);

		// Z-Up slope blending for 2-layer rock/cliff blends (proven from DXIL: rocks have NO TEXCOORD3 and blend Layer 1 onto upward faces!).
		var useZUp = hasLayer2 && !isWater && mat.HasCBuf && mat.ZUpVertexAlpha > 0.001f
			&& (shaderProfile?.PixelHasNoVertexColor == true || MathF.Abs( mat.ZUpMinAngleCos - mat.ZUpMaxAngleCos ) > 1e-4f);
		if ( useZUp )
			material.Set( "g_vR5ZUpParams", new Vector4( mat.ZUpMinAngleCos, mat.ZUpMaxAngleCos, mat.ZUpVertexAlpha, shaderProfile?.PixelReadsVertexAlpha == true ? 2f : 1f ) );

		// Proven from Broken Moon rock DXIL (4B9EF30D681D36F2, C1710D4705196DE5): opaque rocks with g_tEmissive read
		// TEXCOORD3.rgb ONLY to tint rock-crack emissive (never albedo!). Multiplying albedo by that constant blue rock VC turns cliffs dark indigo.
		var emissiveOnlyVertexRgb = useVertexTint && !isBlended && !nameHasVc && bound.Contains( "g_tEmissive" )
			&& (useZUp || (hasEmissiveMultiply && (hasDetail || hasDetailNormal))
				|| mat.Name.Contains( "rock", StringComparison.OrdinalIgnoreCase )
				|| mat.Name.Contains( "cliff", StringComparison.OrdinalIgnoreCase )
				|| mat.Name.Contains( "mound", StringComparison.OrdinalIgnoreCase ));
		// Foliage/tree/wind meshes pack GPU wind sway & flutter weights into COLOR0.rgb (e.g. (253,0,0) or (0,0,255) on Storm Point kapok trees),
		// never albedo vertex tint — multiplying albedo by those channels turns whole trees pure neon red or pure neon blue!
		var isFoliageWindVc = !nameHasVc && (
			mat.Name.Contains( "foliage/", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "tree_", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "_tree", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "_wind", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "leaves", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "branch", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "bush_", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "plant_", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "fern", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "bamboo", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "palm_", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "vine", StringComparison.OrdinalIgnoreCase ));
		var albedoVertexTint = useVertexTint && !emissiveOnlyVertexRgb && !isFoliageWindVc;

		if ( hasLayer2 )
		{
			material.SetFeature( "F_R5BLEND", 1 );
			if ( !bound.Contains( "g_tR5Occlusion2" ) ) material.Set( "g_tR5Occlusion2", Texture.White );
			if ( !bound.Contains( "g_tR5Cavity2" ) ) material.Set( "g_tR5Cavity2", Texture.White );
			if ( !bound.Contains( "g_tNormal2" ) )
				material.Set( "g_tNormal2", FlatNormal );
			if ( !bound.Contains( "g_tGloss2" ) || (mat.HasCBuf && shaderProfile?.FixedGloss1 == true && !shaderProfile.TextureSlots.ContainsValue( "g_tGloss2" )) )
				material.Set( "g_tGloss2", SolidTexture( mat.HasCBuf ? mat.PerfGloss1 : 0.35f ) );
			if ( !bound.Contains( "g_tSpecular2" ) || (mat.HasCBuf && shaderProfile?.FixedSpecular1 == true && !shaderProfile.TextureSlots.ContainsValue( "g_tSpecular2" )) )
				material.Set( "g_tSpecular2", SolidSrgbColorTexture( mat.HasCBuf ? mat.PerfSpecColor1 : new Vector3( 0.04f ) ) );
			var tint2 = (mat.Layer2Tint.x + mat.Layer2Tint.y + mat.Layer2Tint.z) > 0.001f || hasEmissive2 ? mat.Layer2Tint : Vector3.One;
			material.Set( "g_vR5Tint2", new Vector4( tint2.x, tint2.y, tint2.z, 1f ) );
		}
		else if ( hasNormal2 )
		{
			// Ensure Normal2 is bound for water / dual-normal surfaces even without F_R5BLEND.
		}
		else
		{
			material.Set( "g_tNormal2", FlatNormal );
		}

		if ( hasLayer2 || hasNormal2 || hasBlendMod || albedoVertexTint )
			material.Set( "g_vR5BlendParams", new Vector4( mat.BlendTightness, hasBlendMod ? 1f : 0f, albedoVertexTint ? 1f : 0f, hasNormal2 ? 1f : 0f ) );

		var hasOpacity = bound.Contains( "g_tOpacity" );
		// Enable alpha-test cutout when GlueFlags bit 0x10 is set OR on Apex deferred color-pass (_colpass) cutout
		// materials, which clear bit 0x10 (relying on Apex's separate depth _prepass) while preserving AlphaRef (0.20..0.85).
		// Solid opaque weapons/legends/props always have AlphaRef == 0.01f and bit 0x10 cleared.
		var isEnergyDome = mat.Name.Contains( "olympus_storm_", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "rift_shield_glow", StringComparison.OrdinalIgnoreCase );
		var hasColpassAlphaTest = mat.HasCBuf && mat.AlphaRef >= 0.08f && (hasOpacity || albedoHasAlpha);
		var alphaTest = !isEnergyDome && ((mat.GlueFlags & 0x10) != 0 || hasColpassAlphaTest);
		var isWoodOrPot = mat.Name.Contains( "bark", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "trunk", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "stump", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "_pot", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "planter", StringComparison.OrdinalIgnoreCase );
		var isSolidGroundOrRock = hasLayer2 || useZUp
			|| mat.Name.Contains( "rocks/", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "rock_", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "cliff", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "boulder", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "terrain", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "dirt", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "sand", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "mud", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "gravel", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "stone", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "concrete", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "asphalt", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "veh_", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "truck", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "_wld", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "_bm", StringComparison.OrdinalIgnoreCase )
			|| (mat.Name.Contains( "ground", StringComparison.OrdinalIgnoreCase )
				&& !mat.Name.Contains( "ground_plant", StringComparison.OrdinalIgnoreCase ))
			|| (mat.Name.StartsWith( "world/", StringComparison.OrdinalIgnoreCase )
				&& !alphaTest
				&& !mat.Name.Contains( "foliage", StringComparison.OrdinalIgnoreCase )
				&& !mat.Name.Contains( "vine", StringComparison.OrdinalIgnoreCase )
				&& !mat.Name.Contains( "ivy", StringComparison.OrdinalIgnoreCase )
				&& !mat.Name.Contains( "leaf", StringComparison.OrdinalIgnoreCase )
				&& !mat.Name.Contains( "leaves", StringComparison.OrdinalIgnoreCase )
				&& !mat.Name.Contains( "fern", StringComparison.OrdinalIgnoreCase )
				&& !mat.Name.Contains( "bush", StringComparison.OrdinalIgnoreCase )
				&& !mat.Name.Contains( "flower", StringComparison.OrdinalIgnoreCase ));
		var isFoliageMat = !isWoodOrPot && !isSolidGroundOrRock && (
			resourceName.Contains( "foliage", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "foliage", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "grass", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "clover", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "flower", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "fern", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "shrub", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "bush", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "leaf", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "leaves", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "branch", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "vine", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "ivy", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "moss", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "yucca", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "garland", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "wreath", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "bougainvillea", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "hydrangea", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "evergreen", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "bamboo", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "palm", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "pine", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "tree_fir", StringComparison.OrdinalIgnoreCase )
			|| resourceName.Contains( "/trees/", StringComparison.OrdinalIgnoreCase )
			|| resourceName.Contains( "/plants/", StringComparison.OrdinalIgnoreCase ) );
		// Foliage leaves with a g_tDetail map whose g_tColor already carries the 1-bit cutout silhouette (e.g. desertlands_alien_tree_leaf_large_01/02)
		// repurpose role=5 (g_tOpacity) as a smooth grayscale detail/macro mask (~0.45 avg); multiplying it into AlphaTest punches
		// noisy pepper-dithered holes through solid leaves. Only clear g_tOpacity when hasDetail is true so foliage without g_tDetail
		// (like tree_fir_large_leaves_02 pine trees & holiday garlands, whose g_tColor is opaque and real cutout is in g_tOpacity!) stays intact.
		if ( isFoliageMat && alphaTest && !isBlended && albedoHasExplicit1BitAlpha && hasOpacity && hasDetail )
		{
			material.Set( "g_tOpacity", Texture.White );
			hasOpacity = false;
		}
		var isBreachGlass = mat.Name.Contains( "breachglass", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "breach_glass", StringComparison.OrdinalIgnoreCase )
			|| resourceName.Contains( "breachglass", StringComparison.OrdinalIgnoreCase )
			|| resourceName.Contains( "breach_glass", StringComparison.OrdinalIgnoreCase );
		if ( isBreachGlass )
		{
			// Intact breachable architectural glass (window_breachglass_base_01 / main_opaque_02 / s27_tease_window_breach_glass_01):
			// its RPak opacity & emissive maps store the damaged/cracked hologram overlays revealed only when shot/breached.
			// Render intact windows as clean, smooth, lightly-tinted glossy translucent architectural glass!
			material.Set( "g_tColor", Texture.White );
			material.Set( "g_tNormal", FlatNormal );
			material.Set( "g_tOpacity", Texture.White );
			material.Set( "g_tEmissive", Texture.Black );
			material.Set( "g_tGloss", SolidTexture( 0.90f ) );
			material.Set( "g_tSpecular", SolidSrgbColorTexture( new Vector3( 0.06f ) ) );
			material.Set( "g_tDetail", Texture.White );
			material.Set( "g_flUseColorAlpha", 0f );
			hasOpacity = false;
			isBlended = true;
			additive = false;
			alphaTest = false;
		}
		// Render all Olympus Rift / Phase Runner energy dome shells (zz_olympus_storm_base_opaque_v2, zz_olympus_storm_base,
		// aa_olympus_storm_cloud, oly_mu3_rift_shield_glow) as double-sided animated translucent plasma vortex layers so
		// their scrolling caustic opacity masks open cleanly to the sky instead of forming a solid black opaque cap.
		if ( isEnergyDome )
		{
			if ( !isBlended )
				isBlended = true;
			alphaTest = false;
			material.SetFeature( "F_DOUBLE_SIDED", 1 );
		}
		if ( isBlended )
		{
			material.SetFeature( additive ? "F_ADDITIVE" : "F_TRANSLUCENT", 1 );
			material.Set( "g_bR2Additive", additive );
			if ( !hasOpacity && !isBreachGlass )
				material.Set( "g_flUseColorAlpha", 1f );
		}
		else if ( alphaTest )
		{
			material.SetFeature( "F_ALPHA_TEST", 1 );
			if ( !hasOpacity || albedoHasExplicit1BitAlpha )
				material.Set( "g_flUseColorAlpha", 1f );
		}

		var atmosphere = isBlended && (IsAtmosphereEffectCardName( resourceName ) || IsAtmosphereEffectCardName( mat.Name ));
		if ( isBlended && (resourceName.Contains( "holo_map_grid", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "holo_map_grid", StringComparison.OrdinalIgnoreCase )
			|| (atmosphere && !bound.Contains( "g_tColor" ) && !bound.Contains( "g_tEmissive" ) && !hasOpacity)) )
		{
			_effectCards[material.Name] = true;
			material.Set( "g_flR2Hidden", 1f );
		}

		// A deferred surface may write material data without sampling any lights.
		var hasSurfaceMaps = bound.Contains( "g_tNormal" ) || bound.Contains( "g_tGloss" ) || bound.Contains( "g_tSpecular" );
		if ( atmosphere || (!hasSurfaceMaps && shaderProfile is { HasReflectedTextures: true, HasLightingInputs: false }) )
			material.Set( "g_flR2Unlit", 1f );

		// Apex HDR sky domes (BC6H format 10/11) and unlit vista/sky cloud cards carry GlueFlags bit 0x10000000
		// with no normal/gloss/specular PBR maps — render them unlit and exempt from world distance fog!
		var isHdrSkyOrCloud = (slots.Count > 0 && slots[0].Layout.SourceFormat is 10 or 11)
			|| ((mat.GlueFlags & 0x10000000u) != 0 && !bound.Contains( "g_tNormal" ) && !bound.Contains( "g_tGloss" ) && !bound.Contains( "g_tSpecular" ));
		if ( isHdrSkyOrCloud && !atmosphere )
		{
			material.Set( "g_flR2Unlit", 1f );
			material.Set( "g_bFogEnabled", false );
		}

		if ( (rasterizer & 0b110) == 0b010 )
			material.SetFeature( "F_DOUBLE_SIDED", 1 );
		var isLavaOrWaterSurface = isWater
			|| mat.Name.Contains( "lava", StringComparison.OrdinalIgnoreCase )
			|| resourceName.Contains( "lava", StringComparison.OrdinalIgnoreCase );
		var isDecalName = isPuddleDecal
			|| mat.Name.StartsWith( "decals/", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "/decal/", StringComparison.OrdinalIgnoreCase )
			|| mat.Name.Contains( "_decal", StringComparison.OrdinalIgnoreCase );
		if ( !isLavaOrWaterSurface && ((rasterizer & 0x10) != 0 || (mat.GlueFlags & 1) != 0 || isDecalName) )
			material.SetFeature( "F_R2DECAL", 1 );
		if ( isPuddleDecal && isBlended )
			material.Set( "g_flR5ExtraMode", 1f );

		// Apply real Apex CBufUberStatic constants (albedo tint, opacity, alpha ref, emissive tint, edge/distance fades, UV transforms & distortion).
		if ( mat.HasCBuf )
		{
			var opacity = (isBlended || alphaTest) ? (isBreachGlass ? 0.30f : mat.Opacity) : 1f;
			var hasColorAlbedo = bound.Contains( "g_tColor" );
			var tint = isBreachGlass
				? new Vector3( 0.14f, 0.24f, 0.30f )
				: ((mat.AlbedoTint.x + mat.AlbedoTint.y + mat.AlbedoTint.z) > 0.001f || bound.Contains( "g_tEmissive" ) || !hasColorAlbedo
					? mat.AlbedoTint : Vector3.One);
			material.Set( "g_vR2AlbedoTint", new Vector4( tint.x, tint.y, tint.z, opacity ) );
			material.Set( "g_flR2AlphaReference", alphaTest && mat.AlphaRef <= 0.01f ? 0.45f : mat.AlphaRef );

			var uv0 = mat.UvChannels[0];
			// Cutout cards carry an atlas UV. Tiny world projection scales belong to
			// detail maps and would sample a near-constant patch of the alpha mask.
			if ( alphaTest && !hasLayer2 && uv0.IsWorldProjected )
				uv0 = UvChannelData.Identity;
			var uv1 = mat.UvChannels[1];
			var uv2 = mat.UvChannels[2];
			var uv3 = mat.UvChannels[3];
			var uv4 = mat.UvChannels[4];

			var isBlend2Trans = isBlended && !additive && !hasLayer2 && hasExplicitBlendMod && !isWater;
			var ledPanel = isBlended && hasOpacity && hasEmissiveMultiply &&
				MathF.Max( MathF.Abs( uv0.RotScale.x ), MathF.Abs( uv0.RotScale.w ) ) >= 8f &&
				slots.Any( s => s.Attr == "g_tOpacity" && s.Layout.Width >= 2048 );
			if ( isEnergyDome )
			{
				// Phase Runner / Olympus Rift energy dome shells (effects/zz_olympus_storm_base*, aa_olympus_storm_cloud, rift_shield_glow):
				// scroll plasma color/opacity/emissive on uv0, stretched radial filament streaks on uv1, and dual flow distortion on uv2/uv3!
				material.Set( "g_flR2Unlit", 1f );
				var scrollBoost = mat.Name.Contains( "_opaque", StringComparison.OrdinalIgnoreCase ) ? 3.5f : 1f;
				material.Set( "g_vR2UvRotScale", uv0.RotScale );
				material.Set( "g_vR2UvTranslate", new Vector3( uv0.Translate.x * scrollBoost, uv0.Translate.y * scrollBoost, uv0.IsScrolling ? 1f : 0f ) );
				material.Set( "g_vR5EmissiveUvRotScale", uv0.RotScale );
				material.Set( "g_vR5EmissiveUvTranslate", new Vector4( uv0.Translate.x * scrollBoost, uv0.Translate.y * scrollBoost, uv0.IsScrolling ? 1f : 0f, 2f ) );
				var emMulUv = uv1.IsNonIdentity ? uv1 : uv0;
				material.Set( "g_vR5Uv2RotScale", emMulUv.RotScale );
				material.Set( "g_vR5Uv2Translate", new Vector4( emMulUv.Translate.x * scrollBoost, emMulUv.Translate.y * scrollBoost, emMulUv.IsScrolling ? 1f : 0f, hasEmissiveMultiply ? 1f : 0f ) );
				var distUv = uv2.IsNonIdentity ? uv2 : emMulUv;
				material.Set( "g_vR5UvModRotScale", distUv.RotScale );
				material.Set( "g_vR5UvModTranslate", new Vector4( distUv.Translate.x * scrollBoost, distUv.Translate.y * scrollBoost, distUv.IsScrolling ? 1f : 0f, 0f ) );
			}
			else if ( ledPanel )
			{
				// Proven from holo_skull_01_ps.asm DXIL:
				// - uv0 (48x48) drives g_tEmissiveMultiply (64x64 LED diode lattice) & g_tColor
				// - uv1 (2x1 scroll 0.01) drives g_tEmissive (512x1024 Jumbotron graphic) on TEXCOORD1 (i.Uv2)!
				// - uv2 (2x0.1 scroll 0,0.05) drives g_tUvDistortion on TEXCOORD1 (i.Uv2)
				// - raw i.Uv (UV0) drives g_tOpacity (4096x4096 cracked mask)
				material.Set( "g_flR5LedPanel", shaderProfile?.PixelReadsUv2 == true ? 2f : 1f );
				material.Set( "g_flR2Unlit", 1f );
			}

			// Wildcard virtual stadium holographic skybox projection domes (proven from DXIL 682186007FF17C44 & 3EBC8CB7DA471913):
			// - BG (682186007FF17C44): opaque projection screen backing; uv0 -> UvDistortion, uv1 + dist -> Emissive, uv3 (57.8x20) -> EmissiveMultiply, raw i.Uv -> Color.
			// - Logo (3EBC8CB7DA471913): translucent logo overlay over BG; uv0 + dist -> Color/Normal/Emissive, uv2 -> UvDistortion, uv3 (200x100) -> EmissiveMultiply, uv4 (200x100) -> Detail.
			var isStadiumBg = isStadiumBgMat && !isEnergyDome && !isWater && !hasLayer2 && !ledPanel
				&& hasEmissiveMultiply && hasUvDistortion;
			var isStadiumLogo = isBlended && !isEnergyDome && !isWater && !hasLayer2 && !ledPanel && !isStadiumBg
				&& hasOpacity && hasEmissiveMultiply && hasUvDistortion
				&& (mat.ShaderSetGuid == 0x3EBC8CB7DA471913UL
					|| (shaderProfile?.PixelReadsUv2 == true && uv2.IsNonIdentity && uv3.IsNonIdentity));
			// Opaque virtual stadium scrolling sponsor banners & static glitch screens (proven from DXIL C0E08C59F0852F02 & 26207609EF4DCFA1 / 944D2F041ED52FA7):
			// albedo/normal/gloss/emissiveMultiply stay on raw i.Uv while uv0 scrolls Emissive and uv1 scrolls UvDistortion!
			var isScrollingScreenBanner = !isBlended && !isEnergyDome && !isWater && !hasLayer2
				&& bound.Contains( "g_tEmissive" ) && hasUvDistortion
				&& (mat.ShaderSetGuid is 0xC0E08C59F0852F02UL or 0x26207609EF4DCFA1UL or 0x944D2F041ED52FA7UL
					|| mat.Name.Contains( "virtual_stadium_screens", StringComparison.OrdinalIgnoreCase ));

			// Opaque high-tile RGB LED billboards (e.g. E-District district_sign_lifestyle_hirise_cmn_vert_1x4_01..05,
			// DXIL A6996DCE03602725): g_tEmissive is a 64x64 RGB diode lattice tiled 500x500 by uv0 while g_tEmissiveMultiply
			// carries the 1024x1024 advertisement poster on static 1:1 mesh UVs!
			var opaqueLedScreen = !isBlended && !isEnergyDome && !isWater && !hasLayer2 && !ledPanel
				&& bound.Contains( "g_tEmissive" ) && hasEmissiveMultiply
				&& MathF.Max( MathF.Abs( uv0.RotScale.x ), MathF.Abs( uv0.RotScale.w ) ) >= 16f
				&& slots.Any( s => s.Attr == "g_tEmissive" && s.Layout.Width <= 128 )
				&& slots.Any( s => s.Attr == "g_tEmissiveMultiply" && s.Layout.Width >= 256 );
			if ( opaqueLedScreen )
			{
				material.Set( "g_flR5LedPanel", 1f );
				material.Set( "g_flR2Unlit", 1f );
			}

			// Opaque weapons/props & E-District neon signs with scrolling or rotated UV0 + Emissive/EmissiveMultiply
			// (e.g. Wraith Kunai, district_store_neon_signs_*, district_galleria_signs_*, district_sign_chickenbique_01):
			// keep albedo/normal/emissive/opacity on static mesh UVs (never world-project or scroll the sign face!)
			// and drive EmissiveMultiply & UvDistortion with uv0/uv1!
			var weaponEmissiveScroll = !isBlended && !isEnergyDome && !isWater && !hasLayer2 && !isScrollingScreenBanner && !opaqueLedScreen
				&& bound.Contains( "g_tEmissive" )
				&& ((hasEmissiveMultiply && (uv0.IsScrolling || uv1.IsScrolling || (!hasDetail && !hasDetailNormal && uv0.IsNonIdentity && !uv1.IsNonIdentity)))
					|| (!uv0.IsWorldProjected && (uv0.IsScrolling || uv1.IsScrolling)));
			// Translucent holo/orb materials (e.g. Karambit/Raptor's Claw holo D9AEF6663030E187):
			// albedo & emissive stay on raw mesh UVs while uv0 scrolls opacityMultiply and uv1 scrolls emissiveMultiply!
			var holoOpacityScroll = isBlended && !isEnergyDome && !isWater && !hasLayer2 && !isBlend2Trans && !ledPanel && !isStadiumBg && !isStadiumLogo
				&& hasOpacity && hasEmissiveMultiply && !uv0.IsWorldProjected && (uv0.IsScrolling || uv1.IsScrolling);

			static float UvMag( UvChannelData c ) => MathF.Max(
				MathF.Sqrt( c.RotScale.x * c.RotScale.x + c.RotScale.y * c.RotScale.y ),
				MathF.Sqrt( c.RotScale.z * c.RotScale.z + c.RotScale.w * c.RotScale.w ) );

			float uv0Proj = 0f, uv2Proj = 0f, uvModProj = 0f;
			var readsVertAlpha = shaderProfile is null || shaderProfile.PixelReadsVertexAlpha;
			// On 2-layer water (e.g. divided_water_*_bm), vertex alpha drives Layer 0 water -> Layer 1 foam blend, NOT opacity!
			float vertAlphaMode = isBlend2Trans ? 2f : (isBlended && readsVertAlpha && !hasLayer2 && !isStadiumLogo ? 1f : 0f);
			// Proven from Apex DXIL (waterpool_04_ps.asm L1572-1634):
			// cb0[24].x & 2 == 0 -> 2x Multiply (mode=2), != 0 -> Overlay (mode=1).
			// Foliage detail maps (e.g. desertlands_alien_tree_leaf_large_01/02, range 0.78..1.00) are 1x macro albedo
			// multipliers (mode=3); applying Overlay to a 0.87 white map blasts leaves 4x overbright into neon cyan-white!
			float detail0Mode = hasDetail ? (isFoliageMat ? 3f : ((mat.UberFeatureFlags & 2u) != 0 ? 1f : 2f)) : 0f;
			float detail1Mode = hasDetail2 ? (isFoliageMat ? 3f : ((mat.UberFeatureFlags & 4u) != 0 ? 1f : 2f)) : 0f;
			var detail0Uv = UvChannelData.Identity;
			var detail1Uv = UvChannelData.Identity;
			float customOpacityUvMode = 0f;

			// Exact DXIL-proven World's Edge skybox FX & lava shader routing:
			// - aurora1_ps.asm (Additive): albedo + uvDistortion on uv0, opacityMultiply on uv1 + dist
			// - smoke_ps.asm (Translucent): uvDistortion on uv1, albedo + opacityMultiply on uv0 + dist (zero vertical opacity wrap!)
			// - erupt_fire_ps.asm: albedo static on raw i.Uv, opacityMultiply scrolling on uv0
			// - lava_v3_ps.asm: 2-layer lava (uv0 -> L0/L1/BlendMod/Emissive, 15x uv -> Detail/DetailNormal, 0.2x uv -> EmissiveMultiply+dist, 0.1x uv -> UvDistortion)
			// - lava_flow_ps.asm: single-layer blend2trans lava (uv1+dist -> Color/Normal/Emissive, uv2 -> EmissiveMultiply+UvDistortion)
			var isAuroraFx = additive && !isEnergyDome && !isWater && !hasLayer2 && !isBlend2Trans && !ledPanel && !isStadiumBg && !isStadiumLogo
				&& hasOpacity && hasUvDistortion && !bound.Contains( "g_tEmissive" ) && !uv0.IsWorldProjected && uv0.IsScrolling && uv1.IsScrolling;
			var isSmokeFx = isBlended && !additive && !isEnergyDome && !isWater && !hasLayer2 && !isBlend2Trans && !ledPanel && !isStadiumBg && !isStadiumLogo
				&& hasOpacity && hasUvDistortion && !bound.Contains( "g_tEmissive" ) && !uv0.IsWorldProjected && uv0.IsScrolling && uv1.IsScrolling;
			var isEruptFireFx = isBlended && !isEnergyDome && !isWater && !hasLayer2 && !isBlend2Trans && !ledPanel && !isStadiumBg && !isStadiumLogo
				&& hasOpacity && !hasUvDistortion && !bound.Contains( "g_tEmissive" ) && !hasEmissiveMultiply && !uv0.IsWorldProjected && uv0.IsScrolling && !uv1.IsNonIdentity;
			var isLava2Layer = !isWater && !useZUp && bound.Contains( "g_tEmissive" ) && hasEmissiveMultiply && hasUvDistortion && !uv0.IsWorldProjected
				&& (hasLayer2 || (isBlend2Trans && hasDetail && UvMag( uv1 ) >= 4f));
			var isLavaFlowTrans = isBlend2Trans && !isLava2Layer && bound.Contains( "g_tEmissive" ) && hasEmissiveMultiply && hasUvDistortion && uv0.IsScrolling && uv1.IsScrolling;

			// Newly reversed DXIL shader routing from 520-shader corpus:
			// - 87C56A3BF834F0EB (152 Epic/Reactive weapon skins): static UV0 base/emMul; Emissive on UV2 (uv0 + dist1(uv1 on UV2) + dist2(uv2 on UV0))
			// - 71843C9E5F5DEC6C (82 Sentinel charged skins): static UV0 base/emissive; EmissiveMultiply (uv0) distorted by UvDistortion2 (uv1)
			// - 1AF622755FA4A551 (dual-distort flames/shields): uvDistortion (uv1) + uvDistortion2 (uv0) distort albedo/opacity/emissive/emMul
			// - 8F48787B3863650C (92 plant_clover foliage): uvDistortion (uv1) + uvDistortion2 (uv2) animate albedo/normal/gloss/ao
			// - E838C5DEEFE64BDE (melee smear trails): static UV0 albedo/opacity/dist; Emissive on uv0 + dist; EmissiveMultiply on uv1
			// - 07C8454F9C92A1EA (swordswipe / phase tunnel): UvDistortion2 (uv3) distorts albedo (uv0), opacity (uv2), emMul (uv0); Emissive on uv1
			// - 780BFBE52A8BDEC9 (energy discs): albedo=uv0, emissive=uv1, detail=uv2, emMul=uv3, opacity=UV0 + depthBuffer
			var isEpicReactiveWeapon = shaderSetGuid == 0x87C56A3BF834F0EBUL && hasUvDistortion && hasUvDistortion2 && bound.Contains( "g_tEmissive" );
			var isSentinelCharged = shaderSetGuid == 0x71843C9E5F5DEC6CUL && hasUvDistortion2 && hasEmissiveMultiply;
			var isDualDistortFlame = shaderSetGuid == 0x1AF622755FA4A551UL && hasUvDistortion && hasUvDistortion2;
			var isCloverDualDistort = shaderSetGuid == 0x8F48787B3863650CUL && hasUvDistortion && hasUvDistortion2;
			var isMeleeSmear = shaderSetGuid == 0xE838C5DEEFE64BDEUL && bound.Contains( "g_tEmissive" );
			var isSwordSwipe = shaderSetGuid == 0x07C8454F9C92A1EAUL && hasUvDistortion2;
			var isEnergyDisc = shaderSetGuid == 0x780BFBE52A8BDEC9UL && bound.Contains( "g_tEmissive" );
			var dist2Uv = UvChannelData.Identity;
			var dist2Mode = 0f;
			var emissiveOnUv2 = false;
			var dist2Configured = false;

			if ( isEpicReactiveWeapon )
			{
				emissiveOnUv2 = true;
				dist2Configured = true;
				dist2Uv = uv2;
				material.Set( "g_vR5EmissiveUvRotScale", uv0.RotScale );
				material.Set( "g_vR5EmissiveUvTranslate", new Vector4( uv0.Translate.x, uv0.Translate.y, uv0.IsScrolling ? 1f : 0f, 2f ) );
				material.Set( "g_vR5UvModRotScale", uv1.RotScale );
				material.Set( "g_vR5UvModTranslate", new Vector4( uv1.Translate.x, uv1.Translate.y, uv1.IsScrolling ? 1f : 0f, 0f ) );
				material.Set( "g_vR5Uv2RotScale", new Vector4( 1f, 0f, 0f, 1f ) );
				material.Set( "g_vR5Uv2Translate", new Vector4( 0f, 0f, 0f, hasEmissiveMultiply ? 1f : 0f ) );
			}
			else if ( isSentinelCharged )
			{
				dist2Configured = true;
				dist2Mode = 1f;
				dist2Uv = uv1;
				material.Set( "g_vR5Uv2RotScale", uv0.RotScale );
				material.Set( "g_vR5Uv2Translate", new Vector4( uv0.Translate.x, uv0.Translate.y, uv0.IsScrolling ? 1f : 0f, 1f ) );
			}
			else if ( isDualDistortFlame )
			{
				dist2Configured = true;
				dist2Uv = uv0;
				material.Set( "g_vR5UvModRotScale", uv1.RotScale );
				material.Set( "g_vR5UvModTranslate", new Vector4( uv1.Translate.x, uv1.Translate.y, uv1.IsScrolling ? 1f : 0f, 0f ) );
				material.Set( "g_vR5EmissiveUvRotScale", new Vector4( 1f, 0f, 0f, 1f ) );
				material.Set( "g_vR5EmissiveUvTranslate", new Vector4( 0f, 0f, 0f, 2f ) );
				material.Set( "g_vR5Uv2RotScale", new Vector4( 1f, 0f, 0f, 1f ) );
				material.Set( "g_vR5Uv2Translate", new Vector4( 0f, 0f, 0f, hasEmissiveMultiply ? 1f : 0f ) );
				customOpacityUvMode = 4f;
			}
			else if ( isCloverDualDistort )
			{
				dist2Configured = true;
				dist2Mode = 2f;
				dist2Uv = uv2;
				material.Set( "g_vR5UvModRotScale", uv1.RotScale );
				material.Set( "g_vR5UvModTranslate", new Vector4( uv1.Translate.x, uv1.Translate.y, uv1.IsScrolling ? 1f : 0f, 0f ) );
			}
			else if ( isMeleeSmear )
			{
				material.Set( "g_vR5EmissiveUvRotScale", uv0.RotScale );
				material.Set( "g_vR5EmissiveUvTranslate", new Vector4( uv0.Translate.x, uv0.Translate.y, uv0.IsScrolling ? 1f : 0f, 2f ) );
				material.Set( "g_vR5Uv2RotScale", uv1.RotScale );
				material.Set( "g_vR5Uv2Translate", new Vector4( uv1.Translate.x, uv1.Translate.y, uv1.IsScrolling ? 1f : 0f, hasEmissiveMultiply ? 1f : 0f ) );
			}
			else if ( isSwordSwipe )
			{
				dist2Configured = true;
				dist2Uv = uv3;
				material.Set( "g_vR2UvRotScale", uv0.RotScale );
				material.Set( "g_vR2UvTranslate", new Vector3( uv0.Translate.x, uv0.Translate.y, uv0.IsScrolling ? 1f : 0f ) );
				material.Set( "g_vR5EmissiveUvRotScale", uv1.RotScale );
				material.Set( "g_vR5EmissiveUvTranslate", new Vector4( uv1.Translate.x, uv1.Translate.y, uv1.IsScrolling ? 1f : 0f, 2f ) );
				material.Set( "g_vR5Uv2RotScale", uv0.RotScale );
				material.Set( "g_vR5Uv2Translate", new Vector4( uv0.Translate.x, uv0.Translate.y, uv0.IsScrolling ? 1f : 0f, hasEmissiveMultiply ? 1f : 0f ) );
				customOpacityUvMode = 1f;
				detail0Uv = uv2;
				detail0Mode = 0f;
			}
			else if ( isEnergyDisc )
			{
				material.Set( "g_vR2UvRotScale", uv0.RotScale );
				material.Set( "g_vR2UvTranslate", new Vector3( uv0.Translate.x, uv0.Translate.y, uv0.IsScrolling ? 1f : 0f ) );
				material.Set( "g_vR5EmissiveUvRotScale", uv1.RotScale );
				material.Set( "g_vR5EmissiveUvTranslate", new Vector4( uv1.Translate.x, uv1.Translate.y, uv1.IsScrolling ? 1f : 0f, 1f ) );
				detail0Uv = uv2;
				material.Set( "g_vR5Uv2RotScale", uv3.RotScale );
				material.Set( "g_vR5Uv2Translate", new Vector4( uv3.Translate.x, uv3.Translate.y, uv3.IsScrolling ? 1f : 0f, hasEmissiveMultiply ? 1f : 0f ) );
			}
			else if ( isEnergyDome )
			{
				// Phase Runner / Olympus Rift energy dome shells (effects/zz_olympus_storm_base*, aa_olympus_storm_cloud, rift_shield_glow):
				// R5EmissiveUvTranslate.w = 2f + customOpacityUvMode = 4f applies live flow distortion across Color, Opacity, Emissive & EmissiveMultiply;
				// vertex-alpha dissolve erodes the caustic mask into ragged swirling vortex tendrils opening to the sky at the top!
				material.Set( "g_flR2Unlit", 1f );
				var scrollBoost = mat.Name.Contains( "_opaque", StringComparison.OrdinalIgnoreCase ) ? 3.5f : 1f;
				material.Set( "g_vR2UvRotScale", uv0.RotScale );
				material.Set( "g_vR2UvTranslate", new Vector3( uv0.Translate.x * scrollBoost, uv0.Translate.y * scrollBoost, uv0.IsScrolling ? 1f : 0f ) );
				material.Set( "g_vR5EmissiveUvRotScale", uv0.RotScale );
				material.Set( "g_vR5EmissiveUvTranslate", new Vector4( uv0.Translate.x * scrollBoost, uv0.Translate.y * scrollBoost, uv0.IsScrolling ? 1f : 0f, 2f ) );
				var emMulUv = uv1.IsNonIdentity ? uv1 : uv0;
				material.Set( "g_vR5Uv2RotScale", emMulUv.RotScale );
				material.Set( "g_vR5Uv2Translate", new Vector4( emMulUv.Translate.x * scrollBoost, emMulUv.Translate.y * scrollBoost, emMulUv.IsScrolling ? 1f : 0f, hasEmissiveMultiply ? 1f : 0f ) );
				var distUv = uv2.IsNonIdentity ? uv2 : emMulUv;
				material.Set( "g_vR5UvModRotScale", distUv.RotScale );
				material.Set( "g_vR5UvModTranslate", new Vector4( distUv.Translate.x * scrollBoost, distUv.Translate.y * scrollBoost, distUv.IsScrolling ? 1f : 0f, 0f ) );
				if ( hasOpacity )
					customOpacityUvMode = 4f;
				if ( hasUvDistortion2 && uv3.IsNonIdentity )
				{
					dist2Uv = new UvChannelData
					{
						RotScale = uv3.RotScale,
						Translate = uv3.Translate * scrollBoost,
						IsScrolling = uv3.IsScrolling,
						IsWorldProjected = uv3.IsWorldProjected,
						IsNonIdentity = true,
					};
					dist2Configured = true;
				}
				if ( mat.Name.Contains( "olympus_storm_base", StringComparison.OrdinalIgnoreCase ) )
				{
					// Sharp swirling plasma erosion driven by dome vertex alpha (torn vortex canopy opening onto the sky!)
					material.Set( "g_flR5AlphaDissolve", 0.72f );
					vertAlphaMode = 0f;
				}
				else
				{
					vertAlphaMode = 1f;
				}
			}
			else if ( ledPanel )
			{
				// High-tile LED Jumbotron (e.g. Thunderdome skull holo_skull_01_ps.asm):
				// uv0 = 48x48 diode grid -> g_tEmissiveMultiply (R5Uv2) & g_tColor (R2Uv)
				// uv1 = Jumbotron graphic transform/scroll -> g_tEmissive (R5EmissiveUv)
				// uv2 = vertical wave distortion -> g_tUvDistortion (R5UvMod)
				material.Set( "g_vR2UvRotScale", uv0.RotScale );
				material.Set( "g_vR2UvTranslate", new Vector3( uv0.Translate.x, uv0.Translate.y, uv0.IsScrolling ? 1f : 0f ) );
				material.Set( "g_vR5Uv2RotScale", uv0.RotScale );
				material.Set( "g_vR5Uv2Translate", new Vector4( uv0.Translate.x, uv0.Translate.y, uv0.IsScrolling ? 1f : 0f, 1f ) );
				material.Set( "g_vR5EmissiveUvRotScale", uv1.RotScale );
				material.Set( "g_vR5EmissiveUvTranslate", new Vector4( uv1.Translate.x, uv1.Translate.y, uv1.IsScrolling ? 1f : 0f, 1f ) );
				if ( uv2.IsNonIdentity )
				{
					material.Set( "g_vR5UvModRotScale", uv2.RotScale );
					material.Set( "g_vR5UvModTranslate", new Vector4( uv2.Translate.x, uv2.Translate.y, uv2.IsScrolling ? 1f : 0f, 0f ) );
				}
			}
			else if ( isStadiumBg )
			{
				// Wildcard skybox hex dome BG (DXIL 682186007FF17C44):
				// Solid opaque projection screen backing: uv0 = UvDistortion (4x4, sc 0,-0.2), uv1 = Emissive (sc -0.015,0) + dist, uv3 = EmissiveMultiply (57.8x20).
				// Hold the prop_uvanim wipe curtain at solid 1.0 (Texture.White) so the screen never scrolls transparent and never leaks background vista geometry.
				material.Set( "g_tOpacity", Texture.White );
				material.Set( "g_vR5UvModRotScale", uv0.RotScale );
				material.Set( "g_vR5UvModTranslate", new Vector4( uv0.Translate.x, uv0.Translate.y, uv0.IsScrolling ? 1f : 0f, 0f ) );
				material.Set( "g_vR5EmissiveUvRotScale", uv1.RotScale );
				material.Set( "g_vR5EmissiveUvTranslate", new Vector4( uv1.Translate.x, uv1.Translate.y, uv1.IsScrolling ? 1f : 0f, 1f ) );
				material.Set( "g_vR5Uv2RotScale", uv3.RotScale );
				material.Set( "g_vR5Uv2Translate", new Vector4( uv3.Translate.x, uv3.Translate.y, uv3.IsScrolling ? 1f : 0f, 1f ) );
				material.Set( "g_bFogEnabled", false );
			}
			else if ( isStadiumLogo )
			{
				// Wildcard skybox hex dome Logo (DXIL 3EBC8CB7DA471913):
				// uv0 + dist = Color/Normal/Emissive (sc -0.0086,0), uv2 = UvDistortion (4x4, sc 0,-0.2), uv3 = EmissiveMultiply (200x100), uv4 = Detail (200x100).
				// Hold the prop_uvanim wipe curtain at solid 1.0 (Texture.White) so g_tColor.a drives the crisp logo silhouette cleanly without periodic wipe-outs.
				material.Set( "g_tOpacity", Texture.White );
				material.Set( "g_flUseColorAlpha", 1f );
				detail0Uv = uv4.IsNonIdentity ? uv4 : uv3;
				material.Set( "g_vR2UvRotScale", uv0.RotScale );
				material.Set( "g_vR2UvTranslate", new Vector3( uv0.Translate.x, uv0.Translate.y, uv0.IsScrolling ? 1f : 0f ) );
				material.Set( "g_vR5EmissiveUvRotScale", uv0.RotScale );
				material.Set( "g_vR5EmissiveUvTranslate", new Vector4( uv0.Translate.x, uv0.Translate.y, uv0.IsScrolling ? 1f : 0f, 2f ) );
				material.Set( "g_vR5UvModRotScale", uv2.RotScale );
				material.Set( "g_vR5UvModTranslate", new Vector4( uv2.Translate.x, uv2.Translate.y, uv2.IsScrolling ? 1f : 0f, 0f ) );
				material.Set( "g_vR5Uv2RotScale", uv3.RotScale );
				material.Set( "g_vR5Uv2Translate", new Vector4( uv3.Translate.x, uv3.Translate.y, uv3.IsScrolling ? 1f : 0f, 1f ) );
				material.Set( "g_bFogEnabled", false );
			}
			else if ( isScrollingScreenBanner )
			{
				// Virtual stadium scrolling sponsor rings & glitch screens (DXIL C0E08C59F0852F02 & 26207609EF4DCFA1 / 944D2F041ED52FA7):
				// raw i.Uv drives albedo/normal/gloss/emissiveMultiply; uv0 drives scrolling Emissive; uv1 drives UvDistortion!
				material.Set( "g_vR5EmissiveUvRotScale", uv0.RotScale );
				material.Set( "g_vR5EmissiveUvTranslate", new Vector4( uv0.Translate.x, uv0.Translate.y, uv0.IsScrolling ? 1f : 0f, 1f ) );
				material.Set( "g_vR5Uv2RotScale", new Vector4( 1, 0, 0, 1 ) );
				material.Set( "g_vR5Uv2Translate", new Vector4( 0, 0, 0, hasEmissiveMultiply ? 1f : 0f ) );
				var distUv = uv1.IsNonIdentity ? uv1 : uv0;
				material.Set( "g_vR5UvModRotScale", distUv.RotScale );
				material.Set( "g_vR5UvModTranslate", new Vector4( distUv.Translate.x, distUv.Translate.y, distUv.IsScrolling ? 1f : 0f, 0f ) );
			}
			else if ( isAuroraFx )
			{
				// World's Edge skybox aurora/lava-cloud FX (aurora1_ps.asm):
				// albedo + uvDistortion on uv0; opacityMultiply on uv1 + dist!
				customOpacityUvMode = 3f;
				material.Set( "g_vR2UvRotScale", uv0.RotScale );
				material.Set( "g_vR2UvTranslate", new Vector3( uv0.Translate.x, uv0.Translate.y, uv0.IsScrolling ? 1f : 0f ) );
				material.Set( "g_vR5UvModRotScale", uv0.RotScale );
				material.Set( "g_vR5UvModTranslate", new Vector4( uv0.Translate.x, uv0.Translate.y, uv0.IsScrolling ? 1f : 0f, 0f ) );
				material.Set( "g_vR5Uv2RotScale", uv1.RotScale );
				material.Set( "g_vR5Uv2Translate", new Vector4( uv1.Translate.x, uv1.Translate.y, uv1.IsScrolling ? 1f : 0f, 0f ) );
			}
			else if ( isSmokeFx )
			{
				// World's Edge volcano smoke plume (desertlands_mu5_smoke DXIL):
				// uv1 drives uvDistortion (tiny ripple), while uv0 + dist (horizontal-only scroll!) drives BOTH albedo & opacity!
				customOpacityUvMode = 4f;
				material.Set( "g_vR2UvRotScale", uv0.RotScale );
				material.Set( "g_vR2UvTranslate", new Vector3( uv0.Translate.x, uv0.Translate.y, uv0.IsScrolling ? 1f : 0f ) );
				material.Set( "g_vR5UvModRotScale", uv1.RotScale );
				material.Set( "g_vR5UvModTranslate", new Vector4( uv1.Translate.x, uv1.Translate.y, uv1.IsScrolling ? 1f : 0f, 0f ) );
			}
			else if ( isEruptFireFx )
			{
				// World's Edge volcano erupt fire (erupt_fire_ps.asm):
				// albedo stays static on raw i.Uv (preserving volcano silhouette), while opacityMultiply scrolls on uv0!
				customOpacityUvMode = 1f;
				detail0Uv = uv0;
				detail0Mode = 0f;
			}
			else if ( isLava2Layer )
			{
				// World's Edge 2-layer scrolling lava (lava_v3_ps.asm):
				// uv0 -> L0/L1 Color/Normal/Gloss/BlendMod/Emissive, high-tile (15x) channel -> Detail/DetailNormal,
				// low-tile (0.2x) channel -> EmissiveMultiply+dist, lowest-tile (0.1x) channel -> UvDistortion!
				material.Set( "g_flR5ExtraMode", 2f );
				material.Set( "g_vR2UvRotScale", uv0.RotScale );
				material.Set( "g_vR2UvTranslate", new Vector3( uv0.Translate.x, uv0.Translate.y, uv0.IsScrolling ? 1f : 0f ) );
				material.Set( "g_vR5EmissiveUvRotScale", uv0.RotScale );
				material.Set( "g_vR5EmissiveUvTranslate", new Vector4( uv0.Translate.x, uv0.Translate.y, uv0.IsScrolling ? 1f : 0f, 1f ) );
				var has5Ch = UvMag( uv2 ) >= 4f && UvMag( uv1 ) < 4f;
				var detCh = has5Ch ? uv2 : uv1;
				var emMulCh = has5Ch ? uv3 : uv2;
				var distCh = has5Ch ? (uv4.IsNonIdentity ? uv4 : uv3) : (uv3.IsNonIdentity ? uv3 : uv2);
				detail0Uv = detCh;
				detail1Uv = detCh;
				material.Set( "g_vR5Uv2RotScale", emMulCh.RotScale );
				material.Set( "g_vR5Uv2Translate", new Vector4( emMulCh.Translate.x, emMulCh.Translate.y, emMulCh.IsScrolling ? 1f : 0f, 1f ) );
				material.Set( "g_vR5UvModRotScale", distCh.RotScale );
				material.Set( "g_vR5UvModTranslate", new Vector4( distCh.Translate.x, distCh.Translate.y, distCh.IsScrolling ? 1f : 0f, 0f ) );
			}
			else if ( isLavaFlowTrans )
			{
				// World's Edge translucent lava sea / Harvester lava (lava_flow_ps.asm):
				// uv1 + dist -> Color/Normal/Emissive; uv2 + dist -> EmissiveMultiply; uv2 -> UvDistortion & BlendMod!
				material.Set( "g_vR2UvRotScale", uv1.RotScale );
				material.Set( "g_vR2UvTranslate", new Vector3( uv1.Translate.x, uv1.Translate.y, uv1.IsScrolling ? 1f : 0f ) );
				material.Set( "g_vR5EmissiveUvRotScale", uv1.RotScale );
				material.Set( "g_vR5EmissiveUvTranslate", new Vector4( uv1.Translate.x, uv1.Translate.y, uv1.IsScrolling ? 1f : 0f, 2f ) );
				var flowCh = uv2.IsNonIdentity ? uv2 : uv0;
				material.Set( "g_vR5Uv2RotScale", flowCh.RotScale );
				material.Set( "g_vR5Uv2Translate", new Vector4( flowCh.Translate.x, flowCh.Translate.y, flowCh.IsScrolling ? 1f : 0f, 1f ) );
				material.Set( "g_vR5UvModRotScale", flowCh.RotScale );
				material.Set( "g_vR5UvModTranslate", new Vector4( flowCh.Translate.x, flowCh.Translate.y, flowCh.IsScrolling ? 1f : 0f, 0f ) );
			}
			else if ( holoOpacityScroll )
			{
				// Raw mesh UVs for albedo & emissive; uv0 on opacityMultiply, uv1 on emissiveMultiply!
				customOpacityUvMode = 1f;
				detail0Uv = uv0;
				detail0Mode = 0f;
				material.Set( "g_vR5Uv2RotScale", uv1.RotScale );
				material.Set( "g_vR5Uv2Translate", new Vector4( uv1.Translate.x, uv1.Translate.y, uv1.IsScrolling ? 1f : 0f, 1f ) );
			}
			else if ( opaqueLedScreen )
			{
				// High-tile opaque RGB LED billboard (DXIL A6996DCE03602725):
				// uv0 (500x500) tiles g_tEmissive (64x64 RGB diode lattice) while g_tEmissiveMultiply (1024x1024 poster) stays 1:1 on mesh i.Uv!
				material.Set( "g_vR5EmissiveUvRotScale", uv0.RotScale );
				material.Set( "g_vR5EmissiveUvTranslate", new Vector4( uv0.Translate.x, uv0.Translate.y, uv0.IsScrolling ? 1f : 0f, 1f ) );
				material.Set( "g_vR5Uv2RotScale", new Vector4( 1, 0, 0, 1 ) );
				material.Set( "g_vR5Uv2Translate", new Vector4( 0, 0, 0, 1f ) );
				if ( uv2.IsNonIdentity )
				{
					uvModProj = uv2.IsWorldProjected ? 1f : 0f;
					material.Set( "g_vR5UvModRotScale", uv2.RotScale );
					material.Set( "g_vR5UvModTranslate", new Vector4( uv2.Translate.x, uv2.Translate.y, uv2.IsScrolling ? 1f : 0f, 0f ) );
				}
			}
			else if ( weaponEmissiveScroll )
			{
				// Keep baked Emissive mask (slot 4) & sign albedo locked to static mesh UVs so sign faces & glow never slide!
				// On 2-channel box signs (e.g. district_store_box_signs_02/03: static atlas offset uv0 + scrolling flicker uv1),
				// apply static uv0 to Color/Emissive and scrolling uv1 to EmissiveMultiply; otherwise uv0 drives EmissiveMultiply!
				if ( !uv0.IsScrolling && !uv0.IsWorldProjected && uv0.IsNonIdentity && uv1.IsScrolling && hasEmissiveMultiply )
				{
					material.Set( "g_vR2UvRotScale", uv0.RotScale );
					material.Set( "g_vR2UvTranslate", new Vector3( uv0.Translate.x, uv0.Translate.y, 0f ) );
					material.Set( "g_vR5EmissiveUvRotScale", uv0.RotScale );
					material.Set( "g_vR5EmissiveUvTranslate", new Vector4( uv0.Translate.x, uv0.Translate.y, 0f, 1f ) );
					uv2Proj = uv1.IsWorldProjected ? 1f : 0f;
					material.Set( "g_vR5Uv2RotScale", uv1.RotScale );
					material.Set( "g_vR5Uv2Translate", new Vector4( uv1.Translate.x, uv1.Translate.y, 1f, 1f ) );
				}
				else
				{
					material.Set( "g_vR5EmissiveUvTranslate", Vector4.Zero );
					uv2Proj = uv0.IsWorldProjected ? 1f : 0f;
					material.Set( "g_vR5Uv2RotScale", uv0.RotScale );
					material.Set( "g_vR5Uv2Translate", new Vector4( uv0.Translate.x, uv0.Translate.y, uv0.IsScrolling ? 1f : 0f, hasEmissiveMultiply ? 1f : 0f ) );
					var distUv = uv1.IsNonIdentity ? uv1 : uv0;
					uvModProj = distUv.IsWorldProjected ? 1f : 0f;
					material.Set( "g_vR5UvModRotScale", distUv.RotScale );
					material.Set( "g_vR5UvModTranslate", new Vector4( distUv.Translate.x, distUv.Translate.y, distUv.IsScrolling ? 1f : 0f, 0f ) );
				}
			}
			else if ( isWaterScreen && hasLayer2 )
			{
				// Thunderdome opaque 2-layer holographic water screen (DXIL 6CC9143ACCF421B0):
				// uv0 + dist -> BlendMod; uv1 + dist -> L0 Color & Emissive; world-projected uv2 -> Normal, DetailNormal,
				// Gloss, EmissiveMultiply & EmissiveMultiply2; uv3 -> UvDistortion; raw i.Uv -> L1 Color2 & Emissive2!
				material.Set( "g_flR5ExtraMode", 4f );
				uv0Proj = uv1.IsWorldProjected ? 1f : 0f;
				material.Set( "g_vR2UvRotScale", uv1.RotScale );
				material.Set( "g_vR2UvTranslate", new Vector3( uv1.Translate.x, uv1.Translate.y, uv1.IsScrolling ? 1f : 0f ) );

				uvModProj = uv0.IsWorldProjected ? 1f : 0f;
				material.Set( "g_vR5UvModRotScale", uv0.RotScale );
				material.Set( "g_vR5UvModTranslate", new Vector4( uv0.Translate.x, uv0.Translate.y, uv0.IsScrolling ? 1f : 0f, 0f ) );

				uv2Proj = uv2.IsWorldProjected ? 1f : 0f;
				material.Set( "g_vR5Uv2RotScale", uv2.RotScale );
				material.Set( "g_vR5Uv2Translate", new Vector4( uv2.Translate.x, uv2.Translate.y, uv2.IsScrolling ? 1f : 0f, hasEmissiveMultiply ? 1f : 0f ) );
				detail0Uv = uv2;

				var distCh = uv3.IsNonIdentity ? uv3 : uv0;
				material.Set( "g_vR5UvDist2RotScale", distCh.RotScale );
				material.Set( "g_vR5UvDist2Translate", new Vector4( distCh.Translate.x, distCh.Translate.y, distCh.IsScrolling ? 1f : 0f, 0f ) );
			}
			var isSkyboxOcean = isWater && (mat.Name.Contains( "ocean_water_skybox", StringComparison.OrdinalIgnoreCase )
				|| mat.Name.Contains( "skybox_ocean", StringComparison.OrdinalIgnoreCase ));
			if ( isSkyboxOcean )
			{
				// Vista 3D skybox ocean (e.g. Storm Point tropics_ocean_water_skybox_03_depth_blend_bm):
				// Sample dual scrolling ocean normals at true 1:1 world-space ripple scale matching r5_ocean.shader
				// instead of stretching 0.002 by skyscale=1000 into giant 500,000u blurry bands.
				material.SetFeature( "F_R5BLEND", 0 );
				material.Set( "g_vR5BlendParams", new Vector4( 0.5f, 0f, 0f, hasNormal2 ? 1f : 0f ) );
				uv0Proj = 1f;
				uv2Proj = 1f;
				material.Set( "g_vR2UvRotScale", new Vector4( 0.00038f, 0f, 0f, 0.00038f ) );
				material.Set( "g_vR2UvTranslate", new Vector3( -0.014f, -0.006f, 1f ) );
				// Rotated +37 deg secondary octave matching r5_ocean.shader so there is zero repeating grid or seam!
				const float s2 = 0.00061f;
				material.Set( "g_vR5Uv2RotScale", new Vector4( s2 * 0.7986f, -s2 * 0.6018f, s2 * 0.6018f, s2 * 0.7986f ) );
				material.Set( "g_vR5Uv2Translate", new Vector4( 0.009f, -0.013f, 1f, 0f ) );
				material.Set( "g_vR5UvModTranslate", new Vector4( 0f, 0f, 0f, 1f ) );
				material.Set( "g_flR5FogScale", 0.22f );
				_skyboxOceanMaterials[material.Name] = true;
			}
			else if ( isWater && hasLayer2 )
			{
				// 2-Layer river/canal water + foam blend (Broken Moon DXIL 141E9A1D55E780E7 & E-District E7D35F7BEF3BA601):
				// Guard against macro detail UV in uv1 (e.g. E-District district_water_01_depth: uv0=(1,1 sc=-0.06), uv1=(0.0001 WP), uv2=(0.002 WP)):
				// never bind a <0.0008 macro detail channel as the primary water surface/normal UV!
				var uv1IsMacroDet = uv1.IsWorldProjected && UvMag( uv1 ) < 0.0008f;
				var uv2IsMacroDet = uv2.IsWorldProjected && UvMag( uv2 ) < 0.0008f;
				var baseW = uv1IsMacroDet ? uv0 : (uv1.IsNonIdentity ? uv1 : uv0);
				uv0Proj = baseW.IsWorldProjected ? 1f : 0f;
				material.Set( "g_vR2UvRotScale", baseW.RotScale );
				material.Set( "g_vR2UvTranslate", new Vector3( baseW.Translate.x, baseW.Translate.y, baseW.IsScrolling ? 1f : 0f ) );

				var layer2W = uv1IsMacroDet
					? (uv2.IsNonIdentity ? uv2 : uv0)
					: (uv2IsMacroDet ? uv0 : (uv2.IsNonIdentity ? uv2 : uv0));
				uv2Proj = layer2W.IsWorldProjected ? 1f : 0f;
				material.Set( "g_vR5Uv2RotScale", layer2W.RotScale );
				material.Set( "g_vR5Uv2Translate", new Vector4( layer2W.Translate.x, layer2W.Translate.y, layer2W.IsScrolling ? 1f : 0f, hasEmissiveMultiply ? 1f : 0f ) );

				var modW = uv1IsMacroDet ? layer2W : uv0;
				uvModProj = modW.IsWorldProjected ? 1f : 0f;
				material.Set( "g_vR5UvModRotScale", modW.RotScale );
				material.Set( "g_vR5UvModTranslate", new Vector4( modW.Translate.x, modW.Translate.y, modW.IsScrolling ? 1f : 0f, hasNormal2 ? 1f : 0f ) );

				detail0Uv = uv1IsMacroDet ? uv1 : (uv2IsMacroDet ? uv2 : (uv3.IsWorldProjected ? uv3 : uv2));
				detail1Uv = uv1IsMacroDet ? (uv3.IsWorldProjected ? uv3 : layer2W) : (uv2IsMacroDet ? (uv3.IsWorldProjected ? uv3 : detail0Uv) : (uv4.IsWorldProjected ? uv4 : detail0Uv));
			}
			else if ( isWater )
			{
				// Animated Apex water: uv0 drives albedo/normal/opacity, uv1 (skipping <0.0008 macro channels) drives secondary ripples, uv2 drives uvDistortion!
				var baseW = uv0.IsNonIdentity ? uv0 : new UvChannelData { RotScale = new Vector4( 0.0035f, 0, 0, 0.0035f ), Translate = new Vector2( -0.02f, 0.01f ), IsWorldProjected = true, IsScrolling = true, IsNonIdentity = true };
				uv0Proj = baseW.IsWorldProjected ? 1f : 0f;
				material.Set( "g_vR2UvRotScale", baseW.RotScale );
				material.Set( "g_vR2UvTranslate", new Vector3( baseW.Translate.x, baseW.Translate.y, baseW.IsScrolling ? 1f : 0f ) );

				var uv1IsMacro = uv1.IsWorldProjected && UvMag( uv1 ) < 0.0008f;
				var wave2 = !uv1IsMacro && uv1.IsNonIdentity
					? uv1
					: (uv2.IsNonIdentity && (!uv2.IsWorldProjected || UvMag( uv2 ) >= 0.0008f)
						? uv2
						: new UvChannelData { RotScale = baseW.RotScale * 1.35f, Translate = new Vector2( 0.015f, -0.025f ), IsWorldProjected = baseW.IsWorldProjected, IsScrolling = true, IsNonIdentity = true });
				uv2Proj = wave2.IsWorldProjected ? 1f : 0f;
				material.Set( "g_vR5Uv2RotScale", wave2.RotScale );
				material.Set( "g_vR5Uv2Translate", new Vector4( wave2.Translate.x, wave2.Translate.y, wave2.IsScrolling ? 1f : 0f, hasEmissiveMultiply ? 1f : 0f ) );
				detail0Uv = uv1IsMacro ? uv1 : wave2;

				var distW = uv2.IsNonIdentity ? uv2 : wave2;
				uvModProj = distW.IsWorldProjected ? 1f : 0f;
				material.Set( "g_vR5UvModRotScale", distW.RotScale );
				material.Set( "g_vR5UvModTranslate", new Vector4( distW.Translate.x, distW.Translate.y, distW.IsScrolling ? 1f : 0f, hasNormal2 ? 1f : 0f ) );
			}
			else if ( hasLayer2 && useZUp )
			{
				// 2-Layer Z-Up slope blends have 3 distinct UV layouts verified across the shader corpus:
				// 1) World-projected terrain Z-Up (no TEXCOORD0 input, e.g. D629E074BFB3A086 td2_manicured_grass_to_homestead_dirt):
				//    uv0 -> Layer 0 & BlendMod (world-projected), uv1 -> Layer 1 (world-projected), uv2 -> Detail2.
				// 2) Mesh-UV Layer 0 + World-Projected Layer 1 without Layer 0 detail (e.g. A7D5F5A04FD13CCD / 0362D857003ED4D3
				//    thunderdome metal/rock-to-sand blends): raw i.Uv -> Layer 0 & BlendMod, uv0 -> Layer 1 (WP), uv1 -> Detail2.
				// 3) Rock/cliff Z-Up with Layer 0 detail (A8EA208A2ED8F08E, B7F6ABA2177B6BC7, 6EEB7B578C665D4B):
				//    raw i.Uv -> Layer 0, mesh-tiled channel -> Detail0, world-projected channel -> Layer 1, macro channel -> Detail2.
				var bothWorldProjZUp = (shaderProfile?.PixelHasNoUv0 == true && uv0.IsWorldProjected)
					|| (!hasDetail && !hasDetailNormal && uv0.IsWorldProjected && uv1.IsWorldProjected && UvMag( uv0 ) >= 0.0015f && UvMag( uv1 ) >= 0.0015f);
				var meshBaseWpLayer2NoDet0 = !bothWorldProjZUp && !hasDetail && !hasDetailNormal && uv0.IsWorldProjected && UvMag( uv0 ) >= 0.0015f;
				if ( bothWorldProjZUp )
				{
					uv0Proj = 1f;
					material.Set( "g_vR2UvRotScale", uv0.RotScale );
					material.Set( "g_vR2UvTranslate", new Vector3( uv0.Translate.x, uv0.Translate.y, uv0.IsScrolling ? 1f : 0f ) );
					uvModProj = 1f;
					material.Set( "g_vR5UvModRotScale", uv0.RotScale );
					material.Set( "g_vR5UvModTranslate", new Vector4( uv0.Translate.x, uv0.Translate.y, uv0.IsScrolling ? 1f : 0f, hasNormal2 ? 1f : 0f ) );

					var layer2Uv = uv1.IsWorldProjected && UvMag( uv1 ) >= 0.0015f ? uv1 : uv0;
					uv2Proj = 1f;
					material.Set( "g_vR5Uv2RotScale", layer2Uv.RotScale );
					material.Set( "g_vR5Uv2Translate", new Vector4( layer2Uv.Translate.x, layer2Uv.Translate.y, layer2Uv.IsScrolling ? 1f : 0f, hasEmissiveMultiply ? 1f : 0f ) );
					detail1Uv = uv2.IsNonIdentity ? uv2 : (uv1.IsNonIdentity && !uv1.Equals( layer2Uv ) ? uv1 : layer2Uv);
				}
				else if ( meshBaseWpLayer2NoDet0 )
				{
					var layer2Uv = uv0;
					uv2Proj = 1f;
					material.Set( "g_vR5Uv2RotScale", layer2Uv.RotScale );
					material.Set( "g_vR5Uv2Translate", new Vector4( layer2Uv.Translate.x, layer2Uv.Translate.y, layer2Uv.IsScrolling ? 1f : 0f, hasEmissiveMultiply ? 1f : 0f ) );
					detail1Uv = uv1.IsNonIdentity ? uv1 : (uv2.IsNonIdentity ? uv2 : layer2Uv);
				}
				else
				{
					var zUpTiledBaseGrain = hasDetail && !uv0.IsWorldProjected && uv0.IsNonIdentity
						&& (mat.ShaderSetGuid is 0x6EEB7B578C665D4BUL or 0x414A331B395012C2UL or 0x1C56EA8D4768C980UL
							|| (UvMag( uv0 ) >= 8f && slots.Any( s => s.Index == 0 && s.Guid == 0x037E18FF6B4E1560UL )));
					if ( zUpTiledBaseGrain )
					{
						material.Set( "g_flR5ExtraMode", 3f );
						material.Set( "g_vR2UvRotScale", uv0.RotScale );
						material.Set( "g_vR2UvTranslate", new Vector3( uv0.Translate.x, uv0.Translate.y, 0f ) );
						detail0Uv = UvChannelData.Identity;
					}
					else if ( uv0.IsWorldProjected && UvMag( uv0 ) < 0.0015f && !uv1.IsWorldProjected && uv1.IsNonIdentity )
					{
						detail0Uv = uv1;
					}
					else
					{
						detail0Uv = uv0;
					}
					var skipUv1ForEmMul = (hasEmissiveMultiply || UvMag( uv1 ) < 0.0008f || (!uv1.IsWorldProjected && uv1.Equals( detail0Uv )))
						&& uv2.IsWorldProjected && UvMag( uv2 ) >= 0.0015f;
					var layer2Uv = skipUv1ForEmMul
						? uv2
						: (uv1.IsWorldProjected && UvMag( uv1 ) >= 0.0015f ? uv1
							: (uv2.IsWorldProjected && UvMag( uv2 ) >= 0.0015f ? uv2
							: (uv3.IsWorldProjected && UvMag( uv3 ) >= 0.0015f ? uv3
							: (uv4.IsWorldProjected && UvMag( uv4 ) >= 0.0015f ? uv4
							: (uv1.IsWorldProjected ? uv1 : (uv3.IsWorldProjected ? uv3 : uv2.IsWorldProjected ? uv2 : uv4.IsWorldProjected ? uv4 : uv1))))));
					uv2Proj = layer2Uv.IsWorldProjected ? 1f : 0f;
					material.Set( "g_vR5Uv2RotScale", layer2Uv.RotScale );
					material.Set( "g_vR5Uv2Translate", new Vector4( layer2Uv.Translate.x, layer2Uv.Translate.y, layer2Uv.IsScrolling ? 1f : 0f, hasEmissiveMultiply ? 1f : 0f ) );
					detail1Uv = skipUv1ForEmMul
						? (uv3.IsWorldProjected ? uv3 : (uv4.IsWorldProjected ? uv4 : layer2Uv))
						: (uv2.IsWorldProjected && !uv2.Equals( layer2Uv ) ? uv2
							: uv4.IsWorldProjected && !uv4.Equals( layer2Uv ) ? uv4
							: uv3.IsWorldProjected && !uv3.Equals( layer2Uv ) ? uv3
							: layer2Uv);
				}
			}
			else if ( hasLayer2 )
			{
				// 2-Layer vertex-alpha world/ground blend (proven from DXIL D52589E7C9E5BDE5 & 002E3260A1D971A4):
				if ( !uv0.IsNonIdentity && uv1.IsWorldProjected )
				{
					// World-projected terrain blend where uv0 is 0 and uv1 is world-projected (e.g. divided_meadows_grass_green_01_to_divided_rocky_dirt_01):
					uv0Proj = 1f;
					uv2Proj = 1f;
					uvModProj = 1f;
					material.Set( "g_vR2UvRotScale", uv1.RotScale );
					material.Set( "g_vR2UvTranslate", new Vector3( uv1.Translate.x, uv1.Translate.y, 0f ) );
					material.Set( "g_vR5Uv2RotScale", uv1.RotScale );
					material.Set( "g_vR5Uv2Translate", new Vector4( uv1.Translate.x, uv1.Translate.y, 0f, hasEmissiveMultiply ? 1f : 0f ) );
					material.Set( "g_vR5UvModRotScale", uv1.RotScale );
					detail0Uv = uv2.IsNonIdentity ? uv2 : uv1;
					detail1Uv = uv3.IsNonIdentity ? uv3 : detail0Uv;
				}
				else if ( uv0.IsWorldProjected )
				{
					// Distinguish fine base-layer world projection (e.g. 0.004 = 1/250u) from macro detail scale (e.g. 0.001 = 1/1000u).
					// On zen_garden_sand_01_sand_desert_02_bm_wld (uv0=0.004, uv1=0.001, uv2=0.002) uv1 is macro detail while both
					// sand layers tile at 0.004; on olympus_moss_green_01_moss_01_lavender_wld (uv0=0.001, uv1=0.004, uv2=0.001)
					// uv1 is the base tile while uv0/uv2 are macro detail!
					var s0 = UvMag( uv0 );
					var s1 = uv1.IsWorldProjected ? UvMag( uv1 ) : 0f;
					var baseUv = uv0;
					var layer2Uv = uv1.IsNonIdentity ? uv1 : uv0;
					var macroDet0 = uv2.IsNonIdentity ? uv2 : uv0;
					var macroDet1 = uv3.IsNonIdentity ? uv3 : macroDet0;
					var modUv = uv0;
					if ( uv1.IsWorldProjected && s0 >= 0.0025f && s1 >= 0.00005f && s1 < 0.002f )
					{
						baseUv = uv0;
						// When Layer 1 carries a mesh-UV high-tile detail (e.g. olympus_mu3_balloon_marina_plastic_snow_01_bm
						// with uv0=0.0039 snow, uv1=0.0001 macro mask, uv2=75x55 fabric detail), Layer 1 is a UV-unwrapped
						// prop texture (raw i.Uv) blended smoothly via macro uv1 instead of world-projecting the balloon!
						var meshLayer2Prop = !uv2.IsWorldProjected && uv2.IsNonIdentity && UvMag( uv2 ) >= 2f;
						layer2Uv = meshLayer2Prop ? UvChannelData.Identity : uv0;
						macroDet0 = uv1;
						macroDet1 = uv2.IsNonIdentity ? uv2 : uv1;
						modUv = meshLayer2Prop ? uv1 : (uv2.IsWorldProjected ? uv2 : uv0);
					}
					else if ( uv1.IsWorldProjected && s1 >= 0.0025f && s0 >= 0.00005f && (s0 < 0.002f || (s0 <= 0.0021f && s1 >= s0 * 2.5f)) )
					{
						baseUv = uv1;
						layer2Uv = uv1;
						macroDet0 = uv0;
						macroDet1 = uv2.IsNonIdentity ? uv2 : uv0;
						modUv = uv1;
					}

					uv0Proj = 1f;
					material.Set( "g_vR2UvRotScale", baseUv.RotScale );
					material.Set( "g_vR2UvTranslate", new Vector3( baseUv.Translate.x, baseUv.Translate.y, baseUv.IsScrolling ? 1f : 0f ) );
					uv2Proj = layer2Uv.IsWorldProjected ? 1f : 0f;
					material.Set( "g_vR5Uv2RotScale", layer2Uv.RotScale );
					material.Set( "g_vR5Uv2Translate", new Vector4( layer2Uv.Translate.x, layer2Uv.Translate.y, layer2Uv.IsScrolling ? 1f : 0f, hasEmissiveMultiply ? 1f : 0f ) );
					uvModProj = 1f;
					material.Set( "g_vR5UvModRotScale", modUv.RotScale );
					detail0Uv = macroDet0;
					detail1Uv = macroDet1;
				}
				else
				{
					// Opaque 2-layer flowing-water-to-ground shoreline blends (e.g. mud_02_strip_02_water_volatile_01_bm_avt):
					// uv0 -> BlendMod (mesh UV), uv1 -> Layer 0 scrolling water, uv2 -> scrolling UvDistortion/DetailNormal0,
					// uv3 -> Layer 1 static world-projected mud/ground, and raw mesh i.Uv (uv4) -> Detail2/DetailNormal2!
					var waterToGroundBlend = !isWater && !isBlended && !uv0.IsScrolling && uv1.IsScrolling && uv2.IsScrolling && uv3.IsWorldProjected && !uv3.IsScrolling;
					if ( waterToGroundBlend )
					{
						uv0Proj = uv1.IsWorldProjected ? 1f : 0f;
						material.Set( "g_vR2UvRotScale", uv1.RotScale );
						material.Set( "g_vR2UvTranslate", new Vector3( uv1.Translate.x, uv1.Translate.y, 1f ) );

						uv2Proj = 1f;
						material.Set( "g_vR5Uv2RotScale", uv3.RotScale );
						material.Set( "g_vR5Uv2Translate", new Vector4( uv3.Translate.x, uv3.Translate.y, 0f, hasEmissiveMultiply ? 1f : 0f ) );

						uvModProj = 0f;
						material.Set( "g_vR5UvModRotScale", uv0.RotScale );
						material.Set( "g_vR5UvModTranslate", new Vector4( uv0.Translate.x, uv0.Translate.y, 0f, 0f ) );

						detail0Uv = uv2;
						detail1Uv = uv4.IsNonIdentity ? uv4 : UvChannelData.Identity;
					}
					else
					{
						// Mesh-UV 2-layer blend (e.g. rock wall or cliff): uv0 belongs to detail0 if present, and Layer 2
						// uses the first non-scrolling world-projected (or non-identity) UV channel. Broken Moon cliffs
						// (e.g. divided_rocks_cliffbroken_*) store a scrolling emissive/shimmer channel in uv1/uv2 right
						// before the real static triplanar grass/moss/sand Layer 2 UV in uv2/uv3 — never scroll rock Layer 2!
						var staticBlend = !isWater && !isBlended;
						if ( hasDetail || hasDetailNormal )
							detail0Uv = staticBlend && uv0.IsScrolling ? UvChannelData.Identity : uv0;
						else if ( uv0.IsNonIdentity && !(staticBlend && uv0.IsScrolling) )
						{
							material.Set( "g_vR2UvRotScale", uv0.RotScale );
							material.Set( "g_vR2UvTranslate", new Vector3( uv0.Translate.x, uv0.Translate.y, !staticBlend && uv0.IsScrolling ? 1f : 0f ) );
						}

						UvChannelData layer2Uv;
						if ( staticBlend )
						{
							// Prefer the first non-scrolling world-projected channel (real triplanar top grass/moss/sand),
							// falling back to the first non-scrolling non-identity channel.
							layer2Uv =
								uv1.IsWorldProjected && !uv1.IsScrolling ? uv1 :
								uv2.IsWorldProjected && !uv2.IsScrolling ? uv2 :
								uv3.IsWorldProjected && !uv3.IsScrolling ? uv3 :
								uv4.IsWorldProjected && !uv4.IsScrolling ? uv4 :
								uv1.IsNonIdentity && !uv1.IsScrolling ? uv1 :
								uv2.IsNonIdentity && !uv2.IsScrolling ? uv2 :
								uv3.IsNonIdentity && !uv3.IsScrolling ? uv3 :
								UvChannelData.Identity;
						}
						else
						{
							layer2Uv = uv1.IsNonIdentity ? uv1 : (uv3.IsWorldProjected ? uv3 : UvChannelData.Identity);
						}

						uv2Proj = layer2Uv.IsWorldProjected ? 1f : 0f;
						if ( layer2Uv.IsNonIdentity || hasEmissiveMultiply )
						{
							material.Set( "g_vR5Uv2RotScale", layer2Uv.RotScale );
							material.Set( "g_vR5Uv2Translate", new Vector4( layer2Uv.Translate.x, layer2Uv.Translate.y, !staticBlend && layer2Uv.IsScrolling ? 1f : 0f, hasEmissiveMultiply ? 1f : 0f ) );
						}
						detail1Uv = uv2.IsNonIdentity && !(staticBlend && uv2.IsScrolling) ? uv2 : layer2Uv;
					}
				}
			}
			else
			{
				// Single-layer material (props, rocks with detail, blend2trans decals, glass, LEDs, crowd, godrays):
				// Proven from DXIL EEEE883A6D85AA31 (olympus_rock_01) & AD57E67C39A7714C (swinging_door_glass_01):
				// When a single-layer non-world-projected material has Detail/DetailNormal, uv0 belongs to Detail/DetailNormal while albedo/normal stay on raw i.Uv!
				// Likewise, vertex-wind cloth banners & foliage (GlueFlags & 0x200 or models/foliage/*) store vertex-wind sway
				// noise parameters in uv0..uv3 (marked IsScrolling) and ALWAYS sample g_tColor / alpha cutout on raw mesh i.Uv!
				var isFoliage = resourceName.Contains( "foliage", StringComparison.OrdinalIgnoreCase )
					|| mat.Name.Contains( "foliage", StringComparison.OrdinalIgnoreCase )
					|| resourceName.Contains( "/trees/", StringComparison.OrdinalIgnoreCase )
					|| resourceName.Contains( "/plants/", StringComparison.OrdinalIgnoreCase );
				var isClothOrFoliageWind = (mat.GlueFlags & 0x200u) != 0 || isFoliage;
				var isDecalSurface = isPuddleDecal
					|| mat.Name.StartsWith( "decals/", StringComparison.OrdinalIgnoreCase )
					|| mat.Name.Contains( "/decal/", StringComparison.OrdinalIgnoreCase )
					|| mat.Name.Contains( "_decal", StringComparison.OrdinalIgnoreCase );
				var isClothWindOrStaticColorUv = !isBlend2Trans && (
					isClothOrFoliageWind
					|| (shaderProfile is { HasReflectedTextures: true, UsesUvTransform0: false } && !uv0.IsWorldProjected && !isBlended));
				// Proven from DXIL DC7692405C1CB2AC (uh_trim_01_vc), E1707288A73EFC97 (uh_painted_metal_01_triplanar),
				// 88D56064A761E20D (decals_asphalt_district_road_lines_01_mu1_b2t), FA71614EF322E11D (water_puddle_ground_decal):
				// - Decal trimsheets & puddle decals ALWAYS sample g_tColor / g_tOpacity on raw mesh i.Uv while world-projected uv0/uv1
				//   drive g_tBlendMod (wear/grime breakup) and g_tDetail/g_tDetailNormal!
				// - Single-layer props with mesh-UV albedo and triplanar world-projected g_tDetail have uv0.IsWorldProjected == true
				//   and uv1.IsWorldProjected == false, whereas truly world-projected terrain/sand/moss always has uv1.IsWorldProjected == true!
				var decalWorldMaskOnly = isDecalSurface && uv0.IsWorldProjected;
				var uv0IsDetailOnly = !isClothOrFoliageWind && !decalWorldMaskOnly && (hasDetail || hasDetailNormal) && (!uv0.IsWorldProjected || !uv1.IsWorldProjected) && !isBlend2Trans && !uv0.IsScrolling;
				// Proven from lavender_moss_ps.asm (world/moss/icelandic_moss_01_lavender_wld_bm_transparent):
				// single-layer world-projected blend2trans terrain overlays put macro BlendMod (0.001) in uv0,
				// fine tiled Color/Normal/Gloss/AO (0.004) in uv1, and macro Detail (0.001) in uv2!
				var worldBlend2TransFineUv1 = isBlend2Trans && !decalWorldMaskOnly && uv0.IsWorldProjected && uv1.IsWorldProjected
					&& UvMag( uv0 ) > 0.0001f && UvMag( uv0 ) < 0.002f && UvMag( uv1 ) >= 0.0025f;
				Vector4 primaryTransform = new( 1, 0, 0, 1 );
				if ( decalWorldMaskOnly )
				{
					if ( isBlend2Trans )
					{
						uvModProj = 1f;
						material.Set( "g_vR5UvModRotScale", uv0.RotScale );
						material.Set( "g_vR5UvModTranslate", new Vector4( uv0.Translate.x, uv0.Translate.y, 0f, 0f ) );
						detail0Uv = uv1.IsNonIdentity ? uv1 : uv0;
					}
					else
					{
						detail0Uv = uv0;
					}
				}
				else if ( worldBlend2TransFineUv1 )
				{
					uv0Proj = 1f;
					primaryTransform = uv1.RotScale;
					material.Set( "g_vR2UvRotScale", uv1.RotScale );
					material.Set( "g_vR2UvTranslate", new Vector3( uv1.Translate.x, uv1.Translate.y, uv1.IsScrolling ? 1f : 0f ) );
					uvModProj = 1f;
					material.Set( "g_vR5UvModRotScale", uv0.RotScale );
					material.Set( "g_vR5UvModTranslate", new Vector4( uv0.Translate.x, uv0.Translate.y, uv0.IsScrolling ? 1f : 0f, 0f ) );
					detail0Uv = uv2.IsNonIdentity ? uv2 : uv0;
				}
				else if ( uv0IsDetailOnly )
				{
					detail0Uv = uv0;
				}
				else if ( !isClothWindOrStaticColorUv && !isBreachGlass && (uv0.IsNonIdentity || shaderProfile?.UsesUvTransform0 == true) )
				{
					uv0Proj = uv0.IsWorldProjected ? 1f : 0f;
					primaryTransform = uv0.RotScale;
					material.Set( "g_vR2UvRotScale", primaryTransform );
					material.Set( "g_vR2UvTranslate", new Vector3( uv0.Translate.x, uv0.Translate.y, uv0.IsScrolling ? 1f : 0f ) );
					if ( hasDetail || hasDetailNormal )
						detail0Uv = uv1.IsNonIdentity && !uv1.IsScrolling ? uv1 : uv0;
				}

				var layer2Uv = isClothOrFoliageWind
					? UvChannelData.Identity
					: (uv1.IsNonIdentity ? uv1 : (uv3.IsWorldProjected ? uv3 : uv4.IsWorldProjected ? uv4 : UvChannelData.Identity));
				if ( layer2Uv.IsNonIdentity || hasEmissiveMultiply )
				{
					uv2Proj = layer2Uv.IsWorldProjected ? 1f : 0f;
					material.Set( "g_vR5Uv2RotScale", layer2Uv.RotScale );
					material.Set( "g_vR5Uv2Translate", new Vector4( layer2Uv.Translate.x, layer2Uv.Translate.y, !isClothOrFoliageWind && layer2Uv.IsScrolling ? 1f : 0f, hasEmissiveMultiply ? 1f : 0f ) );
				}

				if ( !isClothOrFoliageWind && !worldBlend2TransFineUv1 && uv2.IsNonIdentity )
				{
					uvModProj = uv2.IsWorldProjected ? 1f : 0f;
					material.Set( "g_vR5UvModRotScale", uv2.RotScale );
					material.Set( "g_vR5UvModTranslate", new Vector4( uv2.Translate.x, uv2.Translate.y, uv2.IsScrolling ? 1f : 0f, 0f ) );
				}
				else if ( !isClothOrFoliageWind && !worldBlend2TransFineUv1 && !decalWorldMaskOnly && isBlend2Trans && hasBlendMod && uv1.IsNonIdentity )
				{
					// Scrolling blend2trans waterfalls (DXIL waterfall_01_btt_avt): uv0 drives albedo while uv1 drives BlendMod & Opacity!
					uvModProj = uv1.IsWorldProjected ? 1f : 0f;
					material.Set( "g_vR5UvModRotScale", uv1.RotScale );
					material.Set( "g_vR5UvModTranslate", new Vector4( uv1.Translate.x, uv1.Translate.y, uv1.IsScrolling ? 1f : 0f, 0f ) );
					if ( hasOpacity && uv1.IsScrolling )
						customOpacityUvMode = 3f;
				}
				else if ( uv0Proj > 0.5f && hasBlendMod )
				{
					uvModProj = 1f;
					material.Set( "g_vR5UvModRotScale", primaryTransform );
				}

				if ( !isClothOrFoliageWind && !isBreachGlass && isBlended && bound.Contains( "g_tEmissive" ) && uv0.IsNonIdentity && !uv0IsDetailOnly )
				{
					material.Set( "g_vR5EmissiveUvRotScale", uv0.RotScale );
					material.Set( "g_vR5EmissiveUvTranslate", new Vector4( uv0.Translate.x, uv0.Translate.y, uv0.IsScrolling ? 1f : 0f, 1f ) );
				}
			}

			var allowDetailScroll = isWater || isBlended || isLava2Layer || (hasLayer2 && !useZUp && !uv0.IsWorldProjected && !uv0.IsScrolling && uv1.IsScrolling && uv2.IsScrolling && uv3.IsWorldProjected && !uv3.IsScrolling);
			material.Set( "g_vR5DetailUv0RotScale", detail0Uv.RotScale );
			material.Set( "g_vR5DetailUv0Translate", new Vector4( detail0Uv.Translate.x, detail0Uv.Translate.y, allowDetailScroll && detail0Uv.IsScrolling ? 1f : 0f, detail0Mode ) );
			material.Set( "g_vR5DetailUv1RotScale", detail1Uv.RotScale );
			material.Set( "g_vR5DetailUv1Translate", new Vector4( detail1Uv.Translate.x, detail1Uv.Translate.y, allowDetailScroll && detail1Uv.IsScrolling ? 1f : 0f, detail1Mode ) );
			material.Set( "g_vR5DetailFlags", new Vector4(
				hasDetailNormal ? 1f : 0f,
				hasDetailNormal2 ? 1f : 0f,
				detail0Uv.IsWorldProjected ? 1f : 0f,
				detail1Uv.IsWorldProjected ? 1f : 0f ) );
			var multiplyBaseAlpha = (isBlended || alphaTest) && albedoHasAlpha;
			var vertexTintEmissive = useVertexTint && !isFoliageWindVc && bound.Contains( "g_tEmissive" );
			var useDepthFade = isBlended && (shaderProfile?.ReadsDepthBuffer == true || (mat.GlueFlags & 0x20000u) != 0);
			var depthFadeScale = useDepthFade ? (mat.DepthFadeScale > 0.00001f ? mat.DepthFadeScale : (additive ? 0.002f : 0.04f)) : 0f;
			material.Set( "g_vR5OpFlags", new Vector4(
				customOpacityUvMode,
				vertexTintEmissive ? 1f : 0f,
				multiplyBaseAlpha ? 1f : 0f,
				depthFadeScale ) );

			material.Set( "g_vR5UvFlags", new Vector4( uv0Proj, uv2Proj, uvModProj, vertAlphaMode ) );

			if ( (hasUvDistortion || isWater) && !isBreachGlass && !isSkyboxOcean )
			{
				// Unused CBufUberStatic distortion slots default to (1, 1); real flow distortions are < 0.98 (or asymmetric like (0, 0.97)).
				var hasRealDist = hasUvDistortion && !(MathF.Abs( mat.DistortionStrength.x - 1f ) < 0.01f && MathF.Abs( mat.DistortionStrength.y - 1f ) < 0.01f);
				var dx = hasRealDist ? mat.DistortionStrength.x : (isWater ? 0.04f : isEnergyDome ? 0.07f : 0f);
				var dy = hasRealDist ? mat.DistortionStrength.y : (isWater ? 0.04f : isEnergyDome ? 0.07f : 0f);
				if ( isEnergyDome && hasUvDistortion )
				{
					dx = MathF.Max( MathF.Abs( dx ), 0.055f ) * (dx < 0f ? -1f : 1f);
					dy = MathF.Max( MathF.Abs( dy ), 0.055f ) * (dy < 0f ? -1f : 1f);
				}
				// High-tile LED screens (e.g. Thunderdome skull horns 48x, both Translucent & Additive) store a huge distortion
				// scalar (0.97) for a secondary noise mask; clamp gently so the main cyan/white horn billboard stays crisp.
				var isHighTileLed = isBlended && (MathF.Abs( uv0.RotScale.x ) >= 8f || MathF.Abs( uv0.RotScale.w ) >= 8f);
				if ( isHighTileLed )
				{
					dx = Math.Clamp( dx, -0.06f, 0.06f );
					dy = Math.Clamp( dy, -0.06f, 0.06f );
				}
				material.Set( "g_vR5Distortion", new Vector4( dx, dy, hasRealDist || ((isWater || isEnergyDome) && hasUvDistortion) ? 1f : 0f, isWater ? 1f : 0f ) );
			}
			else if ( isSkyboxOcean )
			{
				material.Set( "g_vR5Distortion", new Vector4( 0f, 0f, 0f, 1f ) );
			}

			if ( hasUvDistortion2 && !isBreachGlass )
			{
				var hasRealDist2 = !(MathF.Abs( mat.Distortion2Strength.x - 1f ) < 0.01f && MathF.Abs( mat.Distortion2Strength.y - 1f ) < 0.01f);
				var d2x = hasRealDist2 ? mat.Distortion2Strength.x : (isEnergyDome ? 0.045f : 0f);
				var d2y = hasRealDist2 ? mat.Distortion2Strength.y : (isEnergyDome ? 0.045f : 0f);
				if ( !dist2Configured )
					dist2Uv = uv3.IsNonIdentity ? uv3 : (uv2.IsNonIdentity ? uv2 : uv1);
				material.Set( "g_vR5UvDist2RotScale", dist2Uv.RotScale );
				material.Set( "g_vR5UvDist2Translate", new Vector4( dist2Uv.Translate.x, dist2Uv.Translate.y, dist2Uv.IsScrolling ? 1f : 0f, (hasRealDist2 || isEnergyDome) ? 1f : 0f ) );
				material.Set( "g_vR5Distortion2", new Vector4( d2x, d2y, dist2Mode, emissiveOnUv2 ? 1f : 0f ) );
			}
			else if ( emissiveOnUv2 )
			{
				material.Set( "g_vR5Distortion2", new Vector4( 0f, 0f, 0f, 1f ) );
			}

			// Emissive Fresnel edge fade (shields, visors, energy orbs)
			if ( !isBreachGlass && bound.Contains( "g_tEmissive" ) && mat.EmissiveEdgeFade.x > 0.01f
				&& (MathF.Abs( mat.EmissiveEdgeFade.y - 1f ) > 0.01f || MathF.Abs( mat.EmissiveEdgeFade.z - 1f ) > 0.01f) )
			{
				material.Set( "g_vR5EmissiveEdgeFade", new Vector4( mat.EmissiveEdgeFade.x, mat.EmissiveEdgeFade.y, mat.EmissiveEdgeFade.z, 1f ) );
			}

			// Subsurface Scattering & Backlit Foliage/Skin/Ice Transmission (613 shaders / 6,500+ mats: 058FF3DECB7265DB, 785CBD4A72019AF9, 1818CC3EDA526E0C)
			if ( hasScatter )
			{
				var tScale = mat.TransmittanceIntensityScale > 0.001f ? mat.TransmittanceIntensityScale : (isFoliageMat ? 1.0f : 0.6f);
				var sAmt = MathF.Max( mat.TransmittanceAmount, mat.ScatterAmountAndRatio.x );
				material.Set( "g_vR5ScatterParams", new Vector4( hasTransmittanceTint ? 2f : 1f, tScale, sAmt, isFoliageMat ? 1f : 0f ) );
			}
			else if ( isFoliageMat )
			{
				material.Set( "g_vR5ScatterParams", new Vector4( 0f, 0f, 0f, 1f ) );
			}

			// GPU vertex wind sway for grass, flowers, bushes, tree canopies/trunks, vines, and cloth banners.
			// Exclude weapon/character skins (e.g. ghillie rifles), decals, ground-leaf sheets, imposters, and rigid garlands.
			var isCharacterOrWeaponMat = mat.Name.Contains( "weapons", StringComparison.OrdinalIgnoreCase )
				|| mat.Name.Contains( "characters/", StringComparison.OrdinalIgnoreCase )
				|| mat.Name.Contains( "humans_r5/", StringComparison.OrdinalIgnoreCase )
				|| mat.Name.Contains( "pilots_r5/", StringComparison.OrdinalIgnoreCase );
			var isStaticFoliageProp = isDecalName || isCharacterOrWeaponMat
				|| mat.Name.Contains( "imposter", StringComparison.OrdinalIgnoreCase )
				|| mat.Name.Contains( "ground_leaves", StringComparison.OrdinalIgnoreCase )
				|| mat.Name.Contains( "leaves_ground", StringComparison.OrdinalIgnoreCase )
				|| mat.Name.Contains( "garland", StringComparison.OrdinalIgnoreCase )
				|| mat.Name.Contains( "wreath", StringComparison.OrdinalIgnoreCase );
			if ( !isStaticFoliageProp && !isWater && !isLavaOrWaterSurface )
			{
				var windApplied = false;
				var hasWindTag = mat.Name.Contains( "_wind", StringComparison.OrdinalIgnoreCase )
					|| mat.Name.Contains( "_animated", StringComparison.OrdinalIgnoreCase )
					|| (mat.GlueFlags & 0x200u) != 0;
				if ( isWoodOrPot && hasWindTag )
				{
					// Wind-animated tree trunk: matches branch cantilever sway identically so canopies never detach.
					material.Set( "g_vR5WindParams", new Vector4( 3.0f, 1.15f, 0.0f, 190f ) );
					windApplied = true;
				}
				else if ( isFoliageMat )
				{
					var isTreeCanopy = mat.Name.Contains( "tree_", StringComparison.OrdinalIgnoreCase )
						|| mat.Name.Contains( "branch", StringComparison.OrdinalIgnoreCase )
						|| mat.Name.Contains( "pine", StringComparison.OrdinalIgnoreCase )
						|| mat.Name.Contains( "cherry_blossom", StringComparison.OrdinalIgnoreCase )
						|| mat.Name.Contains( "bamboo", StringComparison.OrdinalIgnoreCase )
						|| mat.Name.Contains( "palm", StringComparison.OrdinalIgnoreCase )
						|| resourceName.Contains( "/trees/", StringComparison.OrdinalIgnoreCase );
					var isHangingFoliage = mat.Name.Contains( "vine", StringComparison.OrdinalIgnoreCase )
						|| mat.Name.Contains( "ivy", StringComparison.OrdinalIgnoreCase )
						|| mat.Name.Contains( "moss", StringComparison.OrdinalIgnoreCase );
					var isGrassOrGroundPlant = mat.Name.Contains( "grass", StringComparison.OrdinalIgnoreCase )
						|| mat.Name.Contains( "clover", StringComparison.OrdinalIgnoreCase )
						|| mat.Name.Contains( "fern", StringComparison.OrdinalIgnoreCase )
						|| mat.Name.Contains( "ground_plant", StringComparison.OrdinalIgnoreCase )
						|| mat.Name.Contains( "farms_foliage", StringComparison.OrdinalIgnoreCase );
					if ( isTreeCanopy )
						material.Set( "g_vR5WindParams", new Vector4( 3.0f, 1.15f, 0.75f, 190f ) );
					else if ( isHangingFoliage )
						material.Set( "g_vR5WindParams", new Vector4( 1.4f, 1.25f, 0.45f, -48f ) );
					else if ( isGrassOrGroundPlant )
						material.Set( "g_vR5WindParams", new Vector4( 2.8f, 1.85f, 0.75f, 22f ) );
					else
						material.Set( "g_vR5WindParams", new Vector4( 1.9f, 1.45f, 0.55f, 42f ) );
					windApplied = true;
				}
				else if ( !isWoodOrPot && (mat.GlueFlags & 0x200u) != 0 && !isBlended && !additive
					&& (mat.Name.Contains( "banner", StringComparison.OrdinalIgnoreCase )
						|| mat.Name.Contains( "flag", StringComparison.OrdinalIgnoreCase )
						|| mat.Name.Contains( "cloth", StringComparison.OrdinalIgnoreCase )
						|| mat.Name.Contains( "tarp", StringComparison.OrdinalIgnoreCase )) )
				{
					material.Set( "g_vR5WindParams", new Vector4( 2.2f, 2.05f, 0.55f, -64f ) );
					windApplied = true;
				}
				if ( windApplied && material.Name is { } windMatName )
					_windAnimatedMaterials[windMatName] = 1;
			}

			// Thin-Film Iridescence (1818CC3EDA526E0C Seer hair LUT + FFD57820BB961E9D view-facing color shift)
			if ( hasIridescence )
			{
				material.Set( "g_vR5IridescentColor", new Vector4( 1f, 1f, 1f, 1f ) );
			}
			else if ( (mat.IridescentViewFacingColor.x + mat.IridescentViewFacingColor.y + mat.IridescentViewFacingColor.z) > 0.01f )
			{
				material.Set( "g_vR5IridescentColor", new Vector4( mat.IridescentViewFacingColor.x, mat.IridescentViewFacingColor.y, mat.IridescentViewFacingColor.z, 2f ) );
				material.Set( "g_flR5IridescentFalloff", mat.IridescentViewFacingFalloff );
			}

			// Anisotropic Specular Sheen (22 shaders / 608 mats: Legend hair, Ash armor, Revenant scarf, brushed metal)
			if ( hasAniso )
			{
				var stretch = mat.AnisoStretchAmount > 0.01f ? mat.AnisoStretchAmount : 0.45f;
				material.Set( "g_vR5AnisoParams", new Vector4( mat.AnisoCosSinTheta.x, mat.AnisoCosSinTheta.y, stretch, 1f ) );
			}

			// Layer 2 Emissive (molten rock / lava skybox / charred ember wood)
			var isCharredEmberMat = mat.Name.Contains( "charred_ember", StringComparison.OrdinalIgnoreCase )
				|| mat.Name.Contains( "bark_burnt", StringComparison.OrdinalIgnoreCase )
				|| (mat.Name.Contains( "burnt", StringComparison.OrdinalIgnoreCase ) && mat.Name.Contains( "foliage", StringComparison.OrdinalIgnoreCase ));
			if ( hasEmissive2 )
			{
				var em2 = (mat.Layer2EmissiveTint.x + mat.Layer2EmissiveTint.y + mat.Layer2EmissiveTint.z) > 0.001f
					? mat.Layer2EmissiveTint : Vector3.One;
				if ( isCharredEmberMat )
				{
					// Charred ember bark stores outdoor exposure-compensated ~10x HDR multipliers; calibrate down
					// to subtle smoldering ember cracks instead of turning whole trunks into solid bright gold.
					em2 = new Vector3( em2.x * 0.14f, em2.y * 0.08f, em2.z * 0.05f );
				}
				var maxEm2 = MathF.Max( em2.x, MathF.Max( em2.y, em2.z ) );
				if ( maxEm2 > 40f ) em2 *= 40f / maxEm2;
				material.Set( "g_vR5EmissiveTint2", new Vector4( em2.x, em2.y, em2.z, hasEmissiveMultiply2 ? 2f : 1f ) );
			}

			// Per-material fog scale (only override when explicitly non-default fractional value in CBuf)
			if ( mat.FogScale > 0.001f && mat.FogScale < 0.999f )
				material.Set( "g_flR5FogScale", mat.FogScale );

			if ( bound.Contains( "g_tEmissive" ) )
			{
				var em = isBreachGlass
					? Vector3.Zero
					: ((mat.EmissiveTint.x + mat.EmissiveTint.y + mat.EmissiveTint.z) > 0.001f ? mat.EmissiveTint : Vector3.One);
				if ( isEnergyDome )
					em = new Vector3( em.x * 0.72f, em.y * 0.82f, em.z * 0.92f );
				// Apex multiplies outdoor incandescent emissives by exposure compensation. Without it, lava & charred
				// ember bark (10, 7.18, 7.18) blow past ACES tonemapping into flat solid yellow/gold.
				var isLavaMat = isLava2Layer || isLavaFlowTrans
					|| mat.Name.Contains( "lava", StringComparison.OrdinalIgnoreCase )
					|| resourceName.Contains( "lava", StringComparison.OrdinalIgnoreCase );
				if ( isCharredEmberMat )
				{
					em = new Vector3( em.x * 0.14f, em.y * 0.08f, em.z * 0.05f );
				}
				else if ( isLavaMat )
				{
					var maxL = MathF.Max( em.x, MathF.Max( em.y, em.z ) );
					// Keep bright incandescent molten veins glowing through dark volcanic crust without blowing out to solid flat yellow!
					var scaleL = mat.EmissiveExposureMode >= 0.5f ? 0.48f : (maxL > 3f ? 0.68f : 0.90f);
					em *= scaleL;
					// Warm red-orange shift when superglow yellow-green channel pushes ACES toward neon yellow
					if ( em.y > em.x * 0.78f && em.z < em.x * 0.35f )
						em = new Vector3( em.x, em.y * 0.74f, em.z * 0.60f );
				}
				var maxEm = MathF.Max( em.x, MathF.Max( em.y, em.z ) );
				if ( maxEm > 60f )
					em *= 60f / maxEm;
				material.Set( "g_vR2EmissiveTint", new Vector4( em.x, em.y, em.z, (mat.UseAlphaModulateEmissive || additive || ledPanel) ? 1f : 0f ) );
			}
			else
			{
				material.Set( "g_vR2EmissiveTint", Vector4.Zero );
			}

			if ( isBlended && mat.AlphaEdgeFade.x > 0.01f && (MathF.Abs( mat.AlphaEdgeFade.y - 1f ) > 0.01f || MathF.Abs( mat.AlphaEdgeFade.z - 1f ) > 0.01f) )
				material.Set( "g_vR2AlphaEdgeFade", new Vector4( mat.AlphaEdgeFade.x, mat.AlphaEdgeFade.y, mat.AlphaEdgeFade.z, 1f ) );
			if ( isBlended && MathF.Abs( mat.AlphaDistanceFade.x ) > 1e-6f )
				material.Set( "g_vR2AlphaDistanceFade", new Vector3( mat.AlphaDistanceFade.x, mat.AlphaDistanceFade.y, 1f ) );
		}

		if ( isWater )
		{
			material.Set( "g_flR2Unlit", 0f );
			material.Set( "g_bFogEnabled", true );
			if ( !bound.Contains( "g_tColor" ) && (!mat.HasCBuf || mat.AlbedoTint == Vector3.One) )
				material.Set( "g_tColor", SolidColorTexture( new Vector3( 0.025f, 0.085f, 0.10f ) ) );
			material.Attributes.Set( "NeedsLightProbe", true );
			material.Attributes.Set( "UsesBakedLightingFromProbe", true );
			return material;
		}

		// Shader set feature flags from the shader set name (e.g. Unlit, Opam) when present.
		var isUnlitShader = false;
		if ( shaderName is { Length: > 0 } shdsName )
		{
			var features = Regex.Matches( shdsName.Split( '_' )[0], "[A-Z][a-z0-9]*" ).Select( m => m.Value ).ToHashSet();
			if ( features.Contains( "Unlit" ) )
			{
				material.Set( "g_flR2Unlit", 1f );
				isUnlitShader = true;
			}
			if ( features.Contains( "Opam" ) )
				material.Set( "g_flUseColorAlpha", 1f );
		}

		// Source 2 requires BOTH material attributes to bind LightProbeVolumes to static props, dynamic models, weapons, and Legends.
		// Lightmapped world geometry explicitly resets both to false in ApexMap.CreateLightmappedMaterial.
		var needsLightProbe = !additive && !isUnlitShader;
		material.Attributes.Set( "NeedsLightProbe", needsLightProbe );
		material.Attributes.Set( "UsesBakedLightingFromProbe", needsLightProbe );

		return material;
	}

	private static Texture flatNormal;
	private static Texture FlatNormal => flatNormal ??= Texture.Create( 1, 1 ).WithData( new byte[] { 128, 128, 255, 255 } ).Finish();
	private static readonly ConcurrentDictionary<float, Texture> solids = new();
	private static Texture SolidTexture( float value ) => solids.GetOrAdd( value, v =>
	{
		var b = (byte)Math.Clamp( Math.Round( v * 255 ), 0, 255 );
		return Texture.Create( 1, 1 ).WithData( new byte[] { b, b, b, 255 } ).Finish();
	} );
	private static readonly ConcurrentDictionary<uint, Texture> solidColors = new();
	private static Texture SolidColorTexture( Vector3 rgb )
	{
		var r = (byte)Math.Clamp( Math.Round( rgb.x * 255 ), 0, 255 );
		var g = (byte)Math.Clamp( Math.Round( rgb.y * 255 ), 0, 255 );
		var b = (byte)Math.Clamp( Math.Round( rgb.z * 255 ), 0, 255 );
		var key = ((uint)r << 16) | ((uint)g << 8) | b;
		return solidColors.GetOrAdd( key, _ => Texture.Create( 1, 1 ).WithData( new byte[] { r, g, b, 255 } ).Finish() );
	}
	private static byte LinearToSrgbByte( float v )
	{
		v = Math.Clamp( v, 0f, 1f );
		var s = v <= 0.0031308f ? v * 12.92f : 1.055f * MathF.Pow( v, 1f / 2.4f ) - 0.055f;
		return (byte)Math.Clamp( Math.Round( s * 255f ), 0, 255 );
	}
	private static Texture SolidSrgbColorTexture( Vector3 linearRgb )
	{
		var r = LinearToSrgbByte( linearRgb.x );
		var g = LinearToSrgbByte( linearRgb.y );
		var b = LinearToSrgbByte( linearRgb.z );
		var key = ((uint)r << 16) | ((uint)g << 8) | b;
		return solidColors.GetOrAdd( key, _ => Texture.Create( 1, 1 ).WithData( new byte[] { r, g, b, 255 } ).Finish() );
	}

	public Texture LoadTexture( ulong guid, int preferredPak = -1 )
	{
		if ( _assets.TryGetValue( guid, out var te ) && te.Pak == _activeMapPakIndex )
			_activeMapTextureGuids.TryAdd( guid, 0 );
		return _textures.GetOrAdd( guid, g => CreateTexture( g, preferredPak ) );
	}

	private static (ImageFormat Format, int BlockBytes, int BlockSize) GetFormat( int format ) => format switch
	{
		0 or 1 => (ImageFormat.DXT1, 8, 4),
		2 or 3 => (ImageFormat.DXT3, 16, 4),
		4 or 5 => (ImageFormat.DXT5, 16, 4),
		6 or 7 => (ImageFormat.ATI1N, 8, 4),
		8 or 9 => (ImageFormat.ATI2N, 16, 4),
		10 or 11 => (ImageFormat.BC6H, 16, 4),
		12 or 13 => (ImageFormat.BC7, 16, 4),
		14 => (ImageFormat.RGBA32323232F, 16, 1),
		20 => (ImageFormat.RGBA16161616F, 8, 1),
		31 or 32 => (ImageFormat.RGBA8888, 4, 1),
		53 or 54 => (ImageFormat.RGBA8888, 1, 1), // R8_UNORM expanded to RGBA8888 on upload
		_ => (ImageFormat.None, 0, 0),
	};

	private readonly record struct TextureLayout(
		int Width, int Height, int SourceFormat, ImageFormat Format, int BlockBytes, int BlockSize,
		int Permanent, int Streamed, int Optional, bool IsMixedSorting, bool IsCube, int ArraySize,
		ushort CompTypePacked, ushort[] CompressedBytes )
	{
		public bool ExpandR8 => SourceFormat is 53 or 54;
		public int Total => Permanent + Streamed + Optional;
		public int Faces => IsCube ? 6 : 1;
		public int Slices => IsCube ? 6 : ArraySize;
		public bool IsAtlasArray => !IsCube && ArraySize > 1;

		public (int Cols, int Rows) AtlasGrid()
		{
			if ( !IsAtlasArray ) return (1, 1);
			var cols = (int)MathF.Ceiling( MathF.Sqrt( ArraySize ) );
			var rows = (ArraySize + cols - 1) / cols;
			return (cols, rows);
		}

		public int SlicePitch( int mip ) => BlockBytes
			* ((Math.Max( 1, Width >> mip ) + BlockSize - 1) / BlockSize)
			* ((Math.Max( 1, Height >> mip ) + BlockSize - 1) / BlockSize);

		public int MipCompression( int mip ) => mip >= 0 && mip < 8 ? (CompTypePacked >> (2 * mip)) & 3 : 0;

		public int MipCompressedSize( int mip ) => mip >= 0 && mip < CompressedBytes.Length
			? (CompressedBytes[mip] + 1) << 12 : 0;

		public static TextureLayout? Read( int version, byte[] h )
		{
			if ( h is null || h.Length < 56 )
				return null;

			int width, height, sourceFormat, arraySize, layerCount, permanent, streamed, optional, swizzle;
			ushort compTypePacked = 0;
			var compressedBytes = new ushort[7];
			var mixed = version >= 9;

			if ( version <= 8 )
			{
				width = BinaryPrimitives.ReadUInt16LittleEndian( h.AsSpan( 0x10 ) );
				height = BinaryPrimitives.ReadUInt16LittleEndian( h.AsSpan( 0x12 ) );
				sourceFormat = BinaryPrimitives.ReadUInt16LittleEndian( h.AsSpan( 0x16 ) );
				swizzle = h[0x1C];
				optional = h[0x1D];
				arraySize = Math.Max( 1, (int)h[0x1E] );
				layerCount = h[0x1F];
				permanent = h[0x21];
				streamed = h[0x22];
			}
			else
			{
				sourceFormat = BinaryPrimitives.ReadUInt16LittleEndian( h.AsSpan( 0x08 ) );
				width = BinaryPrimitives.ReadUInt16LittleEndian( h.AsSpan( 0x0A ) );
				height = BinaryPrimitives.ReadUInt16LittleEndian( h.AsSpan( 0x0C ) );
				arraySize = Math.Max( 1, (int)h[0x10] );
				layerCount = h[0x11];
				swizzle = h[0x12];
				permanent = h[0x18];
				streamed = h[0x19];
				optional = h[0x1A];
				var compOffset = version >= 10 ? 0x1E : 0x1C;
				compTypePacked = BinaryPrimitives.ReadUInt16LittleEndian( h.AsSpan( compOffset ) );
				for ( var i = 0; i < 7; i++ )
					compressedBytes[i] = BinaryPrimitives.ReadUInt16LittleEndian( h.AsSpan( compOffset + 2 + i * 2 ) );
			}

			var (format, blockBytes, blockSize) = GetFormat( sourceFormat );
			var isCube = arraySize == 6 && (layerCount & 2) != 0 && width == height;
			if ( format == ImageFormat.None || width == 0 || height == 0 || swizzle != 0 )
				return null;
			if ( !isCube && (arraySize < 1 || arraySize > 64 || (layerCount & 2) != 0) )
				return null;

			return new( width, height, sourceFormat, format, blockBytes, blockSize,
				permanent, streamed, optional, mixed, isCube, arraySize, compTypePacked, compressedBytes );
		}
	}

	private static int ComputePermanentMipBytes( int version, byte[] header )
	{
		if ( TextureLayout.Read( version, header ) is not { } layout )
			return 0;
		var size = 0;
		for ( var mip = layout.Streamed + layout.Optional; mip < layout.Total; mip++ )
			size += ((layout.SlicePitch( mip ) + 15) & ~15) * layout.Slices;
		return size;
	}

	private string ResolveStarPakPath( string[] starpaks, int index )
	{
		if ( starpaks is null || index < 0 || index >= starpaks.Length )
			return null;
		var rel = starpaks[index].Replace( '\\', '/' ).TrimStart( '/' );
		if ( _fileSystem.FileExists( rel ) )
			return rel;
		var inWin64 = $"paks/Win64/{Path.GetFileName( rel )}";
		return _fileSystem.FileExists( inWin64 ) ? inWin64 : null;
	}

	private enum MipSourceKind : byte { Permanent, StarPak, OptStarPak }
	private readonly record struct MipLocation( MipSourceKind Source, long Offset, int StoredSize, int CompType, int UncompressedSize );

	private Texture CreateTexture( ulong guid, int preferredPak = -1 )
	{
		PakData pak;
		RPakFile.Asset asset;
		if ( _assets.TryGetValue( guid, out var entry ) && entry.Asset.Type == Txtr )
		{
			pak = Extract( entry.Pak );
			asset = entry.Asset;
		}
		else if ( preferredPak >= 0 && Extract( preferredPak ) is { } localPak
			&& localPak.AssetsByGuid.TryGetValue( guid, out var localAsset ) && localAsset.Type == Txtr )
		{
			pak = localPak;
			asset = localAsset;
		}
		else
		{
			return null;
		}
		if ( pak.GetTexture( guid ) is not { } texture
			|| TextureLayout.Read( texture.Version, texture.Header ) is not { } layout )
			return null;

		var (width, height, format) = (layout.Width, layout.Height, layout.Format);
		var (permanent, streamed, optional, total) = (layout.Permanent, layout.Streamed, layout.Optional, layout.Total);
		if ( total <= 0 )
			return null;

		static int Align16( int v ) => (v + 15) & ~15;

		var starpakPath = streamed > 0 && asset.StarpakOffset >= 0
			? ResolveStarPakPath( pak.StarPaks, asset.StarpakIndex ) : null;
		var optStarpakPath = optional > 0 && asset.OptStarpakOffset >= 0
			? ResolveStarPakPath( pak.OptStarPaks, asset.OptStarpakIndex ) : null;

		// Preserve high-frequency cutout and blend coverage through the streamed mip chain.
		var role = TextureRoleType( texture );
		var maxDim = role is 5 or 8 or 39 or 44 ? 4096
			: layout.SourceFormat is 10 or 11 || role is 37 or 45 ? 2048
			: layout.IsCube || role is 0 or 4 or 19 or 23 or 12 ? 1024 : 512;

		var first = 0;
		if ( optional > 0 && optStarpakPath is null )
			first = optional;
		if ( first < optional + streamed && streamed > 0 && starpakPath is null )
			first = optional + streamed;
		while ( first < total - 1 && ((width >> first) > maxDim || (height >> first) > maxDim) )
			first++;
		if ( first >= total )
			return null;

		var slices = layout.Slices;
		var locations = new MipLocation[total];
		long permOffset = 0;
		for ( var mip = total - 1; mip >= optional + streamed; --mip )
		{
			var alignedSlice = Align16( layout.SlicePitch( mip ) );
			var uncomp = slices > 1 ? alignedSlice * slices : layout.SlicePitch( mip );
			locations[mip] = new( MipSourceKind.Permanent, permOffset, uncomp, 0, uncomp );
			permOffset += alignedSlice * slices;
		}

		if ( layout.IsMixedSorting )
		{
			// v9/v10 retail PC: StarPak and OptStarPak mips are stored largest-to-smallest.
			long spOffset = asset.StarpakDataOffset;
			for ( var mip = optional; mip < optional + streamed; mip++ )
			{
				var alignedSlice = Align16( layout.SlicePitch( mip ) );
				var uncomp = slices > 1 ? alignedSlice * slices : layout.SlicePitch( mip );
				var comp = layout.MipCompression( mip );
				var stored = comp != 0 ? layout.MipCompressedSize( mip ) : alignedSlice * slices;
				locations[mip] = new( MipSourceKind.StarPak, spOffset, stored, comp, uncomp );
				spOffset += stored;
			}

			long optOffset = asset.OptStarpakDataOffset;
			for ( var mip = 0; mip < optional; mip++ )
			{
				var alignedSlice = Align16( layout.SlicePitch( mip ) );
				var uncomp = slices > 1 ? alignedSlice * slices : layout.SlicePitch( mip );
				var comp = layout.MipCompression( mip );
				var stored = comp != 0 ? layout.MipCompressedSize( mip ) : alignedSlice * slices;
				locations[mip] = new( MipSourceKind.OptStarPak, optOffset, stored, comp, uncomp );
				optOffset += stored;
			}
		}
		else
		{
			// v8: smallest-to-largest in StarPak.
			long spOffset = asset.StarpakDataOffset;
			for ( var mip = optional + streamed - 1; mip >= optional; --mip )
			{
				var alignedSlice = Align16( layout.SlicePitch( mip ) );
				var uncomp = slices > 1 ? alignedSlice * slices : layout.SlicePitch( mip );
				var stored = alignedSlice * slices;
				locations[mip] = new( MipSourceKind.StarPak, spOffset, stored, 0, uncomp );
				spOffset += stored;
			}
		}

		// Verify permanent mips are present if needed.
		if ( permOffset > texture.PermanentMips.Length )
			return null;

		var permData = texture.PermanentMips;
		var mipW = Math.Max( 1, width >> first );
		var mipH = Math.Max( 1, height >> first );

		// 6-face sky cubemaps (e.g. BC6H HDR skies/freedm_cubemap_skulltown): upload directly via TextureCubeBuilder.
		if ( layout.IsCube )
		{
			var loc = locations[first];
			var facePitch = layout.SlicePitch( first );
			var totalBytes = facePitch * 6;
			byte[] cubeData;
			if ( loc.Source == MipSourceKind.Permanent )
			{
				if ( loc.Offset + totalBytes > permData.Length )
					return null;
				cubeData = permData.AsSpan( checked((int)loc.Offset), totalBytes ).ToArray();
			}
			else
			{
				var spPath = loc.Source == MipSourceKind.OptStarPak ? optStarpakPath : starpakPath;
				if ( loc.CompType == 3 )
				{
					var compressed = new byte[loc.StoredSize];
					if ( !ReadStarPakExact( spPath, loc.Offset, compressed ) )
						return null;
					cubeData = OodleDecompressor.Decompress( compressed, totalBytes );
				}
				else
				{
					cubeData = new byte[totalBytes];
					if ( !ReadStarPakExact( spPath, loc.Offset, cubeData ) )
						return null;
				}
			}

			return new TextureCubeBuilder()
				.WithFormat( format )
				.WithSize( mipW, mipH )
				.WithData( cubeData, cubeData.Length )
				.WithMips( 1 )
				.WithStaticUsage()
				.Finish();
		}

		// Multi-slice Texture2DArray flipbooks (e.g. particle/smoke/smoke_puff_01_DB32 512x512x4 R8,
		// particle/wildlife/blackbird_side 128x128x16 BC7, particle/glows/flare_hex01_add_noz 256x256x4 DXT1):
		// pack slices into a cols x rows 2D sprite sheet atlas so every particle shader & flipbook UV works seamlessly.
		if ( layout.IsAtlasArray )
		{
			var (cols, rows) = layout.AtlasGrid();
			var arrFirst = first;
			while ( arrFirst < total - 1 && (cols * Math.Max( 1, width >> arrFirst ) > 2048 || rows * Math.Max( 1, height >> arrFirst ) > 2048) )
				arrFirst++;
			var sw0 = Math.Max( 1, width >> arrFirst );
			var sh0 = Math.Max( 1, height >> arrFirst );
			var atlasW = cols * sw0;
			var atlasH = rows * sh0;
			var bs = layout.BlockSize;
			var bb = layout.BlockBytes;
			var arrExpandR8 = layout.ExpandR8;
			var atlasMips = 1;
			while ( arrFirst + atlasMips < total )
			{
				var sw = width >> (arrFirst + atlasMips);
				var sh = height >> (arrFirst + atlasMips);
				if ( sw < bs || sh < bs || (sw % bs) != 0 || (sh % bs) != 0 )
					break;
				if ( (atlasW >> atlasMips) != cols * sw || (atlasH >> atlasMips) != rows * sh )
					break;
				atlasMips++;
			}

			return Texture.Create( atlasW, atlasH, format )
				.WithMipSource( atlasMips, ReadAtlasMips ).Finish();

			void ReadAtlasMips( TextureMipRequest request )
			{
				if ( _isShutdown )
					throw new ObjectDisposedException( nameof( ApexAssets ) );

				Stream spStream = null;
				Stream optStream = null;
				var forwardOrder = layout.IsMixedSorting;
				try
				{
					for ( var step = 0; step < request.Count; step++ )
					{
						var mip = request[forwardOrder ? step : (request.Count - 1 - step)];
						var srcMip = mip.Level + arrFirst;
						var loc = locations[srcMip];
						var sw = Math.Max( 1, width >> srcMip );
						var sh = Math.Max( 1, height >> srcMip );
						var alignedSlice = Align16( layout.SlicePitch( srcMip ) );
						byte[] rentedRaw = null;
						try
						{
							ReadOnlySpan<byte> raw;
							if ( loc.Source == MipSourceKind.Permanent )
							{
								var ofs = checked((int)loc.Offset);
								if ( ofs < 0 || ofs >= permData.Length )
									throw new IOException( $"Permanent atlas mip offset {ofs} out of range ({permData.Length})." );
								raw = permData.AsSpan( ofs, Math.Min( loc.UncompressedSize, permData.Length - ofs ) );
							}
							else
							{
								var isOpt = loc.Source == MipSourceKind.OptStarPak;
								var spPath = isOpt ? optStarpakPath : starpakPath;
								rentedRaw = ArrayPool<byte>.Shared.Rent( loc.UncompressedSize );
								if ( loc.CompType == 3 )
								{
									var rentedComp = ArrayPool<byte>.Shared.Rent( loc.StoredSize );
									try
									{
										if ( isOpt )
											ReadMipBatchStarPak( ref optStream, spPath, loc.Offset, rentedComp.AsSpan( 0, loc.StoredSize ) );
										else
											ReadMipBatchStarPak( ref spStream, spPath, loc.Offset, rentedComp.AsSpan( 0, loc.StoredSize ) );
										OodleDecompressor.Decompress( rentedComp.AsSpan( 0, loc.StoredSize ), rentedRaw, 0, loc.UncompressedSize );
									}
									finally
									{
										ArrayPool<byte>.Shared.Return( rentedComp );
									}
								}
								else
								{
									if ( isOpt )
										ReadMipBatchStarPak( ref optStream, spPath, loc.Offset, rentedRaw.AsSpan( 0, loc.UncompressedSize ) );
									else
										ReadMipBatchStarPak( ref spStream, spPath, loc.Offset, rentedRaw.AsSpan( 0, loc.UncompressedSize ) );
								}
								raw = rentedRaw.AsSpan( 0, loc.UncompressedSize );
							}

							mip.Data.Clear();
							if ( arrExpandR8 )
							{
								var dstStride = cols * sw * 4;
								for ( var s = 0; s < layout.ArraySize; s++ )
								{
									var sOfs = s * alignedSlice;
									if ( sOfs + sw * sh > raw.Length ) break;
									var cx = s % cols;
									var cy = s / cols;
									for ( var y = 0; y < sh; y++ )
									{
										var srcRow = raw.Slice( sOfs + y * sw, sw );
										var dstRowOfs = (cy * sh + y) * dstStride + cx * sw * 4;
										if ( dstRowOfs + sw * 4 > mip.Data.Length ) break;
										var dstRow = mip.Data.Slice( dstRowOfs, sw * 4 );
										for ( var x = 0; x < sw; x++ )
										{
											var v = srcRow[x];
											var d = x * 4;
											dstRow[d] = v;
											dstRow[d + 1] = v;
											dstRow[d + 2] = v;
											dstRow[d + 3] = v;
										}
									}
								}
							}
							else
							{
								var bx = (sw + bs - 1) / bs;
								var by = (sh + bs - 1) / bs;
								var rowBytes = bx * bb;
								var atlasRowBytes = cols * rowBytes;
								for ( var s = 0; s < layout.ArraySize; s++ )
								{
									var sOfs = s * alignedSlice;
									if ( sOfs + by * rowBytes > raw.Length ) break;
									var cx = s % cols;
									var cy = s / cols;
									for ( var y = 0; y < by; y++ )
									{
										var dstOfs = (cy * by + y) * atlasRowBytes + cx * rowBytes;
										if ( dstOfs + rowBytes > mip.Data.Length ) break;
										raw.Slice( sOfs + y * rowBytes, rowBytes ).CopyTo( mip.Data.Slice( dstOfs, rowBytes ) );
									}
								}
							}
						}
						finally
						{
							if ( rentedRaw is not null )
								ArrayPool<byte>.Shared.Return( rentedRaw );
						}
					}
				}
				finally
				{
					spStream?.Dispose();
					optStream?.Dispose();
				}
			}
		}

		var mipCount = total - first;

		var expandR8 = layout.ExpandR8;
		return Texture.Create( mipW, mipH, format )
			.WithMipSource( mipCount, ReadMips ).Finish();

		void ReadMips( TextureMipRequest request )
		{
			if ( _isShutdown )
				throw new ObjectDisposedException( nameof( ApexAssets ) );

			static void WriteR8AsRgba( ReadOnlySpan<byte> src, Span<byte> dst )
			{
				var n = Math.Min( src.Length, dst.Length / 4 );
				for ( var p = 0; p < n; p++ )
				{
					var v = src[p];
					var d = p * 4;
					dst[d] = v;
					dst[d + 1] = v;
					dst[d + 2] = v;
					dst[d + 3] = v;
				}
			}

			Stream spStream = null;
			Stream optStream = null;
			var forwardOrder = layout.IsMixedSorting;
			try
			{
				for ( var step = 0; step < request.Count; step++ )
				{
					var mip = request[forwardOrder ? step : (request.Count - 1 - step)];
					var loc = locations[mip.Level + first];
					if ( loc.Source == MipSourceKind.Permanent )
					{
						var ofs = checked((int)loc.Offset);
						var srcLen = expandR8 ? loc.UncompressedSize : mip.Data.Length;
						if ( ofs < 0 || ofs + srcLen > permData.Length )
							throw new IOException( $"Permanent mip range [{ofs}..{ofs + srcLen}) exceeds buffer ({permData.Length})." );
						var src = permData.AsSpan( ofs, srcLen );
						if ( expandR8 ) WriteR8AsRgba( src, mip.Data );
						else src.CopyTo( mip.Data );
						continue;
					}

					var isOpt = loc.Source == MipSourceKind.OptStarPak;
					var spPath = isOpt ? optStarpakPath : starpakPath;
					if ( loc.CompType == 3 )
					{
						var rentedComp = ArrayPool<byte>.Shared.Rent( loc.StoredSize );
						var rentedDecomp = ArrayPool<byte>.Shared.Rent( loc.UncompressedSize );
						try
						{
							if ( isOpt )
								ReadMipBatchStarPak( ref optStream, spPath, loc.Offset, rentedComp.AsSpan( 0, loc.StoredSize ) );
							else
								ReadMipBatchStarPak( ref spStream, spPath, loc.Offset, rentedComp.AsSpan( 0, loc.StoredSize ) );
							OodleDecompressor.Decompress( rentedComp.AsSpan( 0, loc.StoredSize ), rentedDecomp, 0, loc.UncompressedSize );
							if ( expandR8 ) WriteR8AsRgba( rentedDecomp.AsSpan( 0, loc.UncompressedSize ), mip.Data );
							else rentedDecomp.AsSpan( 0, mip.Data.Length ).CopyTo( mip.Data );
						}
						finally
						{
							ArrayPool<byte>.Shared.Return( rentedComp );
							ArrayPool<byte>.Shared.Return( rentedDecomp );
						}
					}
					else if ( expandR8 )
					{
						var rentedRaw = ArrayPool<byte>.Shared.Rent( loc.UncompressedSize );
						try
						{
							if ( isOpt )
								ReadMipBatchStarPak( ref optStream, spPath, loc.Offset, rentedRaw.AsSpan( 0, loc.UncompressedSize ) );
							else
								ReadMipBatchStarPak( ref spStream, spPath, loc.Offset, rentedRaw.AsSpan( 0, loc.UncompressedSize ) );
							WriteR8AsRgba( rentedRaw.AsSpan( 0, loc.UncompressedSize ), mip.Data );
						}
						finally
						{
							ArrayPool<byte>.Shared.Return( rentedRaw );
						}
					}
					else
					{
						if ( isOpt )
							ReadMipBatchStarPak( ref optStream, spPath, loc.Offset, mip.Data );
						else
							ReadMipBatchStarPak( ref spStream, spPath, loc.Offset, mip.Data );
					}
				}
			}
			finally
			{
				spStream?.Dispose();
				optStream?.Dispose();
			}
		}
	}

	/// <summary>
	/// Resolves an <c>AE_CL_CREATE_PROP</c> sequence path (e.g. <c>props/bottle_01/bottle_01_w/inspect_01</c>) to the
	/// exact RPak <c>.rmdl</c> model that owns that <c>aseq</c>, building a lazy reverse index once on first use.
	/// </summary>
	public string ResolvePropModelForSequence( string animSeqPath )
	{
		if ( string.IsNullOrWhiteSpace( animSeqPath ) )
			return null;

		var norm = animSeqPath.Replace( '\\', '/' ).TrimStart( '/' );
		if ( norm.StartsWith( "animseq/", StringComparison.OrdinalIgnoreCase ) )
			norm = norm[8..];
		if ( norm.EndsWith( ".rseq", StringComparison.OrdinalIgnoreCase ) )
			norm = norm[..^5];

		EnsurePropSeqIndex();
		if ( _propSeqToModel.TryGetValue( norm, out var exact ) )
			return exact;

		var slash = norm.LastIndexOf( '/' );
		var tail = slash >= 0 ? norm[(slash + 1)..] : norm;
		if ( !string.IsNullOrEmpty( tail ) && _propTailToModel.TryGetValue( tail, out var byTail ) )
			return byTail;

		return null;
	}

	public void EnsurePropSeqIndex()
	{
		if ( _propSeqToModel is not null )
			return;
		lock ( _propIndexLock )
		{
			if ( _propSeqToModel is not null )
				return;

			var exact = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			var tail = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			var seqNameCache = new Dictionary<ulong, string>();

			string NormalizeSeq( ulong guid )
			{
				if ( seqNameCache.TryGetValue( guid, out var cached ) )
					return cached;
				var n = GetAnimSeq( guid )?.Name ?? "";
				n = n.Replace( '\\', '/' ).TrimStart( '/' );
				if ( n.StartsWith( "animseq/", StringComparison.OrdinalIgnoreCase ) ) n = n[8..];
				if ( n.EndsWith( ".rseq", StringComparison.OrdinalIgnoreCase ) ) n = n[..^5];
				seqNameCache[guid] = n;
				return n;
			}

			void Register( ulong seqGuid, string modelPath )
			{
				var n = NormalizeSeq( seqGuid );
				if ( string.IsNullOrEmpty( n ) )
					return;
				exact.TryAdd( n, modelPath );
				var slash = n.LastIndexOf( '/' );
				if ( slash >= 0 && slash + 1 < n.Length )
					tail.TryAdd( n[(slash + 1)..], modelPath );
			}

			foreach ( var mp in _modelGuidsByPath.Keys )
			{
				if ( !mp.StartsWith( "mdl/props/", StringComparison.OrdinalIgnoreCase )
					&& !mp.StartsWith( "mdl/creatures/", StringComparison.OrdinalIgnoreCase )
					&& !mp.StartsWith( "mdl/weapons/", StringComparison.OrdinalIgnoreCase )
					&& !mp.StartsWith( "mdl/techart/mshop/props/", StringComparison.OrdinalIgnoreCase ) )
					continue;

				if ( !_modelGuidsByPath.TryGetValue( mp, out var guid ) || !_assets.TryGetValue( guid, out var entry ) )
					continue;
				// Only scan already-resident core/weapon RPaks (100% of inspect props live in common/common_mp);
				// never synchronously decompress 26 Legend skin RPaks or map RPaks mid-inspect!
				var pakCat = entry.Pak >= 0 && entry.Pak < _paks.Count ? ClassifyPak( _paks[entry.Pak] ) : PakCategory.Other;
				if ( pakCat is PakCategory.Legend or PakCategory.Map )
					continue;
				if ( GetModelRecord( guid ) is not { } rec )
					continue;

				if ( rec.AnimSeqGuids is not null )
				{
					foreach ( var sg in rec.AnimSeqGuids )
						Register( sg, mp );
				}
				if ( rec.AnimRigGuids is not null )
				{
					foreach ( var rg in rec.AnimRigGuids )
					{
						var rrec = GetAnimRig( rg );
						if ( rrec?.AnimSeqGuids is null ) continue;
						foreach ( var sg in rrec.AnimSeqGuids )
							Register( sg, mp );
					}
				}
			}

			_propTailToModel = tail;
			_propSeqToModel = exact;
		}
	}
}
