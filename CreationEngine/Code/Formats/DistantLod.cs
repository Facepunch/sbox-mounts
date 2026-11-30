using System.Buffers.Binary;

namespace CreationEngine.Formats;

/// <summary>
/// A square of a worldspace that's drawn at a level of detail.
/// </summary>
/// <param name="Level">The length of its sides in cells.</param>
/// <param name="X">The first of its cells.</param>
/// <param name="Y">The first of its cells.</param>
public readonly record struct LodChunk( int Level, int X, int Y )
{
	public string Suffix => $"{Level}.{X}.{Y}";

	public IEnumerable<LodChunk> Children
	{
		get
		{
			int half = Level / 2;
			return [new( half, X, Y ), new( half, X + half, Y ), new( half, X, Y + half ), new( half, X + half, Y + half )];
		}
	}
}

/// <summary>
/// A kind of tree that's seen from afar.
/// </summary>
/// <param name="Width">Its width, before it's scaled.</param>
/// <param name="Height">Its height, before it's scaled.</param>
/// <param name="UvMin">Where its picture starts.</param>
/// <param name="UvMax">Where its picture ends.</param>
public readonly record struct LodTreeType( float Width, float Height, Vector2 UvMin, Vector2 UvMax );

/// <summary>
/// A tree that's seen from afar.
/// </summary>
/// <param name="Type">Its kind.</param>
/// <param name="Position">Where it is.</param>
/// <param name="Scale">How much larger it is.</param>
public readonly record struct LodTree( int Type, Vector3 Position, float Scale );

/// <summary>
/// How the parts of a worldspace that are too far away to load are drawn, as made by the editor.
/// </summary>
public sealed class DistantLod
{
	readonly string name;

	public string Name => name;

	/// <summary>The first cell that there's a chunk for.</summary>
	public CellIndex Origin { get; }

	/// <summary>How many cells there are to each side.</summary>
	public int Stride { get; }

	/// <summary>The most detailed level, and the least.</summary>
	public int MinLevel { get; }
	public int MaxLevel { get; }

	/// <param name="name">The worldspace's editor ID, in lower case.</param>
	/// <param name="settings">What its settings file has.</param>
	public DistantLod( string name, byte[] settings )
	{
		this.name = name;
		Origin = new( BinaryPrimitives.ReadInt16LittleEndian( settings ), BinaryPrimitives.ReadInt16LittleEndian( settings.AsSpan( 2 ) ) );
		Stride = BinaryPrimitives.ReadInt32LittleEndian( settings.AsSpan( 4 ) );
		MinLevel = BinaryPrimitives.ReadInt32LittleEndian( settings.AsSpan( 8 ) );
		MaxLevel = BinaryPrimitives.ReadInt32LittleEndian( settings.AsSpan( 12 ) );
	}

	public static string SettingsPath( string name ) => $"lodsettings/{name}.lod";

	public string LandPath( LodChunk chunk ) => $"meshes/terrain/{name}/{name}.{chunk.Suffix}.btr";
	public string ObjectsPath( LodChunk chunk ) => $"meshes/terrain/{name}/objects/{name}.{chunk.Suffix}.bto";
	public string TreesPath( LodChunk chunk ) => $"meshes/terrain/{name}/trees/{name}.{chunk.Suffix}.btt";
	public string TreeTypesPath => $"meshes/terrain/{name}/trees/{name}.lst";
	public string TreeTexturePath => $"textures/terrain/{name}/trees/{name}treelod.dds";

	/// <summary>Every chunk of the least detailed level.</summary>
	public IEnumerable<LodChunk> Roots
	{
		get
		{
			for ( int y = 0; y < Stride; y += MaxLevel )
			{
				for ( int x = 0; x < Stride; x += MaxLevel )
					yield return new LodChunk( MaxLevel, Origin.X + x, Origin.Y + y );
			}
		}
	}

	public static Dictionary<int, LodTreeType> ReadTreeTypes( byte[] data )
	{
		const int size = 32;
		var reader = new NifReader( data );
		int count = reader.Count( size );
		var types = new Dictionary<int, LodTreeType>();
		for ( int i = 0; i < count; i++ )
		{
			types[reader.Int32()] = new LodTreeType( reader.Single(), reader.Single(), reader.Vector2(), reader.Vector2() );
			reader.Skip( 4 );
		}
		return types;
	}

	public static List<LodTree> ReadTrees( byte[] data )
	{
		const int size = 32;
		var reader = new NifReader( data );
		var trees = new List<LodTree>();
		for ( int types = reader.Int32(); types > 0; types-- )
		{
			int type = reader.Int32();
			for ( int count = reader.Count( size ); count > 0; count-- )
			{
				var position = reader.Vector3();
				reader.Single(); // rotation, which makes no difference to what always faces the view
				trees.Add( new LodTree( type, position, reader.Single() ) );
				reader.Skip( 12 ); // reference
			}
		}
		return trees;
	}
}
