using System.Text;

namespace CreationEngine.Formats;

/// <summary>
/// What a NIF contains, going by the block types it declares.
/// </summary>
public readonly record struct NifContents( bool HasGeometry, bool Moves, bool HasCollision );

/// <summary>
/// A NetImmerse file as written for Skyrim Special Edition. Only the blocks that static meshes use are parsed.
/// </summary>
public sealed class NifFile
{
	const uint FileVersion = 0x14020007;
	const int StreamVersion = 100;

	static readonly HashSet<string> GeometryTypes = ["BSTriShape", "BSLODTriShape", "BSMeshLODTriShape", "BSSubIndexTriShape", "NiTriShape", "NiTriStrips"];

	// Water and sky aren't static surfaces, and markers have no shader at all.
	static readonly HashSet<string> ShaderTypes = ["BSLightingShaderProperty", "BSEffectShaderProperty"];

	// Anything that deforms or moves geometry.
	static readonly HashSet<string> MovingTypes =
	[
		"NiSkinInstance", "BSDismemberSkinInstance", "BSDynamicTriShape", "NiGeomMorpherController",
		"NiControllerManager", "NiTransformController", "NiMultiTargetTransformController", "NiVisController",
		"NiPathController", "NiLookAtController", "BSLagBoneController", "BSProceduralLightningController",
		"BSBehaviorGraphExtraData", "bhkBlendCollisionObject",
	];

	readonly byte[] data;
	readonly string[] types;
	readonly string[] strings;
	readonly ushort[] blockTypes;
	readonly int[] blockOffsets;
	readonly int[] blockSizes;

	public IReadOnlyList<int> Roots { get; }
	public int BlockCount => blockTypes.Length;

	public NifFile( byte[] data )
	{
		this.data = data;

		var reader = new NifReader( data );
		ReadHeader( ref reader, out int blockCount );
		types = ReadTypes( ref reader );

		blockTypes = new ushort[blockCount];
		for ( int i = 0; i < blockCount; i++ )
			blockTypes[i] = (ushort)(reader.UInt16() & 0x7FFF);

		blockSizes = new int[blockCount];
		for ( int i = 0; i < blockCount; i++ )
			blockSizes[i] = reader.Int32();

		strings = new string[reader.Count( 4 )];
		reader.UInt32(); // longest string
		for ( int i = 0; i < strings.Length; i++ )
			strings[i] = reader.SizedString();

		reader.Skip( reader.Count( 4 ) * 4 ); // groups

		blockOffsets = new int[blockCount];
		int offset = reader.Position;
		for ( int i = 0; i < blockCount; i++ )
		{
			if ( blockSizes[i] < 0 || blockSizes[i] > data.Length - offset )
				throw new InvalidDataException( "NIF block is outside the file." );
			blockOffsets[i] = offset;
			offset += blockSizes[i];
		}

		reader = new NifReader( data, offset, data.Length - offset );
		var roots = new int[reader.Count( 4 )];
		for ( int i = 0; i < roots.Length; i++ )
			roots[i] = reader.Int32();
		Roots = roots;
	}

	static void ReadHeader( ref NifReader reader, out int blockCount )
	{
		while ( reader.Byte() != '\n' ) { }

		uint version = reader.UInt32();
		bool littleEndian = reader.Byte() == 1;
		uint userVersion = reader.UInt32();
		blockCount = reader.Int32();
		uint streamVersion = reader.UInt32();
		if ( version != FileVersion || !littleEndian || streamVersion != StreamVersion )
			throw new InvalidDataException( $"Unsupported NIF version {version:x8} {userVersion} {streamVersion}." );
		if ( blockCount < 0 )
			throw new InvalidDataException( "Invalid NIF block count." );

		for ( int i = 0; i < 3; i++ ) // author and export scripts
			reader.Skip( reader.Byte() );
	}

	static string[] ReadTypes( ref NifReader reader )
	{
		var types = new string[reader.UInt16()];
		for ( int i = 0; i < types.Length; i++ )
			types[i] = reader.SizedString();
		return types;
	}

	/// <summary>
	/// Look through the block types at the start of a file. Null if there isn't enough of it.
	/// </summary>
	public static NifContents? ReadContents( byte[] start )
	{
		string[] types;
		try
		{
			var reader = new NifReader( start );
			ReadHeader( ref reader, out _ );
			types = ReadTypes( ref reader );
		}
		catch ( EndOfStreamException )
		{
			return null;
		}

		bool hasGeometry = types.Any( GeometryTypes.Contains ) && types.Any( ShaderTypes.Contains );
		return new NifContents( hasGeometry, types.Any( MovingTypes.Contains ), types.Contains( "bhkCollisionObject" ) );
	}

	public bool IsBlock( int index ) => (uint)index < (uint)blockTypes.Length;

	public string TypeOf( int index )
	{
		if ( !IsBlock( index ) ) return null;
		return types[blockTypes[index]];
	}

	public string StringAt( int index ) => (uint)index < (uint)strings.Length ? strings[index] : "";

	public NifReader Open( int index )
	{
		if ( !IsBlock( index ) )
			throw new InvalidDataException( $"NIF has no block {index}." );
		return new NifReader( data, blockOffsets[index], blockSizes[index] );
	}
}

/// <summary>
/// Reads one NIF block.
/// </summary>
public ref struct NifReader
{
	readonly ReadOnlySpan<byte> data;
	readonly int end;

	public int Position { get; private set; }
	public readonly int Remaining => end - Position;

	public NifReader( byte[] data ) : this( data, 0, data.Length ) { }

	public NifReader( byte[] data, int offset, int length )
	{
		this.data = data;
		Position = offset;
		end = offset + length;
	}

	public ReadOnlySpan<byte> Bytes( int count )
	{
		if ( count < 0 || count > Remaining )
			throw new EndOfStreamException();
		var bytes = data.Slice( Position, count );
		Position += count;
		return bytes;
	}

	public void Skip( int count ) => Bytes( count );
	public byte Byte() => Bytes( 1 )[0];
	public ushort UInt16() => BitConverter.ToUInt16( Bytes( 2 ) );
	public uint UInt32() => BitConverter.ToUInt32( Bytes( 4 ) );
	public int Int32() => BitConverter.ToInt32( Bytes( 4 ) );
	public ulong UInt64() => BitConverter.ToUInt64( Bytes( 8 ) );
	public float Single() => BitConverter.ToSingle( Bytes( 4 ) );
	public float Half() => (float)BitConverter.ToHalf( Bytes( 2 ) );
	public Vector2 Vector2() => new( Single(), Single() );
	public Vector3 Vector3() => new( Single(), Single(), Single() );
	public Color Color3() => new( Single(), Single(), Single() );
	public Color Color4() => new( Single(), Single(), Single(), Single() );

	/// <summary>A vector padded to four components.</summary>
	public Vector3 Vector4()
	{
		var value = Vector3();
		Skip( 4 );
		return value;
	}

	/// <summary>An element count, checked against what's left to read.</summary>
	public int Count( int elementSize )
	{
		int count = Int32();
		if ( count < 0 || (long)count * elementSize > Remaining )
			throw new EndOfStreamException();
		return count;
	}

	public string SizedString() => Encoding.Latin1.GetString( Bytes( Count( 1 ) ) ).TrimEnd( '\0' );

	public int[] Refs()
	{
		var refs = new int[Count( 4 )];
		for ( int i = 0; i < refs.Length; i++ )
			refs[i] = Int32();
		return refs;
	}
}

/// <summary>
/// An affine transform with a rotation, in NIF space. Maps p to Rotation * p * Scale + Translation.
/// </summary>
public readonly record struct NifTransform( Vector3 X, Vector3 Y, Vector3 Z, Vector3 Translation, float Scale )
{
	public static readonly NifTransform Identity = new( new( 1, 0, 0 ), new( 0, 1, 0 ), new( 0, 0, 1 ), default, 1 );

	/// <summary>From the rows of a rotation matrix that's applied to column vectors.</summary>
	public static NifTransform FromRows( Vector3 a, Vector3 b, Vector3 c, Vector3 translation, float scale ) =>
		new( new( a.x, b.x, c.x ), new( a.y, b.y, c.y ), new( a.z, b.z, c.z ), translation, scale );

	public static NifTransform FromQuaternion( float x, float y, float z, float w, Vector3 translation ) => FromRows(
		new( 1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w) ),
		new( 2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w) ),
		new( 2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y) ),
		translation, 1 );

	public Vector3 Rotate( Vector3 v ) => X * v.x + Y * v.y + Z * v.z;
	public Vector3 Apply( Vector3 v ) => Rotate( v ) * Scale + Translation;

	/// <summary>The transform that applies <paramref name="child"/> and then this.</summary>
	public NifTransform Combine( NifTransform child ) =>
		new( Rotate( child.X ), Rotate( child.Y ), Rotate( child.Z ), Apply( child.Translation ), Scale * child.Scale );
}
