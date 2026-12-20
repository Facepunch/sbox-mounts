using System;
using UnrealEngine4.Formats;

namespace UnrealEngine4;

public sealed class TowerUniteMount : BaseGameMount, IUe4BulkSource, IUe4MaterialContext, IUe4WorldContext
{
	const long AppId = 394690;
	const string MainPakPath = "Tower/Content/Paks/pakchunk0-WindowsNoEditor.pak";
	const string OptionalPakPath = "Tower/Content/Paks/pakchunk0optional-WindowsNoEditor.pak";
	const string RegistryPath = "Tower/AssetRegistry.bin";

	struct EntryRef
	{
		public PakArchive Archive;
		public PakEntry Entry;
	}

	BaseFileSystem _files = null!;
	PakArchive? _mainPak;
	PakArchive? _optionalPak;
	readonly Dictionary<string, EntryRef> _entries = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, AssetRecord> _assets = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Model> _modelVariants = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, List<UeAnimationInfo>> _animationsBySkeleton = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, UeSkeletonData?> _skeletonCache = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, UeAnimSequenceData?> _animationCache = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, UeAnimationSource?> _animationSourceCache = new( StringComparer.OrdinalIgnoreCase );
	readonly object _cacheLock = new();

	internal sealed record UeAnimationSource( string SkeletonPackage, UeSkeletonData? Skeleton, IReadOnlyList<UeAnimationInfo> Animations );

	internal readonly record struct UeAnimationInfo( string PackagePath, string Name, int NumFrames, float SequenceLength, bool Additive );

	public override string Ident => "towerunite";
	public override string Title => "Tower Unite";
	public override long? SteamAppId => AppId;

	protected override void Initialize( InitializeContext context )
	{
		_files = context.GetFileSystem( AppId );
		IsInstalled = _files?.FileExists( MainPakPath ) == true;
	}

	protected override Task Mount( MountContext context )
	{
		ReleaseResources();

		var mainStream = _files.OpenRead( MainPakPath );
		_mainPak = new PakArchive( mainStream, MainPakPath );
		foreach ( var entry in _mainPak.Entries.Values )
			_entries[entry.Path] = new EntryRef { Archive = _mainPak, Entry = entry };

		if ( _files.FileExists( OptionalPakPath ) )
		{
			try
			{
				var optionalStream = _files.OpenRead( OptionalPakPath );
				_optionalPak = new PakArchive( optionalStream, OptionalPakPath );
				foreach ( var entry in _optionalPak.Entries.Values )
					_entries[entry.Path] = new EntryRef { Archive = _optionalPak, Entry = entry };
			}
			catch ( InvalidDataException )
			{
				_optionalPak?.Dispose();
				_optionalPak = null;
			}
		}

		var registryEntry = _entries[RegistryPath];
		var registryBytes = registryEntry.Archive.Read( registryEntry.Entry );
		foreach ( var asset in AssetRegistry.Read( registryBytes ) )
			_assets[asset.PackagePath] = asset;

		_animationsBySkeleton.Clear();
		foreach ( var asset in _assets.Values )
		{
			if ( !asset.AssetClass.Equals( "AnimSequence", StringComparison.OrdinalIgnoreCase ) ) continue;
			var skeleton = ExtractSkeletonPackage( asset.Tags );
			if ( string.IsNullOrEmpty( skeleton ) ) continue;
			if ( !_animationsBySkeleton.TryGetValue( skeleton, out var list ) )
				_animationsBySkeleton[skeleton] = list = [];
			list.Add( new UeAnimationInfo(
				asset.PackagePath,
				asset.AssetName,
				ParseIntTag( asset.Tags, "NumFrames" ),
				ParseFloatTag( asset.Tags, "SequenceLength" ),
				!IsNoneTag( asset.Tags, "AdditiveAnimType" ) ) );
		}
		foreach ( var list in _animationsBySkeleton.Values )
			list.Sort( ( a, b ) => AnimationSortKey( a ).CompareTo( AnimationSortKey( b ) ) );

		foreach ( var asset in _assets.Values )
		{
			if ( !asset.PackagePath.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase ) ) continue;
			var suffix = asset.PackagePath["/Game/".Length..];
			switch ( asset.AssetClass )
			{
				case "StaticMesh":
				{
					if ( !EntryExists( PakPath( asset.PackagePath, ".uasset" ) ) ) break;
					context.Add( ResourceType.Model, RegisterPath( asset.PackagePath, ".uasset" ),
						new StaticMeshLoader( asset.PackagePath ) { Flags = ResourceFlags.NeverRagdoll } );
					break;
				}
				case "SkeletalMesh":
				{
					if ( !EntryExists( PakPath( asset.PackagePath, ".uasset" ) ) ) break;
					context.Add( ResourceType.Model, RegisterPath( asset.PackagePath, ".uasset" ),
						new SkeletalMeshLoader( asset.PackagePath ) );
					break;
				}
				case "Material":
				case "MaterialInstanceConstant":
				{
					if ( !EntryExists( PakPath( asset.PackagePath, ".uasset" ) ) ) break;
					context.Add( ResourceType.Material, RegisterPath( asset.PackagePath, ".uasset" ), new Ue4MaterialLoader( asset.PackagePath ) );
					break;
				}
				case "Texture2D":
				{
					if ( !EntryExists( PakPath( asset.PackagePath, ".uasset" ) ) ) break;
					context.Add( ResourceType.Texture, RegisterPath( asset.PackagePath, ".uasset" ), new Ue4TextureLoader( asset.PackagePath ) );
					break;
				}
				case "SoundWave":
				{
					if ( !EntryExists( PakPath( asset.PackagePath, ".uasset" ) ) ) break;
					context.Add( ResourceType.Sound, RegisterPath( asset.PackagePath, ".uasset" ), new Ue4SoundLoader( asset.PackagePath ) );
					break;
				}
				case "SoundCue":
				{
					if ( !EntryExists( PakPath( asset.PackagePath, ".uasset" ) ) ) break;
					context.Add( ResourceType.GameResource, RegisterPath( asset.PackagePath, ".sound" ), new Ue4SoundCueLoader( asset.PackagePath ) );
					break;
				}
				case "World":
				{
					if ( !asset.PackagePath.StartsWith( "/Game/Maps/", StringComparison.OrdinalIgnoreCase ) ) break;
					if ( !IsPlayableMap( asset.PackagePath ) ) break;
					if ( !EntryExists( PakPath( asset.PackagePath, ".umap" ) ) ) break;
					context.Add( ResourceType.Scene, RegisterPath( asset.PackagePath, ".umap" ), new WorldLoader( asset.PackagePath ) );
					break;
				}
			}
		}

		context.Add( ResourceType.Material, "default.vmat", new SolidMaterialLoader() );
		IsMounted = _assets.Count > 0;
		return Task.CompletedTask;
	}

	protected override void Shutdown() => ReleaseResources();

	void ReleaseResources()
	{
		lock ( _cacheLock ) _modelVariants.Clear();
		_entries.Clear();
		_assets.Clear();
		_animationsBySkeleton.Clear();
		_skeletonCache.Clear();
		_animationCache.Clear();
		_animationSourceCache.Clear();
		_mainPak?.Dispose();
		_optionalPak?.Dispose();
		_mainPak = null;
		_optionalPak = null;
	}

	internal byte[]? ReadEntryBytes( string pakPath )
	{
		if ( !_entries.TryGetValue( pakPath, out var entry ) ) return null;
		return entry.Archive.Read( entry.Entry );
	}

	bool EntryExists( string pakPath ) => _entries.ContainsKey( pakPath );

	internal static string RegisterPath( string packagePath, string extension )
	{
		var path = packagePath;
		if ( path.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase ) ) path = path["/Game/".Length..];
		else path = path.TrimStart( '/' );
		return ( "Game/" + path + extension ).ToLowerInvariant();
	}

	internal static string PakPath( string packagePath, string extension )
	{
		var path = packagePath;
		if ( path.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase ) ) path = path["/Game/".Length..];
		else path = path.TrimStart( '/' );
		return "Tower/Content/" + path + extension;
	}

	internal string CanonicalPackagePath( string packagePath )
	{
		var normalized = NormalizePackagePath( packagePath );
		return _assets.TryGetValue( normalized, out var asset ) ? asset.PackagePath : normalized;
	}

	internal string ResourcePath( string packagePath, string extension ) =>
		$"mount://{Ident}/{RegisterPath( CanonicalPackagePath( packagePath ), extension )}";

	internal string ModelResourcePath( string packagePath ) => ResourcePath( packagePath, ".uasset" ) + ".vmdl";
	internal string MaterialResourcePath( string packagePath ) => ResourcePath( packagePath, ".uasset" ) + ".vmat";
	internal string TextureResourcePath( string packagePath ) => ResourcePath( packagePath, ".uasset" ) + ".vtex";
	internal string SoundResourcePath( string packagePath ) => ResourcePath( packagePath, ".uasset" ) + ".vsnd";

	internal static string NormalizePackagePath( string path )
	{
		if ( string.IsNullOrEmpty( path ) ) return string.Empty;
		path = path.Replace( '\\', '/' ).Trim();
		const string mountPrefix = "mount://towerunite/";
		if ( path.StartsWith( mountPrefix, StringComparison.OrdinalIgnoreCase ) ) path = path[mountPrefix.Length..];
		if ( path.StartsWith( "Game/", StringComparison.OrdinalIgnoreCase ) ) path = "/" + path;
		if ( path.EndsWith( ".uasset", StringComparison.OrdinalIgnoreCase ) ) path = path[..^7];
		else if ( path.EndsWith( ".umap", StringComparison.OrdinalIgnoreCase ) ) path = path[..^5];
		var slash = path.LastIndexOf( '/' );
		var dot = path.LastIndexOf( '.' );
		if ( dot > slash ) path = path[..dot];
		return path;
	}

	internal Ue4Package? ReadPackage( string packagePath )
	{
		var normalized = NormalizePackagePath( packagePath );
		if ( string.IsNullOrEmpty( normalized ) || !normalized.StartsWith( "/Game/", StringComparison.OrdinalIgnoreCase ) ) return null;
		var extension = ".uasset";
		if ( _assets.TryGetValue( normalized, out var asset ) && asset.AssetClass.Equals( "World", StringComparison.OrdinalIgnoreCase ) )
			extension = ".umap";
		var pakPath = PakPath( normalized, extension );
		if ( !_entries.ContainsKey( pakPath ) )
		{
			extension = extension == ".umap" ? ".uasset" : ".umap";
			pakPath = PakPath( normalized, extension );
			if ( !_entries.ContainsKey( pakPath ) ) return null;
		}
		var uasset = ReadEntryBytes( pakPath );
		if ( uasset == null ) return null;
		var uexp = ReadEntryBytes( PakPath( normalized, ".uexp" ) );
		return new Ue4Package( uasset, uexp, normalized, this );
	}

	public Ue4Package? LoadPackage( string packagePath ) => ReadPackage( packagePath );

	public bool TryGetAsset( string packagePath, out AssetRecord record ) =>
		_assets.TryGetValue( NormalizePackagePath( packagePath ), out record! );

	public byte[] ReadBulk( string package, long offset, int length )
	{
		var normalized = NormalizePackagePath( package );
		var pakPath = PakPath( normalized, ".ubulk" );
		if ( !_entries.TryGetValue( pakPath, out var entry ) )
			throw new FileNotFoundException( $"Missing bulk payload {pakPath} for {package}" );
		return entry.Archive.ReadRange( entry.Entry, offset, length );
	}

	internal IReadOnlyList<UeAnimationInfo> AnimationsForSkeleton( string skeletonPackage )
	{
		if ( string.IsNullOrEmpty( skeletonPackage ) ) return [];
		return _animationsBySkeleton.TryGetValue( CanonicalPackagePath( skeletonPackage ), out var list ) ? list : [];
	}

	internal UeAnimationSource? ResolveAnimationSource( UeSkeletalMeshData mesh )
	{
		if ( string.IsNullOrEmpty( mesh.SkeletonPackage ) || mesh.Bones.Count == 0 ) return null;
		var meshSkeleton = CanonicalPackagePath( mesh.SkeletonPackage );
		lock ( _cacheLock )
		{
			if ( _animationSourceCache.TryGetValue( meshSkeleton, out var cached ) ) return cached;
		}

		UeAnimationSource? result = null;
		var exact = AnimationsForSkeleton( meshSkeleton );
		if ( exact.Count > 0 )
		{
			result = new UeAnimationSource( meshSkeleton, ReadSkeletonData( meshSkeleton ), exact );
		}
		else
		{
			var meshNames = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			foreach ( var bone in mesh.Bones )
				if ( !string.IsNullOrWhiteSpace( bone.Name ) ) meshNames.Add( bone.Name );

			var bestOverlap = 0;
			var bestAnimations = 0;
			foreach ( var (candidatePath, animations) in _animationsBySkeleton )
			{
				if ( animations.Count == 0 || candidatePath.Equals( meshSkeleton, StringComparison.OrdinalIgnoreCase ) ) continue;
				var skeleton = ReadSkeletonData( candidatePath );
				if ( skeleton == null || skeleton.Bones.Count == 0 ) continue;
				var overlap = 0;
				foreach ( var bone in skeleton.Bones )
					if ( !string.IsNullOrWhiteSpace( bone.Name ) && meshNames.Contains( bone.Name ) ) overlap++;
				var required = Math.Max( 10, (int)MathF.Ceiling( Math.Min( mesh.Bones.Count, skeleton.Bones.Count ) * 0.6f ) );
				if ( overlap < required ) continue;
				if ( overlap > bestOverlap || ( overlap == bestOverlap && animations.Count > bestAnimations ) )
				{
					bestOverlap = overlap;
					bestAnimations = animations.Count;
					result = new UeAnimationSource( candidatePath, skeleton, animations );
				}
			}
		}

		lock ( _cacheLock ) _animationSourceCache[meshSkeleton] = result;
		return result;
	}

	internal UeSkeletonData? ReadSkeletonData( string packagePath )
	{
		packagePath = CanonicalPackagePath( packagePath );
		if ( _skeletonCache.TryGetValue( packagePath, out var cached ) ) return cached;
		UeSkeletonData? result = null;
		try
		{
			var package = ReadPackage( packagePath );
			if ( package != null ) result = UeSkeleton.Parse( package );
		}
		catch ( Exception )
		{
			result = null;
		}
		_skeletonCache[packagePath] = result;
		return result;
	}

	internal UeAnimSequenceData? ReadAnimSequence( string packagePath )
	{
		packagePath = CanonicalPackagePath( packagePath );
		if ( _animationCache.TryGetValue( packagePath, out var cached ) ) return cached;
		UeAnimSequenceData? result = null;
		try
		{
			var package = ReadPackage( packagePath );
			if ( package != null ) result = UeAnimSequence.Parse( package );
		}
		catch ( Exception )
		{
			result = null;
		}
		_animationCache[packagePath] = result;
		return result;
	}

	static string ExtractSkeletonPackage( IReadOnlyDictionary<string, string> tags )
	{
		if ( !tags.TryGetValue( "Skeleton", out var value ) || string.IsNullOrEmpty( value ) ) return string.Empty;
		var start = value.IndexOf( "/Game/", StringComparison.OrdinalIgnoreCase );
		if ( start < 0 ) return string.Empty;
		var end = value.IndexOf( '\'', start );
		if ( end < 0 ) end = value.IndexOf( '"', start );
		if ( end < 0 ) end = value.Length;
		var path = value[start..end];
		var slash = path.LastIndexOf( '/' );
		var dot = path.LastIndexOf( '.' );
		return dot > slash ? path[..dot] : path;
	}

	static int ParseIntTag( IReadOnlyDictionary<string, string> tags, string key ) =>
		tags.TryGetValue( key, out var value ) && int.TryParse( value, out var result ) ? result : 0;

	static float ParseFloatTag( IReadOnlyDictionary<string, string> tags, string key ) =>
		tags.TryGetValue( key, out var value ) && float.TryParse( value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var result ) ? result : 0f;

	static bool IsNoneTag( IReadOnlyDictionary<string, string> tags, string key ) =>
		!tags.TryGetValue( key, out var value ) || string.IsNullOrEmpty( value ) || value.Equals( "None", StringComparison.OrdinalIgnoreCase ) || value.Equals( "AAT_None", StringComparison.OrdinalIgnoreCase );

	static int AnimationSortKey( UeAnimationInfo info )
	{
		var name = info.Name.ToLowerInvariant();
		if ( name == "idle" ) return 0;
		if ( name == "idle_fix" ) return 1;
		if ( name.StartsWith( "idle", StringComparison.Ordinal ) ) return 2;
		if ( name.Contains( "idle", StringComparison.Ordinal ) ) return 3;
		return 10;
	}

	static bool IsPlayableMap( string packagePath )
	{
		var name = packagePath[( packagePath.LastIndexOf( '/' ) + 1 )..];
		var allowed = name.StartsWith( "C_", StringComparison.OrdinalIgnoreCase )
			|| name.StartsWith( "MG_", StringComparison.OrdinalIgnoreCase )
			|| name.StartsWith( "AC_", StringComparison.OrdinalIgnoreCase )
			|| name.StartsWith( "BR_", StringComparison.OrdinalIgnoreCase )
			|| name.StartsWith( "LC_", StringComparison.OrdinalIgnoreCase )
			|| name.StartsWith( "SL_", StringComparison.OrdinalIgnoreCase )
			|| name.StartsWith( "V_", StringComparison.OrdinalIgnoreCase )
			|| name.StartsWith( "ZM_", StringComparison.OrdinalIgnoreCase )
			|| name.StartsWith( "PP_", StringComparison.OrdinalIgnoreCase )
			|| name.StartsWith( "Frostbite", StringComparison.OrdinalIgnoreCase )
			|| name.StartsWith( "Kingdom", StringComparison.OrdinalIgnoreCase )
			|| name.Equals( "PineValleyTrackB", StringComparison.OrdinalIgnoreCase )
			|| name.Equals( "L_ThePlaza2018", StringComparison.OrdinalIgnoreCase )
			|| name.Equals( "L_PlazaMain2018", StringComparison.OrdinalIgnoreCase );
		if ( !allowed ) return false;
		if ( name.Contains( "Inst", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "Project39", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "Sounds", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "Screens", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "Streaming", StringComparison.OrdinalIgnoreCase )
			|| name.Contains( "Proxy", StringComparison.OrdinalIgnoreCase ) ) return false;
		if ( name.StartsWith( "MG_Kingdom", StringComparison.OrdinalIgnoreCase )
			&& !name.Equals( "MG_Kingdom", StringComparison.OrdinalIgnoreCase ) ) return false;
		if ( name.StartsWith( "C_", StringComparison.OrdinalIgnoreCase )
			&& name.Contains( "Lobby", StringComparison.OrdinalIgnoreCase ) ) return false;
		return true;
	}

	internal UeWorldScene ReadWorld( string packagePath )
	{
		var package = ReadPackage( packagePath ) ?? throw new FileNotFoundException( $"Missing world package {packagePath}" );
		return UeWorld.Parse( package, this );
	}

	internal Model? GetOrBuildModel( string packagePath, string?[] overrides )
	{
		packagePath = CanonicalPackagePath( packagePath );
		if ( !overrides.Any( o => !string.IsNullOrEmpty( o ) ) )
			return Model.Load( ModelResourcePath( packagePath ) );

		var key = packagePath + "|" + string.Join( "|", overrides.Select( o => o ?? string.Empty ) );
		lock ( _cacheLock )
		{
			if ( _modelVariants.TryGetValue( key, out var cached ) ) return cached;
		}
		var slug = packagePath.Trim( '/' ).Replace( '/', '_' ).Replace( '.', '_' );
		var hash = 2166136261u;
		foreach ( var c in key )
		{
			hash ^= c;
			hash *= 16777619u;
		}
		var modelName = $"towerunite/{slug}_{hash:x8}.vmdl";
		var model = StaticMeshBuilder.Build( this, packagePath, overrides, modelName );
		lock ( _cacheLock ) _modelVariants[key] = model;
		return model;
	}

	internal void ReleaseSceneModels()
	{
		lock ( _cacheLock ) _modelVariants.Clear();
	}
}
