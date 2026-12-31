using System.Buffers.Binary;
using System.Text;

namespace UnrealEngine5;

/// <summary>Cooked, editor-filtered UE 5.1 asset registry (version 16).</summary>
internal sealed class AssetRegistry
{
	readonly byte[] data;
	readonly UnrealReader reader;
	string[] names;
	int tagOffset, tagCount, stringOffsets, stringCount, stringStart, stringBytes;

	public AssetRegistry( byte[] data )
	{
		this.data = data;
		reader = new( data );
		if ( reader.Int64() != unchecked((long)0xe9b0493a717f9ee7) || reader.Int64() != 0x1b38810788b39132 ||
			reader.Int32() != 16 || reader.Int32() != 1 )
			throw new NotSupportedException( "Expected a cooked UE 5.1 asset registry." );

		ReadNames();
		ReadTagStore();
	}

	public IEnumerable<(string Package, string Type, string Asset, long Tags)> Read()
	{
		int count = reader.Int32();
		for ( int i = 0; i < count; i++ )
		{
			SkipNames( 2 ); // Package path and class package
			var type = Name();
			var package = Name();
			var asset = Name();
			long tags = reader.Int64();
			int bundles = reader.Int32();
			for ( int j = 0; j < bundles; j++ )
			{
				SkipNames( 1 );
				int assets = reader.Int32();
				for ( int k = 0; k < assets; k++ )
				{
					SkipNames( 2 );
					reader.String();
				}
			}
			reader.Take( checked(reader.Int32() * 4) ); // Chunk IDs
			reader.Int32(); // Package flags
			yield return (package, type, asset, tags);
		}
	}

	void ReadNames()
	{
		int count = reader.Int32();
		int bytes = reader.Int32();
		reader.Take( checked(8 + 8 * count) ); // Hash version and hashes
		var lengths = reader.Take( checked(2 * count) );
		var strings = reader.Take( bytes );
		names = new string[count];
		for ( int i = 0; i < count; i++ )
		{
			int header = BinaryPrimitives.ReadUInt16BigEndian( lengths[(2 * i)..] );
			bool wide = header >= 0x8000;
			int length = (header & 0x7fff) * (wide ? 2 : 1);
			names[i] = (wide ? Encoding.Unicode : Encoding.UTF8).GetString( strings[..length] );
			strings = strings[length..];
		}
	}

	string Name()
	{
		int id = reader.Int32();
		return id >= 0 ? names[id] : $"{names[id & int.MaxValue]}_{reader.Int32() - 1}";
	}

	void SkipNames( int count )
	{
		for ( int i = 0; i < count; i++ )
			if ( reader.Int32() < 0 ) reader.Int32(); // Numbered FName
	}

	public int Key( string name ) => Array.IndexOf( names, name );

	public string Text( long tags, int key )
	{
		int value = Tag( tags, key );
		if ( (value & 7) != 0 ) return null; // Only narrow string values
		int index = value >> 3;
		if ( (uint)index >= stringCount ) throw new InvalidDataException( "Invalid string index." );
		int offset = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( stringOffsets + index * 4 ) );
		if ( (uint)offset >= stringBytes ) throw new InvalidDataException( "Invalid string offset." );
		var text = data.AsSpan( stringStart + offset, stringBytes - offset );
		return Encoding.UTF8.GetString( text[..text.IndexOf( (byte)0 )] );
	}

	// Tags with unnumbered keys use pairs of name and interned value IDs.
	// The value ID alone groups assets on the same skeleton without parsing paths.
	public int Tag( long tags, int key )
	{
		if ( tags >= 0 ) return -1;
		int start = (int)tags, count = (ushort)(tags >> 32);
		if ( start < 0 || start > tagCount - count ) throw new InvalidDataException( "Invalid tag range." );
		var pairs = data.AsSpan( tagOffset + start * 8, count * 8 );
		for ( int i = 0; i < pairs.Length; i += 8 )
			if ( BinaryPrimitives.ReadInt32LittleEndian( pairs[i..] ) == key )
				return BinaryPrimitives.ReadInt32LittleEndian( pairs[(i + 4)..] );
		return -1;
	}

	void ReadTagStore()
	{
		if ( reader.Int32() != 0x12345679 ) throw new InvalidDataException( "Invalid asset tag store." );
		int nameIds = reader.Int32(), fullNames = reader.Int32();
		int paths = reader.Int32(), fullPaths = reader.Int32();
		reader.Int32(); // Localized text count
		int ansi = reader.Int32(), wide = reader.Int32();
		int ansiBytes = reader.Int32(), wideChars = reader.Int32();
		int pairs = reader.Int32(), fullPairs = reader.Int32();

		checked
		{
			reader.Take( reader.Int32() + 4 * nameIds ); // Text data and unnumbered names
			SkipNames( fullNames );
			reader.Take( 16 * paths );
			SkipNames( 4 * fullPaths );
			stringOffsets = reader.Position;
			stringCount = ansi;
			stringStart = stringOffsets + 4 * (ansi + wide);
			stringBytes = ansiBytes;
			reader.Take( 4 * (ansi + wide) + ansiBytes + 2 * wideChars );
			tagOffset = reader.Position;
			tagCount = pairs;
			reader.Take( 8 * pairs );
			for ( int i = 0; i < fullPairs; i++ )
			{
				SkipNames( 1 );
				reader.Int32();
			}
		}
		if ( reader.Int32() != unchecked((int)0x87654321) ) throw new InvalidDataException( "Invalid asset tag store end." );
	}
}
