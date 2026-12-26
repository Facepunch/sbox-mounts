using System;
using System.IO;

namespace ModernWarfareTwo.Formats;

/// <summary>A recording as plain numbers, 16 bits each, with the channels taking turns.</summary>
public sealed record Wave( int Channels, int Rate, byte[] Data );

/// <summary>Reads recordings, which the game has unpacked.</summary>
public static class WaveFile
{
	const int Plain = 1, Extended = 0xFFFE;

	public static Wave Read( ReadOnlySpan<byte> file )
	{
		if ( file.Length < 12 || !file[..4].SequenceEqual( "RIFF"u8 ) ) throw new InvalidDataException( "Not a recording" );
		int kind = 0, channels = 0, rate = 0, bits = 0;
		for ( int at = 12; at + 8 <= file.Length; )
		{
			var name = file.Slice( at, 4 );
			int size = (int)Math.Min( BitConverter.ToUInt32( file[(at + 4)..] ), (uint)(file.Length - at - 8) );
			var part = file.Slice( at + 8, size );
			if ( name.SequenceEqual( "fmt "u8 ) && size >= 16 )
				(kind, channels, rate, bits) = (BitConverter.ToUInt16( part ), BitConverter.ToUInt16( part[2..] ), BitConverter.ToInt32( part[4..] ), BitConverter.ToUInt16( part[14..] ));
			else if ( name.SequenceEqual( "data"u8 ) )
			{
				if ( channels is not (1 or 2) || rate <= 0 || kind is not (Plain or Extended) ) throw new InvalidDataException( $"Recordings of kind {kind} can't be read" );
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
}
