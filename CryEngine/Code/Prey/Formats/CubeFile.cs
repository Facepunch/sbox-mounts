using System;
using System.Buffers.Binary;

namespace Prey.Formats;

/// <summary>
/// What a place looks like all around, as six pictures: to the X, back from it, to the Y, back from it, up and down. Each
/// smaller size is blurrier, for what's less shiny. The file itself has the three smallest sizes, a face at a time, and
/// each larger one is a file of its own.
/// </summary>
internal sealed class CubeFile
{
	/// <summary>The packing is BC6H, without signs.</summary>
	const int Packing = 95, Header = 148;

	public int Size { get; private init; }
	public int Mips { get; private init; }

	/// <summary>By size, largest first, and then by face.</summary>
	public byte[][][] Faces { get; private init; }

	public static CubeFile Read( Func<string, byte[]> read, string path, int maxSize )
	{
		if ( read( path ) is not { Length: >= Header } small || BinaryPrimitives.ReadUInt32LittleEndian( small ) != 0x20534444 )
			return null;
		int Field( int at ) => BinaryPrimitives.ReadInt32LittleEndian( small.AsSpan( at, 4 ) );
		int size = Field( 16 ), count = Math.Max( Field( 28 ), 1 );
		if ( Field( 128 ) != Packing || size != Field( 12 ) || size < 4 )
			return null;

		static int Bytes( int size ) => Math.Max( size / 4, 1 ) * Math.Max( size / 4, 1 ) * 16;
		int inside = 0, face = 0;
		for ( int i = count - 1; i >= 0 && Header + (face + Bytes( size >> i )) * 6 <= small.Length; i-- )
		{
			face += Bytes( size >> i );
			inside++;
		}

		int skipped = 0;
		while ( skipped < count - 1 && size >> skipped > maxSize )
			skipped++;
		var faces = new byte[count - skipped][][];
		int along = 0;
		for ( int i = 0; i < count; i++ )
		{
			int bytes = Bytes( size >> i );
			byte[] from = small;
			int start = Header + along, step = face;
			if ( i < count - inside )
			{
				if ( i < skipped )
					continue;
				from = read( $"{path}.{count - inside - i}" );
				(start, step) = (0, bytes);
				if ( from is null || from.Length < bytes * 6 )
					return null;
			}
			else
				along += bytes;
			if ( i < skipped )
				continue;
			faces[i - skipped] = new byte[6][];
			for ( int f = 0; f < 6; f++ )
				faces[i - skipped][f] = from.AsSpan( start + f * step, bytes ).ToArray();
		}
		return new CubeFile { Size = size >> skipped, Mips = faces.Length, Faces = faces };
	}
}
