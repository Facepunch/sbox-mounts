using System;
using System.IO;
using Sandbox.Mounting;

namespace Source1.Vtmb;

/// <summary>
/// Vampire: The Masquerade – Bloodlines. Its content lives in <c>Unofficial_Patch</c> (loose) over <c>Vampire</c>
/// (loose, then <c>packNNN.vpk</c> in descending order), textures ship as <c>.tth</c>/<c>.ttz</c> pairs and loose
/// <c>.tga</c> sprites, models are Troika MDL v2004 with <c>.dx80.vtx</c>/<c>.dx7_2bone.vtx</c>, and maps are VBSP v17.
/// </summary>
public sealed partial class Mount : SourceGameMount
{
	const string PatchDirectory = "Unofficial_Patch";
	static readonly HashSet<string> IgnoredFolders = new( StringComparer.OrdinalIgnoreCase ) { "save", "cfg", "bin", "cl_dlls", "dlls" };
	static readonly string[] TopologyExtensions = [".dx80.vtx", ".dx7_2bone.vtx"];

	public override string Ident => "vtmb";
	public override string Title => "Vampire: The Masquerade - Bloodlines";
	public override long AppId => 2600;
	protected override string ContentDirectory => "Vampire";

	/// <summary>Unit-vector tables that packed normals and flex directions index.</summary>
	internal StudioRenderTables RenderTables => StudioRenderTables.Instance;

	/// <summary><c>$includemodel</c> banks by path, read once and shared by every model; null when missing or unreadable.</summary>
	internal Dictionary<string, MdlFile> AnimationBanks { get; } = new( StringComparer.OrdinalIgnoreCase );

	private readonly object _vtmbLock = new();
	private (string Path, BspFile Map)? _lastMap;

	private sealed class VtmbBspFormat : BspFormat
	{
		internal static readonly VtmbBspFormat Instance = new();
		internal override int MinVersion => 17;
		internal override int MaxVersion => 17;
	}

	internal override BspFormat CreateMapFormat() => VtmbBspFormat.Instance;

	private static readonly Dictionary<string, ResourceFactory> VtmbTypes = new( StringComparer.OrdinalIgnoreCase )
	{
		{ ".bsp", new( ResourceType.Scene, static path => new MapLoader( path ) ) },
		{ ".mdl", new( ResourceType.Model, static path => new ModelLoader( path ) ) },
		{ ".vmt", FileTypes[".vmt"] },
		{ ".vtf", FileTypes[".vtf"] },
		{ ".tga", new( ResourceType.Texture, static path => new TgaTextureLoader( path ) ) },
		{ ".wav", FileTypes[".wav"] },
		{ ".mp3", FileTypes[".mp3"] }
	};

	private protected override IReadOnlyDictionary<string, ResourceFactory> ResourceTypes => VtmbTypes;

	private protected override void MountMapExtras( MountContext context, string path )
	{
		// Bloodlines' MapLoader builds its 3D skybox inline inside the main scene.
	}

	private protected override Source1.IContentArchive OpenArchive( BaseFileSystem fs, string path )
	{
		try
		{
			return new VpkArchive( fs, path );
		}
		catch ( NotSupportedException e )
		{
			// pack010 holds save-game templates and flags itself with layout flag 1.
			Log.Trace( $"{path}: pack was not indexed: {e.Message}" );
			return null;
		}
	}

	private protected override void AfterIndex( IReadOnlyDictionary<string, SourceFile> files, Action<Source1.IContentArchive> addPackage, Action<string, SourceFile> addFile )
	{
		var textures = new TextureArchive( files );
		addPackage( textures );
		foreach ( var header in files.Keys.Where( path => path.EndsWith( ".tth", StringComparison.OrdinalIgnoreCase ) ).ToArray() )
		{
			var vtfPath = Path.ChangeExtension( header, ".vtf" );
			addFile( vtfPath, new SourceFile( vtfPath, textures ) );
		}
	}

	private protected override bool HasModelGeometry( IReadOnlyDictionary<string, SourceFile> files, string modelPath )
	{
		foreach ( var ext in TopologyExtensions )
		{
			if ( files.ContainsKey( Path.ChangeExtension( modelPath, ext ) ) )
				return true;
		}
		return files.ContainsKey( Path.ChangeExtension( modelPath, ".phy" ) );
	}

	/// <summary>The indexed filename that <paramref name="path"/> resolves to under <paramref name="contentRoot"/>, or null.</summary>
	internal string ResolveContentPath( string path, string contentRoot = "" )
	{
		var prefix = $"mount://{Ident}/";
		return GetContentPath( path, contentRoot ) is { } resource && resource.StartsWith( prefix, StringComparison.Ordinal )
			? resource[prefix.Length..] : null;
	}

	internal string FindModelTopology( string modelPath )
	{
		foreach ( var ext in TopologyExtensions )
		{
			if ( ResolveContentPath( Path.ChangeExtension( modelPath, ext ) ) is { } found )
				return found;
		}
		return null;
	}

	internal Model LoadContentModel( string path )
	{
		var resource = GetContentPath( path ) ?? throw new FileNotFoundException( $"Model '{path}' was not found in mounted content.", path );
		return Model.Load( $"{resource}.vmdl" );
	}

	internal SourceModel ReadVtmbModel( string path )
	{
		lock ( _vtmbLock )
			return SourceModel.Read( this, path );
	}

	internal BspFile ReadVtmbMap( string path )
	{
		lock ( _vtmbLock )
		{
			if ( _lastMap is { } cached && cached.Path.Equals( path, StringComparison.OrdinalIgnoreCase ) )
				return cached.Map;
		}

		BspFile map;
		using ( var stream = OpenContentFile( path ) )
			map = new BspFile( stream );
		lock ( _vtmbLock )
			_lastMap = (path, map);
		return map;
	}

	protected override void Shutdown()
	{
		base.Shutdown();
		lock ( _vtmbLock )
		{
			AnimationBanks.Clear();
			_lastMap = null;
		}
		lock ( _animationResources )
			_animationResources.Clear();
	}

	private protected override IEnumerable<ContentSource> FindContent( InitializeContext context ) =>
		context.GetFileSystem( AppId ) is { } fs ? FindContent( fs ) : null;

	internal IEnumerable<ContentSource> FindContent( BaseFileSystem fs )
	{
		var game = FindFolder( fs, "", ContentDirectory );
		if ( FindFolder( fs, "", PatchDirectory ) is { } patch )
			yield return new( fs, patch, false, Files: EnumerateContentFiles( fs, patch ).ToArray() );
		if ( game is null )
			yield break;
		yield return new( fs, game, false, Files: EnumerateContentFiles( fs, game ).ToArray() );
		foreach ( var pack in EnumerateFiles( fs, game ).Where( IsPack )
			.OrderByDescending( path => path, StringComparer.OrdinalIgnoreCase ) )
			yield return new( fs, pack, true );
	}

	private static bool IsPack( string path ) =>
		Path.GetFileName( path ).StartsWith( "pack", StringComparison.OrdinalIgnoreCase )
		&& path.EndsWith( ".vpk", StringComparison.OrdinalIgnoreCase );

	private static string CombinePath( string directory, string name ) => directory.Length == 0 ? name : $"{directory}/{name}";

	private static string FindFolder( BaseFileSystem fs, string parent, string name ) =>
		fs.FindDirectory( parent ).FirstOrDefault( entry => entry.Equals( name, StringComparison.OrdinalIgnoreCase ) ) is { } match
			? CombinePath( parent, match ) : null;

	private IEnumerable<string> EnumerateFiles( BaseFileSystem fs, string folder )
	{
		try
		{
			return fs.FindFile( folder ).Select( name => CombinePath( folder, name ) ).ToArray();
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException )
		{
			Log.Trace( $"{folder}: content directory was not indexed: {e.Message}" );
			return [];
		}
	}

	private IEnumerable<string> EnumerateContentFiles( BaseFileSystem fs, string root )
	{
		foreach ( var path in EnumerateFiles( fs, root ) )
		{
			if ( !IsPack( path ) )
				yield return path;
		}

		IEnumerable<string> subfolders;
		try
		{
			subfolders = fs.FindDirectory( root ).ToArray();
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException )
		{
			Log.Trace( $"{root}: content directory was not indexed: {e.Message}" );
			subfolders = [];
		}

		foreach ( var name in subfolders )
		{
			if ( IgnoredFolders.Contains( name ) )
				continue;
			var folder = CombinePath( root, name );
			foreach ( var path in EnumerateFiles( fs, folder ).Concat(
				SubfoldersOf( fs, folder ).SelectMany( sub => EnumerateFiles( fs, sub ) ) ) )
				yield return path;
		}
	}

	private IEnumerable<string> SubfoldersOf( BaseFileSystem fs, string folder )
	{
		var pending = new Stack<string>();
		pending.Push( folder );
		while ( pending.TryPop( out var current ) )
		{
			IEnumerable<string> children;
			try
			{
				children = fs.FindDirectory( current ).ToArray();
			}
			catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException )
			{
				Log.Trace( $"{current}: content directory was not indexed: {e.Message}" );
				continue;
			}
			foreach ( var name in children )
			{
				var sub = CombinePath( current, name );
				yield return sub;
				pending.Push( sub );
			}
		}
	}
}
