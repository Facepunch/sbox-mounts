using System.Buffers.Binary;

namespace CrazyTaxi.Formats;

/// <summary>
/// An AFS archive (Binc1-3.afs, Landdc1-2.afs): "AFS\0", an entry count, then (offset, size) pairs. There is no name
/// table: entries are known by index.
/// </summary>
sealed class Afs
{
	public readonly byte[] Data;
	public readonly (int Offset, int Size)[] Entries;

	public Afs( byte[] data )
	{
		if ( data.Length < 8 || data[0] != 'A' || data[1] != 'F' || data[2] != 'S' || data[3] != 0 )
			throw new InvalidDataException( "Not an AFS archive" );
		Data = data;
		int count = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( 4 ) );
		Entries = new (int, int)[count];
		for ( int i = 0; i < count; i++ )
		{
			int offset = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( 8 + 8 * i ) );
			int size = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( 12 + 8 * i ) );
			if ( offset < 0 || size < 0 || offset + size > data.Length ) throw new InvalidDataException( $"AFS entry {i} lies outside the archive" );
			Entries[i] = (offset, size);
		}
	}
}
