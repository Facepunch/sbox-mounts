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
}

public sealed class CatalogObject
{
	public required ulong PrototypeId { get; init; }
	public required string Name { get; init; }
	public required string PackDir { get; init; }
	public required string MountPath { get; init; }
	public required List<TgiKey> ModelBlocks { get; init; }
	/// <summary>All resolved variant materials across meshes (default-variant entry first per mesh).</summary>
	public required List<ResolvedMaterial> Materials { get; init; }
	public required List<ResolvedMaterial> DefaultMaterials { get; init; }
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
		var packages = new List<DbpfPackage>();
		foreach ( var rel in files.EnumeratePackages() )
		{
			try { packages.Add( DbpfPackage.Open( () => files.Open( rel ), rel ) ); }
			catch ( Exception ex ) { logWarning?.Invoke( $"skipping package {rel}: {ex.Message}" ); }
		}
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

	class VariantInfo
	{
		public required TgiKey ObjcKey { get; init; }
		public required ObjcInfo Objc { get; init; }
		public required ObjdInfo Objd { get; init; }
		public required string PackDir { get; init; }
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
			var variants = new Dictionary<uint, VariantInfo>();
			foreach ( var (key, info, packDir) in members )
			{
				if ( !objdByInstance.TryGetValue( key.Instance, out var objd ) ) continue;
				uint variantHash = Fnv.Hash32( objd.MaterialVariant ?? "" );
				if ( !variants.ContainsKey( variantHash ) )
					variants[variantHash] = new VariantInfo { ObjcKey = key, Objc = info, Objd = objd, PackDir = packDir };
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

			var modelBlocks = rep.Objd.ModelKeys.Where( k => k.Type > 0 ).ToList();
			if ( modelBlocks.Count == 0 ) continue;

			string mountPath = $"objects/{rep.PackDir}/{NormalizeName( name )}.vmdl";
			if ( !usedPaths.Add( mountPath ) )
				mountPath = $"objects/{rep.PackDir}/{NormalizeName( name )}-{rep.ObjcKey.Instance:X8}.vmdl";

			var (materials, defaults) = ResolveObjectMaterials( set, resolve, modelBlocks, variants, strings, logWarning );
			objects.Add( new CatalogObject
			{
				PrototypeId = proto,
				Name = name,
				PackDir = rep.PackDir,
				MountPath = mountPath,
				ModelBlocks = modelBlocks,
				Materials = materials,
				DefaultMaterials = defaults,
			} );
		}
		objects.Sort( ( a, b ) => string.Compare( a.MountPath, b.MountPath, StringComparison.OrdinalIgnoreCase ) );
		return objects;
	}

	static (List<ResolvedMaterial> All, List<ResolvedMaterial> Defaults) ResolveObjectMaterials(
		PackageSet set,
		Func<TgiKey, byte[]?> resolve,
		List<TgiKey> modelBlocks,
		Dictionary<uint, VariantInfo> variants,
		Dictionary<uint, string> strings,
		Action<string>? logWarning )
	{
		var all = new List<ResolvedMaterial>();
		var defaults = new List<ResolvedMaterial>();
		var meshes = LoadMeshHeaders( set, resolve, modelBlocks, logWarning );
		for ( int meshIndex = 0; meshIndex < meshes.Count; meshIndex++ )
		{
			var mesh = meshes[meshIndex];
			var resolved = ResolveMeshMaterials( mesh, meshIndex, variants, strings );
			if ( resolved.Count > 0 ) defaults.Add( resolved[0] );
			all.AddRange( resolved );
		}
		return ( all, defaults );
	}

	static List<ResolvedMaterial> ResolveMeshMaterials( DecodedMesh mesh, int meshIndex, Dictionary<uint, VariantInfo> variants, Dictionary<uint, string> strings )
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
				VariantInfo variant = entry.VariantId != 0 && variants.TryGetValue( entry.VariantId, out var v )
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
