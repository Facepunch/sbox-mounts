using System;
using System.IO;

namespace IWEngine.Formats;

/// <summary>A recording as plain numbers, 16 bits each, with the channels taking turns.</summary>
public sealed record Wave( int Channels, int Rate, byte[] Data );

/// <summary>Reads recordings. Some games have them packed to four bits for each number, as the difference to what the ones before it let one expect.</summary>
public static class WaveFile
{
	const int Plain = 1, Packed = 2, Extended = 0xFFFE;
	const int KindAt = 20;
	/// <summary>How much of a file is needed to tell what's in it.</summary>
	public const int HeadSize = 64;

	static int[] Steps => [230, 230, 230, 230, 307, 409, 512, 614, 768, 614, 512, 409, 307, 230, 230, 230];
	/// <summary>Seven ways to guess the next number from the last two.</summary>
	static int[] Firsts => [256, 512, 0, 192, 240, 460, 392];
	static int[] Seconds => [0, -256, 0, 64, 0, -208, -232];

	/// <summary>Whether this can read a recording that begins like this.</summary>
	public static bool CanRead( ReadOnlySpan<byte> head ) => head.Length >= HeadSize && head[..4].SequenceEqual( "RIFF"u8 ) && BitConverter.ToUInt16( head[KindAt..] ) is Plain or Packed;

	public static Wave Read( ReadOnlySpan<byte> file )
	{
		if ( file.Length < 12 || !file[..4].SequenceEqual( "RIFF"u8 ) ) throw new InvalidDataException( "Not a recording" );
		int kind = 0, channels = 0, rate = 0, block = 0, bits = 0;
		for ( int at = 12; at + 8 <= file.Length; )
		{
			var name = file.Slice( at, 4 );
			int size = (int)Math.Min( BitConverter.ToUInt32( file[(at + 4)..] ), (uint)(file.Length - at - 8) );
			var part = file.Slice( at + 8, size );
			if ( name.SequenceEqual( "fmt "u8 ) && size >= 16 )
				(kind, channels, rate, block, bits) = (BitConverter.ToUInt16( part ), BitConverter.ToUInt16( part[2..] ), BitConverter.ToInt32( part[4..] ), BitConverter.ToUInt16( part[12..] ), BitConverter.ToUInt16( part[14..] ));
			else if ( name.SequenceEqual( "data"u8 ) )
			{
				if ( channels is not (1 or 2) || rate <= 0 || kind is not (Plain or Packed or Extended) ) throw new InvalidDataException( $"Recordings of kind {kind} can't be read" );
				if ( kind == Packed ) return new( channels, rate, Unpack( part, channels, block ) );
				return bits switch
				{
					8 => new( channels, rate, Widen( part[..(size - size % channels)] ) ),
					16 => new( channels, rate, part[..(size - size % (channels * 2))].ToArray() ),
					24 => new( channels, rate, Narrow( part[..(size - size % (channels * 3))] ) ),
					_ => throw new InvalidDataException( $"Recordings with {bits} bits can't be read" )
				};
			}
			at += 8 + size + (size & 1);
		}
		throw new InvalidDataException( "A recording with nothing in it" );
	}

	static byte[] Widen( ReadOnlySpan<byte> data )
	{
		var output = new byte[data.Length * 2];
		for ( int i = 0; i < data.Length; i++ ) output[i * 2 + 1] = (byte)(data[i] - 128);
		return output;
	}

	static byte[] Narrow( ReadOnlySpan<byte> data )
	{
		var output = new byte[data.Length / 3 * 2];
		for ( int i = 0; i < data.Length / 3; i++ ) (output[i * 2], output[i * 2 + 1]) = (data[i * 3 + 1], data[i * 3 + 2]);
		return output;
	}

	static byte[] Unpack( ReadOnlySpan<byte> data, int channels, int block )
	{
		int head = 7 * channels;
		if ( block <= head ) throw new InvalidDataException( "A recording with blocks that are too small" );
		var output = new MemoryStream( data.Length * 4 );
		int[] steps = Steps, firsts = Firsts, seconds = Seconds;
		Span<int> guess = stackalloc int[2], step = stackalloc int[2], last = stackalloc int[2], before = stackalloc int[2];
		void Put( int value )
		{
			output.WriteByte( (byte)value );
			output.WriteByte( (byte)(value >> 8) );
		}
		for ( int start = 0; start + head <= data.Length; start += block )
		{
			var part = data.Slice( start, Math.Min( block, data.Length - start ) );
			for ( int c = 0; c < channels; c++ )
			{
				guess[c] = Math.Min( (int)part[c], firsts.Length - 1 );
				step[c] = BitConverter.ToInt16( part[(channels + c * 2)..] );
				last[c] = BitConverter.ToInt16( part[(channels * 3 + c * 2)..] );
				before[c] = BitConverter.ToInt16( part[(channels * 5 + c * 2)..] );
			}
			for ( int c = 0; c < channels; c++ ) Put( before[c] );
			for ( int c = 0; c < channels; c++ ) Put( last[c] );
			for ( int i = head * 2; i < part.Length * 2; i++ )
			{
				int c = channels == 2 ? i & 1 : 0, code = (i & 1) == 0 ? part[i / 2] >> 4 : part[i / 2] & 15;
				int value = Math.Clamp( (last[c] * firsts[guess[c]] + before[c] * seconds[guess[c]]) / 256 + (code >= 8 ? code - 16 : code) * step[c], short.MinValue, short.MaxValue );
				(before[c], last[c]) = (last[c], value);
				step[c] = Math.Max( 16, steps[code] * step[c] / 256 );
				Put( value );
			}
		}
		return output.ToArray();
	}
}
