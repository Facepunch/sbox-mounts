using System;

namespace FromSoftware;

/// <summary>
/// A mounting implementation for Dark Souls: Remastered
/// </summary>
/// <remarks>
/// The parsers are our own. Much about the file formats was learned from SoulsFormats by JKAnderson and contributors,
/// https://github.com/JKAnderson/SoulsFormats, which is under the GPL-3.0. None of its code is in here.
/// </remarks>
public partial class GameMount : BaseGameMount
{
	public override string Ident => "dsr";
	public override string Title => "Dark Souls: Remastered";

	const long appId = 570940;

	public override long? SteamAppId => appId;

	const string MaterialArchive = "mtd/Mtd.mtdbnd.dcx", TableArchive = "param/GameParam/GameParam.parambnd.dcx";

	readonly HashSet<string> _textures = new( StringComparer.OrdinalIgnoreCase );
	readonly HashSet<string> _emptyModels = new( StringComparer.OrdinalIgnoreCase );
	readonly HashSet<string> _breaking = new( StringComparer.OrdinalIgnoreCase );
	readonly HashSet<string> _ladders = new( StringComparer.OrdinalIgnoreCase );
	readonly HashSet<string> _moving = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<int, int> _doors = [];
	readonly Dictionary<string, string> _models = new( StringComparer.OrdinalIgnoreCase );
	Dictionary<string, Mtd.Settings> _materials;
	BaseFileSystem _fileSystem;

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( appId ) )
			return;

		_fileSystem = context.GetFileSystem( appId );
		IsInstalled = _fileSystem is not null;
	}

	protected override void Shutdown()
	{
		_textures.Clear();
		_emptyModels.Clear();
		_breaking.Clear();
		_ladders.Clear();
		_moving.Clear();
		_doors.Clear();
		_models.Clear();
		_materials = null;
	}

	/// <summary>The files in a folder whose names start like this, in the order of their names.</summary>
	internal string[] FilesLike( string folder, string pattern ) => [.. _fileSystem.FindFile( folder, pattern ).Select( x => $"{folder}/{System.IO.Path.GetFileName( x )}" ).Order( StringComparer.OrdinalIgnoreCase )];

	internal bool HasFile( string path ) => _fileSystem.FileExists( path );
	internal Stream OpenFile( string path ) => _fileSystem.OpenRead( path );
	internal ArchiveData OpenArchive( string path ) => ArchiveData.Open( _fileSystem.OpenRead( path ) );

	/// <summary>Reads one file out of a BXF3 data file.</summary>
	internal byte[] ReadSplit( string dataFile, Bnd3.Entry entry )
	{
		var bytes = new byte[entry.Size];
		using ( var stream = OpenFile( dataFile ) )
		{
			stream.Position = entry.Offset;
			stream.ReadExactly( bytes );
		}

		using var data = ArchiveData.Open( new MemoryStream( bytes ) );
		return data.Slice( 0, data.Length ).ToArray();
	}

	/// <summary>Reads the first model of a file. Any others are alternatives to it, such as a broken version or a scabbard.</summary>
	internal static Flver ReadModel( ArchiveData data )
	{
		if ( Flver.IsFlver( data, 0, data.Length ) ) return Flver.Read( data, 0, data.Length );
		var entry = Bnd3.Read( data ).FirstOrDefault( x => x.Name.EndsWith( ".flver", StringComparison.OrdinalIgnoreCase ) );
		return entry.Name is null ? null : Flver.Read( data, entry.Offset, entry.Size );
	}

	/// <summary>Loads the model made from a file, given without its extension, or null if there is none.</summary>
	internal Model LoadModel( string source ) =>
		_models.TryGetValue( source, out var path ) ? Model.Load( $"mount://{Ident}/{path}.vmdl" ) : null;

	/// <summary>Whether an object falls to pieces at any blow.</summary>
	internal bool IsBreaking( string source ) => _breaking.Contains( source );

	/// <summary>
	/// The name of the animation that opens a door, or null if it is none. <paramref name="action"/> is the row of what people do with it,
	/// or less than 0 for the row with the object's own number.
	/// </summary>
	internal string FindDoor( string model, int action )
	{
		if ( action < 0 && !int.TryParse( model.AsSpan( 1 ), out action ) ) return null;
		return _doors.TryGetValue( action, out var clip ) ? MovingObjectLoader.ClipName( clip ) : null;
	}

	/// <summary>The markers of a ladder where someone stands before climbing up and down.</summary>
	const int LadderFoot = 191, LadderTop = 192;

	/// <summary>Where someone stands below and above a ladder, or null if the object is something else.</summary>
	internal (Vector3 Foot, Vector3 Top)? FindLadder( string source )
	{
		if ( !_ladders.Contains( source ) ) return null;
		using var data = OpenArchive( $"{source}.objbnd.dcx" );
		var markers = ReadModel( data ).Markers;
		return (Space.Position( markers.First( x => x.Number == LadderFoot ).Position ), Space.Position( markers.First( x => x.Number == LadderTop ).Position ));
	}

	internal Texture LoadTexture( string[] folders, string name, string area ) =>
		FindTexture( folders, name, area ) is { } path ? Texture.Load( $"mount://{Ident}/{path}.vtex", false ) : null;

	internal bool HasTexture( string path ) => _textures.Contains( path );

	/// <summary>The path of a texture that a model names, which does not say in which archive it is.</summary>
	string FindTexture( string[] folders, string name, string area )
	{
		foreach ( var folder in folders )
			if ( Find( folder ) is { } texture ) return texture;

		// Variations of a character share its skin, which is named after another character: c2509. Objects do so as well: o3320
		var others = name.Length < 5 ? null : name[0] is 'c' or 'C' ? "chr" : name[0] is 'o' or 'O' ? "obj" : null;
		if ( others is not null && Find( $"{others}/{name[..5]}" ) is { } shared ) return shared;

		// Ghosts and some bodies use what is there for equipment
		if ( Find( GhostParts ) is { } ghost ) return ghost;
		if ( Find( SharedParts ) is { } body ) return body;

		// Objects also use textures of the area they were made for, which start with its name: m10_wall
		if ( area is not null && FindInArea( area ) is { } filed ) return filed;
		return name.Length > 4 && name[0] is 'm' or 'M' && name[3] == '_' ? FindInArea( name[..3] ) : null;

		string Find( string folder ) => _textures.Contains( $"{folder}/{name}" ) ? $"{folder}/{name}" : null;
		string FindInArea( string from ) => Find( $"map/{from}" ) ?? Find( $"map/{from}/{from}_9999" );
	}

	/// <summary>The settings of the material definition a model names, with or without its path and extension.</summary>
	internal Mtd.Settings? FindMaterial( string definition )
	{
		_materials ??= ReadMaterials();
		return _materials.TryGetValue( DefinitionName( definition ), out var settings ) ? settings : null;
	}

	static string DefinitionName( string path )
	{
		var name = path[(path.LastIndexOf( '\\' ) + 1)..];
		return name.EndsWith( ".mtd", StringComparison.OrdinalIgnoreCase ) ? name[..^4] : name;
	}

	Dictionary<string, Mtd.Settings> ReadMaterials()
	{
		var result = new Dictionary<string, Mtd.Settings>( StringComparer.OrdinalIgnoreCase );
		try
		{
			using var data = OpenArchive( MaterialArchive );
			foreach ( var file in Bnd3.Read( data ) )
			{
				try
				{
					result[DefinitionName( file.Name )] = Mtd.Read( data.Slice( file.Offset, file.Size ) );
				}
				catch ( Exception e )
				{
					Log.Warning( $"No material definition {file.Name}: {e.Message}" );
				}
			}
		}
		catch ( Exception e )
		{
			Log.Warning( $"No material definitions: {e.Message}" );
		}

		return result;
	}
}
