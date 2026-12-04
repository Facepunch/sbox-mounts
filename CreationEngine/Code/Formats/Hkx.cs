using System.Buffers.Binary;
using System.Text;

namespace CreationEngine.Formats;

/// <summary>
/// A bone's place relative to its parent, in NIF space. The rotation is a quaternion.
/// </summary>
public record struct BonePose( Vector3 Position, Vector4 Rotation, Vector3 Scale );

/// <summary>
/// A 64-bit Havok 2010 packfile, as written for Skyrim Special Edition.
/// </summary>
public sealed class HkxFile
{
	const ulong Magic = 0x10C0C01057E0E057;
	const int HeaderSize = 64;
	const int SectionSize = 48;

	readonly byte[] data;

	// What each pointer in the file points at, and the class of the object at each place that has one.
	readonly Dictionary<int, int> pointers = [];
	readonly Dictionary<int, string> classes = [];

	public HkxFile( byte[] data )
	{
		this.data = data;
		if ( data.Length < HeaderSize || BinaryPrimitives.ReadUInt64LittleEndian( data ) != Magic || data[16] != 8 || data[17] != 1 )
			throw new InvalidDataException( "Not a 64-bit Havok packfile." );

		int SectionStart( int index ) => Int32( HeaderSize + index * SectionSize + 20 );

		int count = Int32( 20 );
		int classNames = SectionStart( Int32( 32 ) );
		for ( int index = 0; index < count; index++ )
		{
			int section = HeaderSize + index * SectionSize;
			int start = SectionStart( index );
			int local = start + Int32( section + 24 ), global = start + Int32( section + 28 );
			int virtuals = start + Int32( section + 32 ), exports = start + Int32( section + 36 );

			for ( int i = local; i + 8 <= global && Int32( i ) != -1; i += 8 )
				pointers[start + Int32( i )] = start + Int32( i + 4 );
			for ( int i = global; i + 12 <= virtuals && Int32( i ) != -1; i += 12 )
				pointers[start + Int32( i )] = SectionStart( Int32( i + 4 ) ) + Int32( i + 8 );
			for ( int i = virtuals; i + 12 <= exports && Int32( i ) != -1; i += 12 )
				classes[start + Int32( i )] = String( classNames + Int32( i + 8 ) );
		}
	}

	public IEnumerable<int> Objects( string type ) => classes.Where( x => x.Value == type ).Select( x => x.Key );

	public int Pointer( int position ) => pointers.GetValueOrDefault( position, -1 );
	public int Int32( int position ) => BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( position ) );
	public short Int16( int position ) => BinaryPrimitives.ReadInt16LittleEndian( data.AsSpan( position ) );
	public float Single( int position ) => BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( position ) );
	public byte[] Bytes( int position, int count ) => data.AsSpan( position, count ).ToArray();

	public string String( int position )
	{
		if ( position < 0 ) return "";
		int length = data.AsSpan( position ).IndexOf( (byte)0 );
		return Encoding.Latin1.GetString( data, position, Math.Max( length, 0 ) );
	}

	/// <summary>Where an hkArray's elements are, and how many it has.</summary>
	public (int Start, int Count) Array( int position )
	{
		int start = Pointer( position );
		return start < 0 ? (0, 0) : (start, Int32( position + 8 ));
	}

	/// <summary>
	/// The names of the bones that animations move, in the order that they have them.
	/// </summary>
	public string[] ReadBones()
	{
		// The ragdoll has a smaller skeleton of its own.
		int skeleton = Objects( "hkaSkeleton" ).OrderByDescending( x => Array( x + 40 ).Count ).FirstOrDefault( -1 );
		if ( skeleton < 0 )
			return [];

		var bones = Array( skeleton + 40 );
		var names = new string[bones.Count];
		for ( int i = 0; i < names.Length; i++ )
			names[i] = String( Pointer( bones.Start + i * 16 ) );
		return names;
	}
}
