using System;
using System.IO;

namespace AssettoCorsa;

/// <summary>
/// Assetto Corsa mount: detects the Steam install (app 244210) and registers every
/// <c>.kn5</c> under <c>content/cars</c> and <c>content/tracks</c> as a model.
/// <c>Mount()</c> only enumerates filenames; each model lazily resolves its materials
/// and textures as derived children (see <c>ModelLoader.ResolveChild</c>), which parse
/// the KN5 on demand. Parsing is a C# port of rustyAC's <c>rustyac-content</c> crate.
/// </summary>
public sealed class GameMount : BaseGameMount
{
	const long AppId = 244210; // Assetto Corsa on Steam

	public override string Ident => "assettocorsa";
	public override string Title => "Assetto Corsa";
	public override long? SteamAppId => AppId;

	internal const string ShaderPath = "shaders/standard.shader";

	internal BaseFileSystem FileSystem { get; private set; }

	Material fallbackMaterial;
	/// <summary>White material used when a model's material resource failed to load.</summary>
	internal Material FallbackMaterial => fallbackMaterial ??= CreateFallbackMaterial();

	static Material CreateFallbackMaterial()
	{
		var mat = Material.Create( "assettocorsa_fallback", ShaderPath );
		mat?.Set( "Packing", 2 );
		mat?.Set( "g_tColor", Texture.Create( 1, 1 ).WithData( new byte[] { 0, 0, 0, 0 } ).WithStaticUsage().Finish() );
		mat?.Set( "g_tNormal", Texture.Create( 1, 1 ).WithData( new byte[] { 128, 128, 255, 128 } ).Finish() );
		return mat;
	}

	Material invisibleMaterial;
	/// <summary>Fully transparent material for collision-only models (no renderable meshes,
	/// e.g. a track's physical.kn5): the model exists for its trace mesh/collider.</summary>
	internal Material InvisibleMaterial => invisibleMaterial ??= CreateInvisibleMaterial();

	static Material CreateInvisibleMaterial()
	{
		var mat = Material.Create( "assettocorsa_invisible", ShaderPath );
		mat?.Set( "Packing", 2 );
		mat?.Set( "g_tColor", Texture.Create( 1, 1 ).WithData( new byte[] { 0, 0, 0, 0 } ).WithStaticUsage().Finish() );
		mat?.SetFeature( "F_TRANSLUCENT", 1 );
		mat?.Set( "OpacityScale", 0f );
		return mat;
	}

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) )
			return;

		FileSystem = context.GetFileSystem( AppId );
		// rustyAC is_ac_root: an Assetto Corsa folder has content/ and system/
		IsInstalled = FileSystem is not null
			&& FileSystem.DirectoryExists( "content" )
			&& FileSystem.DirectoryExists( "system" );
	}

	static string WithoutExtension( string path )
	{
		var dot = path.LastIndexOf( '.' );
		var slash = path.LastIndexOf( '/' );
		return dot > slash ? path[..dot] : path;
	}

	static string DirectoryOf( string path )
	{
		var slash = path.LastIndexOf( '/' );
		return slash >= 0 ? path[..slash] : string.Empty;
	}

	internal static string ModelPath( string kn5Rel ) => WithoutExtension( kn5Rel ) + ".vmdl";
	internal static string BodyModelPath( string kn5Rel ) => WithoutExtension( kn5Rel ) + "_body.vmdl";

	static readonly string[] ImageExtensions = { ".dds", ".png", ".jpg", ".jpeg", ".bmp", ".tga" };

	/// <summary>Loose image file for a KN5 texture name that is not embedded in its kn5:
	/// searched in the kn5's folder, then its <c>texture/</c> subfolder. Null if not found.</summary>
	internal static string FindLooseTexture( BaseFileSystem fileSystem, string kn5Rel, string textureName )
	{
		var dir = DirectoryOf( kn5Rel );
		var fileName = Path.GetFileName( textureName.Replace( '\\', '/' ) );
		if ( string.IsNullOrEmpty( fileName ) ) return null;

		foreach ( var candidateDir in new[] { dir, dir.Length > 0 ? $"{dir}/texture" : "texture" } )
		{
			if ( string.IsNullOrEmpty( candidateDir ) ) continue;
			foreach ( var rel in fileSystem.FindFile( candidateDir, "*.*", false ) )
			{
				var name = Path.GetFileName( rel.Replace( '\\', '/' ) );
				var ext = Path.GetExtension( name ).ToLowerInvariant();
				if ( Array.IndexOf( ImageExtensions, ext ) < 0 ) continue;
				if ( name.Equals( fileName, StringComparison.OrdinalIgnoreCase ) )
					return $"{candidateDir}/{rel.Replace( '\\', '/' )}";
			}
		}
		return null;
	}

	/// <summary>Texture override from the car's skin folders (<c>skins/&lt;skin&gt;/&lt;file&gt;</c>):
	/// AC replaces kn5-embedded textures with the selected skin's files of the same name (the
	/// embedded body texture is an unpainted template). First skin folder in sorted order that
	/// provides the file wins. Null when no skin provides it.</summary>
	// Parsed KN5 structures shared by every loader for a file. Parsing seeks across the
	// whole file (texture/vertex blocks skipped by seek), which is dozens of seeks on
	// HDD; without this, one car spawn re-parses its kn5 ~40 times (model + every
	// material/texture loader + the sibling index). Structures are read-only after parse.
	static readonly Dictionary<string, Kn5> Kn5Cache = new( StringComparer.OrdinalIgnoreCase );
	static readonly object Kn5CacheLock = new();

	internal static Kn5 OpenKn5( BaseFileSystem fileSystem, string kn5Rel )
	{
		lock ( Kn5CacheLock )
		{
			if ( Kn5Cache.TryGetValue( kn5Rel, out var cached ) ) return cached;
			if ( Kn5Cache.Count > 8192 ) Kn5Cache.Clear();
			using var stream = fileSystem.OpenRead( kn5Rel );
			var kn5 = Kn5IO.Open( stream );
			Kn5Cache[kn5Rel] = kn5;
			return kn5;
		}
	}

	static readonly Dictionary<string, bool> ShaderAlphaTestCache = new( StringComparer.OrdinalIgnoreCase );
	static readonly object ShaderAlphaTestLock = new();

	/// <summary>AC's own classification: <c>system/shaders/win/&lt;shader&gt;_meta.ini</c>
	/// <c>METADATA.ALPHATEST=1</c> (what rustyAC reads via KGLShader::loadShaderBinary).
	/// Cached per shader name; false when the meta file is absent.</summary>
	internal static bool ShaderIsAlphaTested( BaseFileSystem fileSystem, string shaderName )
	{
		lock ( ShaderAlphaTestLock )
		{
			if ( ShaderAlphaTestCache.TryGetValue( shaderName, out var cached ) ) return cached;
			var result = false;
			var rel = $"system/shaders/win/{shaderName}_meta.ini";
			if ( fileSystem.FileExists( rel ) )
			{
				var text = System.Text.Encoding.ASCII.GetString( fileSystem.ReadAllBytes( rel ).ToArray() );
				foreach ( var rawLine in text.Split( '\n' ) )
				{
					var line = rawLine.Trim();
					if ( line.StartsWith( "ALPHATEST", StringComparison.OrdinalIgnoreCase ) )
					{
						var eq = line.IndexOf( '=' );
						result = eq >= 0 && line[(eq + 1)..].Trim() == "1";
						break;
					}
				}
			}
			ShaderAlphaTestCache[shaderName] = result;
			return result;
		}
	}

	internal static string FindSkinTexture( BaseFileSystem fileSystem, string kn5Rel, string textureName )
	{
		var dir = DirectoryOf( kn5Rel );
		if ( dir.Length == 0 ) return null;
		var fileName = Path.GetFileName( textureName.Replace( '\\', '/' ) );
		if ( string.IsNullOrEmpty( fileName ) ) return null;

		var skinsDir = $"{dir}/skins";
		string best = null;
		foreach ( var rel in fileSystem.FindFile( skinsDir, "*.*", true ) )
		{
			var normalized = rel.Replace( '\\', '/' );
			var name = Path.GetFileName( normalized );
			if ( !name.Equals( fileName, StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( Array.IndexOf( ImageExtensions, Path.GetExtension( name ).ToLowerInvariant() ) < 0 ) continue;
			var full = $"{skinsDir}/{normalized}";
			if ( best is null || StringComparer.OrdinalIgnoreCase.Compare( full, best ) < 0 ) best = full;
		}
		return best;
	}

	static readonly Dictionary<string, Dictionary<string, string>> TextureIndexByFolder = new( StringComparer.OrdinalIgnoreCase );
	static readonly object TextureIndexLock = new();

	/// <summary>kn5 (same folder) whose embedded textures include <paramref name="textureName"/>,
	/// else null. AC cars/tracks share textures across their kn5 files (main body, wheels,
	/// LODs...). The per-folder index (texture name → owning kn5, first in sorted order) is
	/// built once per folder on first use; unreadable/encrypted siblings are skipped.</summary>
	internal static string FindSiblingTextureKn5( BaseFileSystem fileSystem, string kn5Rel, string textureName )
	{
		var dir = DirectoryOf( kn5Rel );
		if ( dir.Length == 0 ) return null;

		lock ( TextureIndexLock )
		{
			if ( !TextureIndexByFolder.TryGetValue( dir, out var index ) )
			{
				index = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
				var files = fileSystem.FindFile( dir, "*.kn5", false )
					.Select( rel => $"{dir}/{rel.Replace( '\\', '/' )}" )
					.OrderBy( rel => rel, StringComparer.OrdinalIgnoreCase );
				foreach ( var sibling in files )
				{
					try
					{
						var kn5 = OpenKn5( fileSystem, sibling );
						foreach ( var tex in kn5.Textures )
						{
							if ( tex.Active == 0 ) continue;
							index.TryAdd( tex.Name.Text, sibling );
						}
					}
					catch ( Exception e ) when ( e is InvalidDataException or IOException )
					{
						// encrypted or unreadable sibling: it simply owns no textures here
					}
				}
				TextureIndexByFolder[dir] = index;
			}
			return index.TryGetValue( textureName, out var owner ) && owner != kn5Rel ? owner : null;
		}
	}

	/// <summary>Secondary LOD files (<c>_LOD_B</c>…<c>_LOD_Z</c>, <c>_lodB</c>…) and collision
	/// meshes (<c>collider</c>/<c>collision</c> in the file name) are asset-browser-only:
	/// the primary LOD already filters to its best mesh set at load time.</summary>
	/// <summary>Secondary LOD files (<c>_LOD_B</c>…<c>_LOD_Z</c>, <c>_LOD_1</c>…,
	/// <c>_lodB</c>…, and bare <c>_B</c>/<c>_C</c>… suffix files whose base model also
	/// exists) and collision meshes (<c>collider</c>/<c>collision</c> in the name) are
	/// asset-browser-only: the primary file already filters to its best mesh set.</summary>
	static bool IsDeveloperOnlyFile( string kn5Rel, HashSet<string> allKn5 )
	{
		var stem = Path.GetFileNameWithoutExtension( kn5Rel ).ToLowerInvariant();
		if ( stem.Contains( "collider" ) || stem.Contains( "collision" ) ) return true;

		var lod = stem.LastIndexOf( "_lod", StringComparison.Ordinal );
		if ( lod >= 0 )
		{
			var suffix = stem[(lod + 4)..];
			if ( suffix.StartsWith( "_" ) ) suffix = suffix[1..];
			if ( suffix.Length >= 1 && char.IsAsciiLetterOrDigit( suffix[0] ) && suffix[0] is not ('a' or '0') )
			{
				if ( suffix.Length == 1 || !char.IsAsciiLetterOrDigit( suffix[1] ) ) return true;
			}
		}

		// Bare LOD suffix files: "<base>_B.kn5" next to "<base>.kn5" (or "<base>_A.kn5").
		if ( stem.Length >= 2 && stem[^2] == '_' && stem[^1] is >= 'b' and <= 'f' )
		{
			var dir = DirectoryOf( kn5Rel );
			var baseStem = stem[..^2];
			var prefix = dir.Length > 0 ? $"{dir}/{baseStem}" : baseStem;
			if ( allKn5.Contains( $"{prefix}.kn5" ) || allKn5.Contains( $"{prefix}_a.kn5" ) ) return true;
		}

		return false;
	}

	protected override Task Mount( MountContext context )
	{
		if ( FileSystem is null )
			return Task.CompletedTask;

		var allKn5 = new List<string>();
		foreach ( var root in new[] { "content/cars", "content/tracks" } )
		{
			foreach ( var rel in FileSystem.FindFile( root, "*.kn5", true ) )
				allKn5.Add( $"{root}/{rel.Replace( '\\', '/' )}" );
		}
		var allSet = new HashSet<string>( allKn5, StringComparer.OrdinalIgnoreCase );


		for ( int i = 0; i < allKn5.Count; i++ )
		{
			var kn5Rel = allKn5[i];
			var loader = new ModelLoader( kn5Rel );
			if ( IsDeveloperOnlyFile( kn5Rel, allSet ) )
				loader.Flags = ResourceFlags.DeveloperOnly;
			context.Add( ResourceType.Model, ModelPath( kn5Rel ), loader );
		}

		Log.Info( $"Mount: {allKn5.Count} models registered" );
		// Whole-track scenes: one per layout (models.ini / models_<layout>.ini at the
		// track root), or a single-model scene for tracks without an ini.
		var trackDirs = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var kn5Rel in allKn5 )
		{
			var parts = kn5Rel.Split( '/' );
			if ( parts.Length >= 4 && parts[0] == "content" && parts[1] == "tracks" )
				trackDirs.Add( $"{parts[0]}/{parts[1]}/{parts[2]}" );
		}

		foreach ( var trackDir in trackDirs )
		{
			var trackName = trackDir[(trackDir.LastIndexOf( '/' ) + 1)..];
			var inis = new List<string>();
			foreach ( var rel in FileSystem.FindFile( trackDir, "models*.ini", false ) )
			{
				var name = Path.GetFileName( rel.Replace( '\\', '/' ) );
				if ( name.Equals( "models.ini", StringComparison.OrdinalIgnoreCase ) ) inis.Add( name );
				else if ( name.StartsWith( "models_", StringComparison.OrdinalIgnoreCase )
					&& name.EndsWith( ".ini", StringComparison.OrdinalIgnoreCase )
					&& name.Length > "models_.ini".Length ) inis.Add( name );
			}

			if ( inis.Count == 0 )
			{
				context.Add( ResourceType.Scene, $"{trackDir}/{trackName}.scene",
					new TrackSceneLoader( trackDir, "", null ) );
				continue;
			}

			foreach ( var ini in inis )
			{
				var layout = ini.Equals( "models.ini", StringComparison.OrdinalIgnoreCase )
					? ""
					: ini[7..^4];
				var sceneRel = layout.Length == 0
					? $"{trackDir}/{trackName}.scene"
					: $"{trackDir}/{trackName}_{layout}.scene";
				context.Add( ResourceType.Scene, sceneRel,
					new TrackSceneLoader( trackDir, layout, $"{trackDir}/{ini}" ) );
			}
		}

		Log.Info( $"Mount: {trackDirs.Count} track dirs processed" );

		// Drivable cars: cars with AC data (data.acd or data/car.ini) get body/wheel
		// model variants and a prefab. Registration is filename-only (cheap).
		var carDirs = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var kn5Rel in allKn5 )
		{
			var parts = kn5Rel.Split( '/' );
			if ( parts.Length >= 4 && parts[0] == "content" && parts[1] == "cars" )
				carDirs.Add( $"{parts[0]}/{parts[1]}/{parts[2]}" );
		}
		Log.Info( $"Mount: {carDirs.Count} car dirs found" );

		var registeredCars = 0;
		foreach ( var carDir in carDirs )
		{
			try
			{
				if ( !FileSystem.FileExists( $"{carDir}/data.acd" )
					&& !FileSystem.FileExists( $"{carDir}/data/car.ini" ) ) continue;

				var carName = carDir[(carDir.LastIndexOf( '/' ) + 1)..];
				string mainKn5 = null;
				foreach ( var kn5Rel in allKn5 )
				{
					var slash = kn5Rel.LastIndexOf( '/' );
					if ( slash < 0 || !kn5Rel[..slash].Equals( carDir, StringComparison.OrdinalIgnoreCase ) ) continue;
					var stem = WithoutExtension( kn5Rel[(slash + 1)..] );
					if ( stem.Equals( carName, StringComparison.OrdinalIgnoreCase ) ) { mainKn5 = kn5Rel; break; }
				}
				if ( mainKn5 is null ) continue;

				context.Add( ResourceType.Model, BodyModelPath( mainKn5 ), new ModelLoader( mainKn5, "body" ) );
				var carLoader = new CarPrefabLoader( carDir, mainKn5 );
				carLoader.Tags.Add( "item" );
				context.Add( ResourceType.PrefabFile, $"entities/cars/{carName}.prefab", carLoader );
				registeredCars++;
			}
			catch ( Exception e )
			{
				Log.Warning( e, $"Car registration failed for {carDir}" );
			}
		}
		Log.Info( $"Mount: registered {registeredCars} car prefabs" );

		IsMounted = allKn5.Count > 0;
		return Task.CompletedTask;
	}
}
