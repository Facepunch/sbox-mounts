using System.Buffers.Binary;

namespace CrazyTaxi.Formats;

/// <summary>A placed object: position (game space), heading (65536 = a full turn), object type and variant.</summary>
readonly record struct Placement( Vector3 Position, int Angle, int Type, int Variant );

/// <summary>
/// objDC1-3.bin: a 64 KB memory image loaded at 0x0CE90000. It opens with 32-byte group records (centre, u32 0,
/// u16 instance count, u16 0, pointer to the first instance) ending at a count of 0; each group's instances are
/// 32-byte records (position, u32 heading, s16 type, u16 variant, pointer to the next instance);
/// FUN_00525280 reads type at +0x10 and variant at +0x12.
/// </summary>
static class ObjDC
{
	const uint Base = 0x0CE90000;

	/// <summary>The objects of groups [first, end).</summary>
	public static List<Placement> Read( ReadOnlySpan<byte> data, int first = 0, int end = int.MaxValue )
	{
		var list = new List<Placement>();
		for ( int g = 0; (g + 1) * 32 <= data.Length; g++ )
		{
			int o = g * 32;
			int count = BinaryPrimitives.ReadUInt16LittleEndian( data[(o + 16)..] );
			uint next = BinaryPrimitives.ReadUInt32LittleEndian( data[(o + 20)..] );
			if ( count == 0 || g >= end ) break;
			if ( g < first ) continue;
			for ( int i = 0; i < count && next != 0; i++ )
			{
				int p = (int)(next - Base);
				if ( p < 0 || p + 32 > data.Length ) throw new InvalidDataException( $"objDC instance pointer 0x{next:X8} is outside the image" );
				var pos = new Vector3( F( data, p ), F( data, p + 4 ), F( data, p + 8 ) );
				int angle = (int)(BinaryPrimitives.ReadUInt32LittleEndian( data[(p + 12)..] ) & 0xFFFF);
				int type = BinaryPrimitives.ReadInt16LittleEndian( data[(p + 16)..] );
				int variant = BinaryPrimitives.ReadUInt16LittleEndian( data[(p + 18)..] );
				list.Add( new Placement( pos, angle, type, variant ) );
				next = BinaryPrimitives.ReadUInt32LittleEndian( data[(p + 20)..] );
			}
		}
		return list;
	}

	static float F( ReadOnlySpan<byte> d, int o ) => BinaryPrimitives.ReadSingleLittleEndian( d[o..] );
}
