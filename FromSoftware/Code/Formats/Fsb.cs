using System;
using System.Buffers.Binary;
using System.Text;

namespace FromSoftware;

/// <summary>
/// FSB4, a bank of recordings. They are ordinary MP3 frames with a few empty bytes between them, which other
/// players do not expect.
/// </summary>
static class Fsb
{
	/// <summary>A recording, and where it is in the bank. One that repeats goes on at <paramref name="LoopStart"/>, counted in samples.</summary>
	public readonly record struct Sample( string Name, long Offset, int Size, int LoopStart );

	const int HeaderSize = 48, SampleSize = 80, NameSize = 30, Alignment = 32, MostSamples = 1 << 14;

	/// <summary>That recordings begin at multiples of 32 bytes.</summary>
	const uint Aligned = 0x40;

	public static Sample[] Read( Stream stream )
	{
		var header = new byte[HeaderSize];
		stream.ReadExactly( header );
		int count = Int32( header, 4 ), size = Int32( header, 8 );
		if ( !header.AsSpan( 0, 4 ).SequenceEqual( "FSB4"u8 ) || count is < 0 or > MostSamples || size < 0 || size > stream.Length - HeaderSize )
			throw new InvalidDataException( "Not an FSB4 bank" );
		var isAligned = ((uint)Int32( header, 20 ) & Aligned) != 0;

		var entries = new byte[size];
		stream.ReadExactly( entries );
		var result = new Sample[count];
		long data = HeaderSize + size;
		for ( int i = 0, at = 0; i < count; i++ )
		{
			if ( at + SampleSize > size ) throw new InvalidDataException( "The bank ends early" );
			var name = entries.AsSpan( at + 2, NameSize );
			var end = name.IndexOf( (byte)0 );
			var length = Int32( entries, at + 36 );
			if ( length < 0 || data + length > stream.Length ) throw new InvalidDataException( $"Invalid size of recording {i}" );
			result[i] = new( Encoding.Latin1.GetString( end < 0 ? name : name[..end] ), data, length, Math.Max( 0, Int32( entries, at + 40 ) ) );
			data += length;
			if ( isAligned ) data = (data + Alignment - 1) / Alignment * Alignment;

			var step = BinaryPrimitives.ReadUInt16LittleEndian( entries.AsSpan( at ) );
			if ( step < SampleSize ) throw new InvalidDataException( $"Invalid entry of recording {i}" );
			at += step;
		}

		return result;

		static int Int32( byte[] bytes, int at ) => BinaryPrimitives.ReadInt32LittleEndian( bytes.AsSpan( at ) );
	}

	// In kilobits per second, for MPEG 1 and the two versions with half the sample rate or less
	static readonly int[] Rates = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320];
	static readonly int[] LowRates = [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160];
	static readonly int[] Frequencies = [44100, 48000, 32000];

	/// <summary>The MP3 file a recording is, without what is between its frames.</summary>
	public static byte[] Unpack( ReadOnlySpan<byte> recording )
	{
		var result = new byte[recording.Length];
		int size = 0, at = 0;
		while ( at + 4 <= recording.Length )
		{
			int second = recording[at + 1], third = recording[at + 2], version = second >> 3 & 3, rate = third >> 4, frequency = third >> 2 & 3;
			if ( recording[at] != 0xFF || second >> 5 != 7 || (second >> 1 & 3) != 1 || version is not (2 or 3) || rate is 0 or 15 || frequency == 3 )
			{
				at++;
				continue;
			}

			var isFull = version == 3;
			var length = 72000 * (isFull ? 2 : 1) * (isFull ? Rates : LowRates)[rate] / (Frequencies[frequency] / (isFull ? 1 : 2)) + (third >> 1 & 1);
			length = Math.Min( length, recording.Length - at );
			recording.Slice( at, length ).CopyTo( result.AsSpan( size ) );
			size += length;
			at += length;
		}

		return size > 0 ? result[..size] : throw new InvalidDataException( "Not an MP3 recording" );
	}
}
