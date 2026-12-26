using System;
using System.Collections.Generic;
using System.Linq;
using TheSims4.Dbpf;

namespace TheSims4.Resources;

public sealed class ResolvedMaterial
{
	public required TgiKey VariantInstance { get; init; }
	public required string VariantName { get; init; }
	public TgiKey? MaterialDefinitionKey { get; init; }
	public MatdInfo? Definition { get; init; }
	public required int MeshIndex { get; init; }
	public TgiKey? Diffuse => Definition?.TextureParam( "DiffuseMap" );
	public TgiKey? Alpha => Definition?.TextureParam( "AlphaMap" );
	public TgiKey? Normal => Definition?.TextureParam( "NormalMap" );
	public TgiKey? Specular => Definition?.TextureParam( "SpecularMap" ) ?? Definition?.TextureParam( "SpecMap" );
	public float? Shininess => Definition?.FirstFloat( "Shininess" );
	public uint ShaderHash => Definition?.ShaderHash ?? 0;
	public TgiKey? Emissive => Definition?.TextureParam( "EmissionMap" ) ?? Definition?.TextureParam( "SelfIlluminationMap" );
	public float? AlphaMaskThreshold => Definition?.FirstFloat( "AlphaMaskThreshold" );
	public bool UseDiffuseForAlphaTest => ( Definition?.FirstFloat( "UseDiffuseForAlphaTest" ) ?? 0f ) > 0f;
	public float? Transparency => Definition?.FirstFloat( "Transparency" );
	public float? EmissiveScale => Definition?.FirstFloat( "EmissiveBloomMultiplier" ) ?? Definition?.FirstFloat( "EmissiveLightMultiplier" );
	public float? NormalScale => Definition?.FirstFloat( "NormalMapScale" ) ?? Definition?.FirstFloat( "NormalBumpScale" );
	public float[]? DiffuseTint => Definition?.FloatParam( "Diffuse" );
}

public sealed class CatalogObject
{
	public required ulong PrototypeId { get; init; }
	public required string Name { get; init; }
	public required string PackDir { get; init; }
	public required string MountPath { get; init; }
	public required List<TgiKey> ModelBlocks { get; init; }
	/// Swatch variants in this prototype group (same instance set the exporter used); materials resolve lazily from these.
	public required List<CatalogVariant> Variants { get; init; }
	public TgiKey? FallbackKey { get; init; }
}

public sealed class CatalogVariant
{
	public required TgiKey ObjcKey { get; init; }
	public required ObjcInfo Objc { get; init; }
	public required ObjdInfo Objd { get; init; }
	public required string PackDir { get; init; }
}

/// <summary>Catalog enumeration equivalent of the exporter's game-file table walk:
/// OBJC entries grouped by PrototypeId; per-group OBJD MaterialVariant hashes form the variant
/// table; mesh materials resolved with the exporter's filtering/ordering/fallback rules.
/// Index-time work reads OBJC/OBJD headers and MATD/MATS params only (no vertex decode).</summary>
public sealed class SimsCatalog
{
	public required PackageSet Packages { get; init; }
	public required IReadOnlyDictionary<uint, string> Strings { get; init; }
	public required List<CatalogObject> Objects { get; init; }

	Func<TgiKey, byte[]?> Resolve => key => Packages.Read( key );

	public static SimsCatalog Build( IGameFiles files, Action<string>? logWarning = null )
	{
		return BuildFromPackages( OpenPackages( files, logWarning ), files, logWarning );
	}

	/// <summary>Open every enumerated package (index only). Glue may parallelize this loop and pass the results to BuildFromPackages.</summary>
	public static List<DbpfPackage> OpenPackages( IGameFiles files, Action<string>? logWarning = null )
	{
		var packages = new List<DbpfPackage>();
		foreach ( var rel in files.EnumeratePackages() )
		{
			try { packages.Add( DbpfPackage.Open( () => files.Open( rel ), rel ) ); }
			catch ( Exception ex ) { logWarning?.Invoke( "skipping package " + rel + ": " + ex.Message ); }
		}
		return packages;
	}

	/// <summary>Build the catalog from already-opened packages. Index-time work is package
	/// indexes, string tables, OBJC/OBJD headers only; mesh/material resolution is lazy (loaders).</summary>
	public static SimsCatalog BuildFromPackages( List<DbpfPackage> packages, IGameFiles files, Action<string>? logWarning = null )
	{
		var set = new PackageSet( packages );
		var strings = BuildStringTable( packages );
		var objects = EnumerateObjects( set, strings, logWarning );
		return new SimsCatalog { Packages = set, Strings = strings, Objects = objects };
	}

	static Dictionary<uint, string> BuildStringTable( List<DbpfPackage> packages )
	{
		// Prefer English tables: STBL keys are per-language content hashes, merging all
		// languages would let an arbitrary locale win. Fall back to all if no ENG_US found.
		bool anyEnglish = packages.Any( p => p.SourceName.Contains( "ENG_US", StringComparison.OrdinalIgnoreCase ) );
		var strings = new Dictionary<uint, string>();
		foreach ( var pkg in packages )
		{
			bool english = pkg.SourceName.Contains( "ENG_US", StringComparison.OrdinalIgnoreCase );
			if ( anyEnglish && !english ) continue;
			foreach ( var (pkg2, entry) in new PackageSetLite( pkg ).FindAll( ResourceTypes.Stbl ) )
			{
				try
				{
					foreach ( var (key, value) in StblParser.ParseEntries( pkg2.Read( entry ) ) )
						if ( !strings.ContainsKey( key ) ) strings[key] = value;
				}
				catch ( Exception ) { /* corrupt string package: skip */ }
			}
		}
		return strings;
	}

	// Minimal per-package view so BuildStringTable does not need a second full PackageSet.
	sealed class PackageSetLite
	{
		readonly DbpfPackage pkg;
		public PackageSetLite( DbpfPackage pkg ) => this.pkg = pkg;
		public IEnumerable<(DbpfPackage, DbpfEntry)> FindAll( uint type ) => pkg.Entries.Where( e => e.Key.Type == type ).Select( e => ( pkg, e ) );
	}

	public static string NormalizeName( string name )
	{
		var chars = name.Trim().ToLowerInvariant()
			.Select( c => char.IsLetterOrDigit( c ) ? c : '-' ).ToArray();
		var collapsed = new List<char>();
		bool lastDash = false;
		foreach ( var c in chars )
		{
			if ( c == '-' ) { if ( lastDash ) continue; lastDash = true; } else lastDash = false;
			collapsed.Add( c );
		}
		return new string( collapsed.ToArray() ).Trim( '-' );
	}

	/// <summary>Category folder from OBJC BuyCat tags: "group/sub" (e.g. "ee/tv"),
	/// preferring a specific (non-Misc) tag; "misc/uncategorized" when no BuyCat tag exists.</summary>
	public static string CategoryFolder( System.Collections.Generic.IReadOnlyList<uint> tags )
	{
		string? misc = null;
		foreach ( var tag in tags )
		{
			if ( !BuyCatTags.ByValue.TryGetValue( tag, out var tagName ) ) continue;
			string rest = tagName.StartsWith( "BuyCat" ) ? tagName[6..] : tagName;
			int cut = rest.IndexOf( '_' );
			string group = cut > 0 ? rest[..cut].ToLowerInvariant() : "misc";
			string sub = cut > 0 ? rest[( cut + 1 )..] : rest;
			string folder = group + "/" + NormalizeName( sub.Replace( '_', ' ' ) );
			if ( !sub.StartsWith( "Misc", StringComparison.OrdinalIgnoreCase ) )
				return folder;
			misc ??= folder;
		}
		return misc ?? "misc/uncategorized";
	}

	static string PackDirOf( string sourceName )
	{
		var first = sourceName.Replace( '\\', '/' ).Split( '/' )[0];
		return first.Equals( "Data", StringComparison.OrdinalIgnoreCase ) ? "base" : first.ToLowerInvariant();
	}

	static bool IsFullBuildPackage( string sourceName )
	{
		var name = sourceName.Replace( '\\', '/' );
		name = name[( name.LastIndexOf( '/' ) + 1 )..];
		return name.Contains( "FullBuild", StringComparison.OrdinalIgnoreCase );
	}


	static List<CatalogObject> EnumerateObjects( PackageSet set, Dictionary<uint, string> strings, Action<string>? logWarning )
	{
		Func<TgiKey, byte[]?> resolve = key => set.Read( key );

		// OBJD payloads by instance (first package wins).
		var objdByInstance = new Dictionary<ulong, ObjdInfo>();
		foreach ( var (pkg, entry) in set.FindAll( ResourceTypes.Objd ) )
		{
			if ( objdByInstance.ContainsKey( entry.Key.Instance ) ) continue;
			try
			{
				var payload = pkg.Read( entry );
				objdByInstance[entry.Key.Instance] = ObjdInfo.Parse( payload );
			}
			catch ( Exception ) { }
		}

		// OBJC groups by PrototypeId. Catalog resources ship in *FullBuild* packages; if none
		// are present (unexpected layout), fall back to all packages.
		bool anyFullBuild = set.Packages.Any( p => IsFullBuildPackage( p.SourceName ) );
		var groups = new Dictionary<ulong, List<(TgiKey Key, ObjcInfo Info, string PackDir)>>();
		foreach ( var (pkg, entry) in set.FindAll( ResourceTypes.Objc ) )
		{
			if ( anyFullBuild && !IsFullBuildPackage( pkg.SourceName ) ) continue;
			ObjcInfo info;
			try { info = ObjcParser.Parse( pkg.Read( entry ) ); }
			catch ( Exception ) { continue; }
			ulong proto = info.PrototypeId != 0 ? info.PrototypeId : entry.Key.Instance;
			if ( !groups.TryGetValue( proto, out var list ) ) groups[proto] = list = new();
			list.Add( ( entry.Key, info, PackDirOf( pkg.SourceName ) ) );
		}

		var objects = new List<CatalogObject>();
		var usedPaths = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (proto, members) in groups )
		{
			var variants = new Dictionary<uint, CatalogVariant>();
			foreach ( var (key, info, packDir) in members )
			{
				if ( !objdByInstance.TryGetValue( key.Instance, out var objd ) ) continue;
				uint variantHash = Fnv.Hash32( objd.MaterialVariant ?? "" );
				if ( !variants.ContainsKey( variantHash ) )
					variants[variantHash] = new CatalogVariant { ObjcKey = key, Objc = info, Objd = objd, PackDir = packDir };
			}
			if ( variants.Count == 0 ) continue;

			// Representative: lowest sort field, then lowest instance (exporter ordering).
			var ordered = variants.Values
				.OrderBy( v => v.Objc.SortField )
				.ThenBy( v => v.ObjcKey.Instance )
				.ToList();
			var rep = ordered[0];
			string name = strings.TryGetValue( rep.Objc.NameHash, out var n ) ? n : ( rep.Objd.Name ?? "" );
			if ( string.IsNullOrWhiteSpace( name ) ) continue;

			// Build-mode ("-bm") representatives can point at phantom MODLs that exist in no
			// package; fall back to the first variant (sort order) whose model resolves.
			var modelBlocks = ordered
				.Select( v => v.Objd.ModelKeys.Where( k => k.Type > 0 ).ToList() )
				.FirstOrDefault( blocks => blocks.Any( k => set.Find( k ) != null ) );
			if ( modelBlocks == null || !modelBlocks.Any( k => set.Find( k ) != null ) )
			{
				// -bm build-mode entries point at phantom MODLs; their OBJC FallbackObject
				// (usually the base object's OBJD) carries the real model.
				if ( rep.Objc.FallbackObject is { } fb && objdByInstance.TryGetValue( fb.Instance, out var fbObjd ) )
					modelBlocks = fbObjd.ModelKeys.Where( k => k.Type > 0 ).ToList();
				modelBlocks ??= rep.Objd.ModelKeys.Where( k => k.Type > 0 ).ToList();
			}
			if ( modelBlocks.Count == 0 ) continue;

			string category = CategoryFolder( rep.Objc.Tags );
			string mountPath = $"objects/{category}/{NormalizeName( name )}.vmdl";
			if ( !usedPaths.Add( mountPath ) )
				mountPath = $"objects/{category}/{NormalizeName( name )}-{rep.ObjcKey.Instance:X8}.vmdl";

			objects.Add( new CatalogObject
			{
				PrototypeId = proto,
				Name = name,
				PackDir = rep.PackDir,
				MountPath = mountPath,
				ModelBlocks = modelBlocks,
				Variants = variants.Values.ToList(),
				FallbackKey = rep.Objc.FallbackObject,
			} );
		}
		objects.Sort( ( a, b ) => string.Compare( a.MountPath, b.MountPath, StringComparison.OrdinalIgnoreCase ) );
		return objects;
	}

	/// Per-mesh resolved materials for one object, slot 0 = default variant, in exporter order.
	/// Parsing MODL/MLOD headers and MATD params happens here, on first use - not at mount indexing time.
	public static List<List<ResolvedMaterial>> ResolveMaterialsByMesh( PackageSet set, CatalogObject obj, IReadOnlyDictionary<uint, string> strings, Action<string>? logWarning = null )
	{
		Func<TgiKey, byte[]?> resolve = key => set.Read( key );
		var variants = new Dictionary<uint, CatalogVariant>();
		foreach ( var v in obj.Variants )
			variants.TryAdd( Fnv.Hash32( v.Objd.MaterialVariant ?? "" ), v );
		var meshes = LoadMeshHeaders( set, resolve, obj.ModelBlocks, logWarning );
		var result = new List<List<ResolvedMaterial>>( meshes.Count );
		for ( int i = 0; i < meshes.Count; i++ )
			result.Add( ResolveMeshMaterials( meshes[i], i, variants, strings ) );
		return result;
	}

	static List<ResolvedMaterial> ResolveMeshMaterials( DecodedMesh mesh, int meshIndex, Dictionary<uint, CatalogVariant> variants, IReadOnlyDictionary<uint, string> strings )
	{
		var result = new List<ResolvedMaterial>();
		if ( mesh.MaterialSet != null )
		{
			var candidates = mesh.MaterialSet.Entries
				.Where( e => e.VariantId != 0 && e.StateId == 0 && variants.ContainsKey( e.VariantId ) && e.Definition != null )
				.OrderBy( e => variants[e.VariantId].Objc.SortField )
				.ThenBy( e => variants[e.VariantId].ObjcKey.Instance )
				.ToList();
			if ( candidates.Count == 0 )
				candidates = mesh.MaterialSet.Entries
					.Where( e => e.VariantId == 0 && e.StateId == 0 && e.Definition != null )
					.ToList();
			foreach ( var entry in candidates )
			{
				CatalogVariant variant = entry.VariantId != 0 && variants.TryGetValue( entry.VariantId, out var v )
					? v
					: variants.Values.OrderBy( x => x.Objc.SortField ).ThenBy( x => x.ObjcKey.Instance ).First();
				string variantName = strings.TryGetValue( variant.Objc.NameHash, out var vn ) ? vn : variant.Objd.Name ?? "";
				result.Add( new ResolvedMaterial
				{
					VariantInstance = variant.ObjcKey,
					VariantName = variantName,
					MaterialDefinitionKey = entry.MaterialKey,
					Definition = entry.Definition,
					MeshIndex = meshIndex,
				} );
			}
		}
		else if ( mesh.MaterialDefinition != null )
		{
			var rep = variants.Values.OrderBy( v => v.Objc.SortField ).ThenBy( v => v.ObjcKey.Instance ).First();
			result.Add( new ResolvedMaterial
			{
				VariantInstance = rep.ObjcKey,
				VariantName = strings.TryGetValue( rep.Objc.NameHash, out var vn ) ? vn : rep.Objd.Name ?? "",
				MaterialDefinitionKey = mesh.MaterialKey,
				Definition = mesh.MaterialDefinition,
				MeshIndex = meshIndex,
			} );
		}
		return result;
	}

	/// <summary>Load MODL -> best LOD -> MLOD mesh headers (materials resolved, no vertex decode).</summary>
	public static List<DecodedMesh> LoadMeshHeaders( PackageSet set, Func<TgiKey, byte[]?> resolve, List<TgiKey> modelBlocks, Action<string>? logWarning )
	{
		foreach ( var blockKey in modelBlocks )
		{
			try
			{
				var payload = resolve( blockKey );
				if ( payload == null || payload.Length == 0 ) continue;
				var container = RcolContainer.Parse( payload );
				if ( container.RootTag != "MODL" ) container = RcolContainer.FromRawChunk( payload );
				var modl = ModlInfo.Parse( container );
				var lod = modl.Lods
					.Where( l => !l.IsSunShadow )
					.OrderBy( l => l.Id )
					.FirstOrDefault();
				if ( lod == null ) continue;
				return LoadMlodMeshes( container, lod.BlockRef, resolve, decodeGeometry: false );
			}
			catch ( Exception ex ) { logWarning?.Invoke( "model block " + blockKey + ": " + ex.Message ); }
		}
		return new List<DecodedMesh>();
	}

	/// <summary>Resolve a MODL LOD block ref (embedded chunk or delayed MLOD resource) and parse its meshes.</summary>
	public static List<DecodedMesh> LoadMlodMeshes( RcolContainer modlContainer, uint blockRef, Func<TgiKey, byte[]?> resolve, bool decodeGeometry )
	{
		if ( modlContainer.TryGetChunkData( blockRef, out var chunk ) )
			return MlodParser.Parse( chunk, modlContainer, resolve, decodeGeometry );
		var key = modlContainer.ResolveRefKey( blockRef );
		if ( key is { } tgi )
		{
			var payload = resolve( tgi );
			if ( payload == null ) return new List<DecodedMesh>();
			var container = RcolContainer.Parse( payload );
			if ( container.RootTag != "MLOD" ) container = RcolContainer.FromRawChunk( payload );
			return MlodParser.Parse( container.RootData, container, resolve, decodeGeometry );
		}
		return new List<DecodedMesh>();
	}

	/// Full vertex decode for a catalog object (first usable model block, best LOD).
	public static List<DecodedMesh> LoadDecodedMeshes( PackageSet set, List<TgiKey> modelBlocks, Action<string>? logWarning = null )
	{
		Func<TgiKey, byte[]?> resolve = key => set.Read( key );
		foreach ( var blockKey in modelBlocks )
		{
			try
			{
				var payload = resolve( blockKey );
				if ( payload == null || payload.Length == 0 ) continue;
				var container = RcolContainer.Parse( payload );
				if ( container.RootTag != "MODL" ) container = RcolContainer.FromRawChunk( payload );
				var modl = ModlInfo.Parse( container );
				var lod = modl.Lods.Where( l => !l.IsSunShadow ).OrderBy( l => l.Id ).FirstOrDefault();
				if ( lod == null ) continue;
				return LoadMlodMeshes( container, lod.BlockRef, resolve, decodeGeometry: true );
			}
			catch ( Exception ex ) { logWarning?.Invoke( "model block " + blockKey + ": " + ex.Message ); }
		}
		return new List<DecodedMesh>();
	}
}
