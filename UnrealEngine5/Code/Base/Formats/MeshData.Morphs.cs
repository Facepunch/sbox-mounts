using System.Buffers.Binary;

namespace UnrealEngine5;

internal sealed partial class MeshData
{
	// Each batch stores signed minima and bit widths followed by little-endian deltas.
	ref struct MorphBits( ReadOnlySpan<byte> data )
	{
		ReadOnlySpan<byte> bytes = data;
		ulong bits;
		int available;

		public int Read( int width )
		{
			if ( available < width )
			{
				bits |= (ulong)BinaryPrimitives.ReadUInt32LittleEndian( bytes ) << available;
				bytes = bytes[4..];
				available += 32;
			}
			int value = (int)(bits & ((1u << width) - 1));
			bits >>= width;
			available -= width;
			return value;
		}

		public Vector3 Vector( int widths, Vector3 min, float precision )
		{
			var v = min + new Vector3( Read( widths & 31 ), Read( (widths >> 5) & 31 ), Read( (widths >> 10) & 31 ) );
			return new Vector3( v.x, -v.y, v.z ) * precision;
		}
	}

	static void ReadMorphs( UnrealReader r, Lod lod, string[] names )
	{
		var packed = r.Take( r.Count( 4 ) * 4 );
		r.SkipArray( 16 ); // Per-target minimum and maximum values
		r.SkipArray( 16 );
		var starts = r.ReadIndices();
		var counts = r.ReadIndices();
		int batches = r.Int32();
		float positionScale = r.Float() / 2.54f;
		float normalScale = r.Float();
		if ( starts.Length != names.Length || counts.Length != names.Length || (uint)batches > packed.Length / 40 )
			throw new InvalidDataException( "Invalid morph table." );

		lod.Morphs = new();
		for ( int m = 0; m < names.Length; m++ )
		{
			if ( counts[m] == 0 ) continue;
			var deltas = new List<MorphDelta>();
			for ( int b = 0; b < counts[m]; b++ )
			{
				var header = packed.Slice( checked((starts[m] + b) * 40), 40 );
				var bits = new MorphBits( packed[BinaryPrimitives.ReadInt32LittleEndian( header )..] );
				int format = BinaryPrimitives.ReadInt32LittleEndian( header[4..] );
				int first = BinaryPrimitives.ReadInt32LittleEndian( header[8..] );
				var position = Minimum( header[12..] );
				int normalWidths = BinaryPrimitives.ReadInt32LittleEndian( header[24..] );
				var normal = Minimum( header[28..] );
				for ( int i = 0; i < (format >>> 21); i++ )
				{
					int index = checked(first + i + bits.Read( format & 31 ));
					if ( (uint)index >= lod.Positions.Length / 12 ) throw new InvalidDataException( "Invalid morph vertex." );
					var offset = bits.Vector( format >> 5, position, positionScale );
					var direction = (format & (1 << 20)) != 0 ? bits.Vector( normalWidths, normal, normalScale ) : Vector3.Zero;
					deltas.Add( new( index, offset, direction ) );
				}
			}
			lod.Morphs.Add( names[m], deltas.ToArray() );
		}

		static Vector3 Minimum( ReadOnlySpan<byte> bytes ) => new( BinaryPrimitives.ReadInt32LittleEndian( bytes ),
			BinaryPrimitives.ReadInt32LittleEndian( bytes[4..] ), BinaryPrimitives.ReadInt32LittleEndian( bytes[8..] ) );
	}
}
