using System;

namespace FromSoftware;

public partial class GameMount
{
	static readonly string[] ModelArchives = [".objbnd.dcx", ".chrbnd.dcx", ".partsbnd.dcx"];
	static readonly string[] TextureArchives = [.. ModelArchives, ".tpf.dcx", ".tpf", ".fgbnd", ".ffxbnd.dcx"];

	/// <summary>
	/// What addons can read themselves: tables, texts, scripts, the layout of maps, effects, cutscenes, and the archives of models
	/// and animations. Textures and sounds are only offered converted.
	/// </summary>
	static readonly string[] RawFiles =
	[
		.. ModelArchives, ".anibnd.dcx", ".parambnd.dcx", ".msgbnd.dcx", ".emevd.dcx", ".luabnd.dcx", ".talkesdbnd.dcx", ".msb",
		".mtdbnd.dcx", ".ffxbnd.dcx", ".remobnd.dcx", ".fgbnd", ".ccm.dcx", ".fev"
	];

	/// <summary>Skin textures, which armor shares instead of having its own copy, and those of ghosts.</summary>
	const string SharedParts = "parts/Common_Body", GhostParts = "parts/Common_Ghost";

	protected override Task Mount( MountContext context )
	{
		if ( _fileSystem is null )
			return Task.CompletedTask;

		// Everything the game loads is in a folder
		var files = _fileSystem.FindFile( "", "*", true ).Select( x => x.Replace( '\\', '/' ).TrimStart( '/' ) ).Where( x => x.Contains( '/' ) ).ToArray();
		var names = Names.Read( this, context );
		AddTextures( context, files );
		AddSplitArchives( context, files );
		AddMaterials( context );
		AddModels( context, files, names );
		AddSounds( context, files );
		AddRawFiles( context, files );
		if ( _textures.Count == 0 && _models.Count == 0 )
		{
			context.AddError( "The game's folder has none of its files. Steam can verify them." );
			return Task.CompletedTask;
		}

		if ( _models.ContainsKey( Bonfire.Source ) ) context.Add( ResourceType.PrefabFile, BonfirePrefab.ResourcePath, new BonfirePrefab() );
		foreach ( var map in MapLoader.Maps.Keys )
			if ( HasFile( MapLoader.FileOf( map ) ) )
				context.Add( ResourceType.Scene, $"maps/{map}", new MapLoader( map ) );

		IsMounted = true;
		return Task.CompletedTask;
	}

	static bool HasExtension( string path, string extension ) => path.EndsWith( extension, StringComparison.OrdinalIgnoreCase );

	/// <summary>
	/// Reads the contents of many archives at once, as names are only stored inside of them. One that cannot be read is
	/// reported, and the others are still added.
	/// </summary>
	static List<(string File, T Contents)> Index<T>( MountContext context, string[] files, Func<string, T> read )
	{
		var results = new T[files.Length];
		var errors = new string[files.Length];
		Sandbox.Utility.Parallel.For( 0, files.Length, i =>
		{
			try
			{
				results[i] = read( files[i] );
			}
			catch ( Exception e )
			{
				errors[i] = $"Failed to index {files[i]}: {e.Message}";
			}
		} );

		var found = new List<(string, T)>();
		for ( var i = 0; i < files.Length; i++ )
			if ( errors[i] is { } error ) context.AddError( error );
			else found.Add( (files[i], results[i]) );
		return found;
	}

	void AddTextures( MountContext context, string[] files )
	{
		var archives = files.Where( x => TextureArchives.Any( y => HasExtension( x, y ) ) ).ToArray();
		var indexed = Index( context, archives, file =>
		{
			using var data = OpenArchive( file );
			return (Own: TextureIndex.Read( data ), Split: ReadCharacterTextures( data, file ), IsEmpty: IsEmptyModel( data ), HasPieces: BrokenLoader.Exists( data ), IsLadder: IsLadder( data ), Moves: MovingObjectLoader.Exists( data ));
		} );

		foreach ( var (file, found) in indexed )
		{
			var folder = file[..^TextureArchives.First( x => HasExtension( file, x ) ).Length];
			if ( found.IsEmpty ) _emptyModels.Add( file );
			if ( found.HasPieces ) _breaking.Add( folder );
			if ( found.IsLadder ) _ladders.Add( folder );
			if ( found.Moves ) _moving.Add( folder );
			foreach ( var texture in found.Own ) AddTexture( context, $"{folder}/{texture.Name}", new ArchiveTextureLoader( file, texture ) );
			foreach ( var entry in found.Split ) AddTexture( context, $"{folder}/{SplitName( entry )}", new SplitTextureLoader( CharacterTextureFile( file ), entry ) );
		}
	}

	static bool IsLadder( ArchiveData data )
	{
		if ( !Bnd3.IsBnd3( data ) ) return false;
		var entry = Bnd3.Read( data ).FirstOrDefault( x => x.Name.EndsWith( ".flver", StringComparison.OrdinalIgnoreCase ) );
		return entry.Name is not null && Flver.HasMarker( data, entry.Offset, entry.Size, LadderFoot ) && Flver.HasMarker( data, entry.Offset, entry.Size, LadderTop );
	}

	/// <summary>Whether an archive has a model without any faces. Those only mark a place, or carry a sound or an effect.</summary>
	static bool IsEmptyModel( ArchiveData data )
	{
		if ( !Bnd3.IsBnd3( data ) ) return false;
		var model = Bnd3.Read( data ).FirstOrDefault( x => HasExtension( x.Name, ".flver" ) );
		return model.Name is not null && Flver.IsEmpty( data, model.Offset, model.Size );
	}

	static string CharacterTextureFile( string archive ) => $"{archive[..archive.IndexOf( '.' )]}.chrtpfbdt";

	/// <summary>Larger characters keep their textures in a file next to them, with only its header in their archive.</summary>
	List<Bnd3.Entry> ReadCharacterTextures( ArchiveData data, string archive )
	{
		if ( Tpf.IsTpf( data ) ) return [];
		var header = Bnd3.Read( data ).FirstOrDefault( x => HasExtension( x.Name, ".chrtpfbhd" ) );
		if ( header.Name is null || !HasFile( CharacterTextureFile( archive ) ) ) return [];

		using var stream = OpenFile( CharacterTextureFile( archive ) );
		using var entries = ArchiveData.Open( new MemoryStream( data.Slice( header.Offset, header.Size ).ToArray() ) );
		return [.. Bxf3.ReadHeader( entries, stream.Length )];
	}

	/// <summary>Files in split archives are named after what they hold: \c2550\c2550_n.tpf.dcx</summary>
	static string SplitName( Bnd3.Entry entry )
	{
		var name = entry.Name[(entry.Name.LastIndexOf( '\\' ) + 1)..];
		var dot = name.IndexOf( '.' );
		return dot < 0 ? name : name[..dot];
	}

	/// <summary>Adds the textures and collision of maps, which are listed in a separate header file.</summary>
	void AddSplitArchives( MountContext context, string[] files )
	{
		// Collision comes in two levels of detail, h and l, each with its own archive
		var headers = files.Where( x => HasExtension( x, ".tpfbhd" ) || HasExtension( x, ".hkxbhd" ) ).ToArray();
		var indexed = Index( context, headers, header =>
		{
			using var stream = OpenFile( DataFile( header ) );
			using var data = OpenArchive( header );
			return Bxf3.ReadHeader( data, stream.Length ).ToArray();
		} );

		foreach ( var (header, entries) in indexed )
		{
			var folder = header[..header.LastIndexOf( '/' )];
			foreach ( var entry in entries )
			{
				if ( SplitName( entry ).Length == 0 ) continue;
				var path = $"{folder}/{SplitName( entry )}";
				if ( HasExtension( header, ".hkxbhd" ) ) AddModel( context, path, path, new CollisionLoader( DataFile( header ), entry ) { Flags = ResourceFlags.DeveloperOnly } );
				else if ( SplitName( entry ).StartsWith( CubeTextureLoader.Prefix, StringComparison.OrdinalIgnoreCase ) )
					foreach ( var cube in MapLighting.CubeMaps )
						AddTexture( context, $"{folder}/{MapLighting.CubeName( SplitName( entry )[CubeTextureLoader.Prefix.Length..], cube )}", new CubeTextureLoader( DataFile( header ), entry, cube.Kind, cube.Level ) { Flags = ResourceFlags.DeveloperOnly } );
				else AddTexture( context, path, new SplitTextureLoader( DataFile( header ), entry ) );
			}
		}

		static string DataFile( string header ) => $"{header[..^3]}bdt";
	}

	void AddTexture( MountContext context, string path, ResourceLoader<GameMount> loader )
	{
		if ( _textures.Add( path ) )
			context.Add( ResourceType.Texture, path, loader );
	}

	/// <summary>
	/// Adds a material for each texture that comes with a normal or a material map, for use on anything. Icons, baked light and
	/// the like have neither. Models have materials of their own, which also know how to blend.
	/// </summary>
	void AddMaterials( MountContext context )
	{
		foreach ( var path in _textures )
			if ( HasTexture( path + MaterialLoader.NormalSuffix ) || HasTexture( path + MaterialLoader.MaterialSuffix ) )
				context.Add( ResourceType.Material, path, new MaterialLoader( path ) );
	}

	/// <summary>Leaves only the objects that break at any blow. Others that have pieces are walls and floors, which scripts bring down.</summary>
	void ReadFragile( MountContext context )
	{
		try
		{
			using var data = OpenArchive( TableArchive );
			var fragile = ObjectParam.ReadFragile( data );
			_breaking.RemoveWhere( x => !x.StartsWith( "obj/o", StringComparison.OrdinalIgnoreCase ) || !int.TryParse( x.AsSpan( 5 ), out var number ) || !fragile.Contains( number ) );
		}
		catch ( Exception e )
		{
			_breaking.Clear();
			context.AddError( $"Objects will not break, as their table cannot be read: {e.Message}" );
		}
	}

	void ReadDoors( MountContext context )
	{
		try
		{
			using var data = OpenArchive( TableArchive );
			foreach ( var (action, clip) in ObjActParam.ReadDoors( data ) ) _doors[action] = clip;
		}
		catch ( Exception e )
		{
			context.AddError( $"Doors will not open, as their table cannot be read: {e.Message}" );
		}
	}

	void AddModels( MountContext context, string[] files, Names names )
	{
		ReadFragile( context );
		ReadDoors( context );
		foreach ( var file in files )
		{
			if ( ModelArchives.FirstOrDefault( x => HasExtension( file, x ) ) is { } extension )
			{
				var source = file[..^extension.Length];

				// Copies that someone made of the game's folders are no characters of their own
				var character = System.IO.Path.GetFileName( source ).ToLowerInvariant();
				var isCharacter = character.Length > 1 && source.Equals( $"chr/{character}", StringComparison.OrdinalIgnoreCase );
				var flags = _emptyModels.Contains( file ) ? ResourceFlags.DeveloperOnly : default;
				if ( isCharacter && HasFile( CharacterLoader.AnimationsOf( character ) ) ) AddModel( context, source, names.PathOf( source ), new CharacterLoader( character, names.PartsOf( character ) ) { Flags = flags } );
				else AddModel( context, source, names.PathOf( source ), new ModelLoader( file, [source, SharedParts], IsBreaking( source ) ? $"mount://{Ident}/{source}{BrokenLoader.Suffix}.vmdl" : null ) { Flags = flags } );

				// Maps know characters by the number of their file, and which of the optional parts someone has
				if ( isCharacter && HasFile( CharacterLoader.AnimationsOf( character ) ) ) AddModel( context, source + "_body", source + "_body", new CharacterLoader( character, ~0ul ) { Flags = ResourceFlags.DeveloperOnly } );
				if ( WornLoader.IsWorn( source ) ) AddModel( context, source + WornLoader.Suffix, source + WornLoader.Suffix, new WornLoader( file, [source, SharedParts, "facegen/FaceGen"] ) { Flags = ResourceFlags.DeveloperOnly } );

				// Tables know weapons by the number of their file, and not by the name they are listed under
				if ( source.StartsWith( "parts/WP_", StringComparison.OrdinalIgnoreCase ) ) AddModel( context, source + "_held", source + "_held", new ModelLoader( file, [source, SharedParts], null ) { Flags = ResourceFlags.DeveloperOnly } );
				if ( source.StartsWith( "obj/", StringComparison.OrdinalIgnoreCase ) )
				{
					var fixture = source + ObjectCollisionLoader.Suffix;
					AddModel( context, fixture, fixture, new ObjectCollisionLoader( file ) { Flags = ResourceFlags.DeveloperOnly } );
					if ( _moving.Contains( source ) ) AddModel( context, source + MovingObjectLoader.Suffix, source + MovingObjectLoader.Suffix, new MovingObjectLoader( file, [source, SharedParts] ) { Flags = ResourceFlags.DeveloperOnly } );
					else if ( !_emptyModels.Contains( file ) ) AddModel( context, source + MovingObjectLoader.JointedSuffix, source + MovingObjectLoader.JointedSuffix, new MovingObjectLoader( file, [source, SharedParts] ) { Flags = ResourceFlags.DeveloperOnly } );
					if ( IsBreaking( source ) ) AddModel( context, source + BrokenLoader.Suffix, source + BrokenLoader.Suffix, new BrokenLoader( file, [source, SharedParts] ) { Flags = ResourceFlags.DeveloperOnly } );
				}
			}
			else if ( HasExtension( file, ".flver.dcx" ) )
			{
				// map/m10_02_00_00/x uses the textures shared by the whole area, in map/m10
				var source = file[..^".flver.dcx".Length];
				var folder = source[..source.LastIndexOf( '/' )];
				var area = folder.IndexOf( '_' ) is var end and > 0 ? folder[..end] : folder;
				AddModel( context, source, source, new ModelLoader( file, [area, $"{area}/{System.IO.Path.GetFileName( area )}_9999"] ) );
			}
		}
	}

	void AddModel( MountContext context, string source, string path, ResourceLoader<GameMount> loader )
	{
		if ( _models.TryAdd( source, path ) )
			context.Add( ResourceType.Model, path, loader );
	}

	/// <summary>Adds files under their own path, such as param/GameParam/GameParam.parambnd.</summary>
	static void AddRawFiles( MountContext context, string[] files )
	{
		foreach ( var file in files )
			if ( RawFiles.Any( x => HasExtension( file, x ) ) )
				context.Add( ResourceType.Binary, HasExtension( file, ".dcx" ) ? file[..^4] : file, new RawFileLoader( file ) { Flags = ResourceFlags.DeveloperOnly } );
	}

	void AddSounds( MountContext context, string[] files )
	{
		var indexed = Index( context, [.. files.Where( x => HasExtension( x, ".fsb" ) )], file =>
		{
			using var stream = OpenFile( file );
			return Fsb.Read( stream );
		} );

		var taken = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (file, samples) in indexed )
			foreach ( var sample in samples )
			{
				var name = System.IO.Path.GetFileNameWithoutExtension( sample.Name );
				var path = $"sounds/{System.IO.Path.GetFileNameWithoutExtension( file )}/{name}";
				if ( sample.Size > 0 && name.Length > 0 && taken.Add( path ) ) context.Add( ResourceType.Sound, path, new SoundLoader( file, sample ) );
			}
	}
}
