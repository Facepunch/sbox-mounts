using System;
using System.Buffers.Binary;
using System.IO;

namespace Prey.Audio;

/// <summary>Sounds that take four bits to a sample, as the game has what's said: each is a step up or down from the one before.</summary>
internal static class WwiseAdpcm
{
	const int Header = 4, Block = 36;

	static readonly int[] steps =
	{
		7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307,
		337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358,
		5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767,
	};

	static readonly int[] shifts = { -1, -1, -1, -1, 2, 4, 6, 8 };

	static (int Format, int Data, int Size) Find( byte[] file )
	{
		int format = -1, data = -1, dataSize = 0;
		for ( int at = 12; file is not null && at + 8 <= file.Length; )
		{
			uint tag = BinaryPrimitives.ReadUInt32LittleEndian( file.AsSpan( at ) );
			int size = BinaryPrimitives.ReadInt32LittleEndian( file.AsSpan( at + 4 ) );
			if ( size < 0 )
				break;
			if ( tag == 0x20746d66 && size >= 16 )
				format = at + 8;
			if ( tag == 0x61746164 )
				(data, dataSize) = (at + 8, Math.Min( size, file.Length - at - 8 ));
			at += 8 + size + (size & 1);
		}
		return data < 0 ? (-1, -1, 0) : (format, data, dataSize);
	}

	public static bool Suits( byte[] file ) => Find( file ) is { Format: >= 0 } found && BinaryPrimitives.ReadUInt16LittleEndian( file.AsSpan( found.Format ) ) is 2 or 0x69;

	/// <summary>How long one is, in seconds, without unpacking it.</summary>
	public static float LengthOf( byte[] file )
	{
		var (format, _, size) = Find( file );
		int rate = BinaryPrimitives.ReadInt32LittleEndian( file.AsSpan( format + 4 ) ), whole = BinaryPrimitives.ReadUInt16LittleEndian( file.AsSpan( format + 12 ) );
		return rate <= 0 || whole <= 0 ? 0 : size / whole * ((Block - Header) * 2) / (float)rate;
	}

	public static WwiseVorbis.Sound Decode( byte[] file )
	{
		var (format, data, size) = Find( file );
		int channels = BinaryPrimitives.ReadUInt16LittleEndian( file.AsSpan( format + 2 ) ), rate = BinaryPrimitives.ReadInt32LittleEndian( file.AsSpan( format + 4 ) );
		int whole = BinaryPrimitives.ReadUInt16LittleEndian( file.AsSpan( format + 12 ) );
		if ( channels is < 1 or > 8 || whole != Block * channels )
			throw new InvalidDataException( "Not packed the way the game's speech is" );

		const int each = (Block - Header) * 2;
		int blocks = size / whole;
		// All channels together are one from here on
		var mix = new int[blocks * each];
		for ( int block = 0; block < blocks; block++ )
		{
			for ( int c = 0; c < channels; c++ )
			{
				int at = data + block * whole + c * Block;
				int value = BinaryPrimitives.ReadInt16LittleEndian( file.AsSpan( at ) ), step = Math.Clamp( (int)file[at + 2], 0, steps.Length - 1 );
				for ( int i = 0; i < each; i++ )
				{
					mix[block * each + i] += value;
					int packed = file[at + Header + i / 2] >> ((i & 1) * 4) & 15, size4 = steps[step];
					int by = size4 >> 3;
					if ( (packed & 1) != 0 )
						by += size4 >> 2;
					if ( (packed & 2) != 0 )
						by += size4 >> 1;
					if ( (packed & 4) != 0 )
						by += size4;
					value = Math.Clamp( (packed & 8) != 0 ? value - by : value + by, short.MinValue, short.MaxValue );
					step = Math.Clamp( step + shifts[packed & 7], 0, steps.Length - 1 );
				}
			}
		}

		var samples = new short[mix.Length];
		for ( int i = 0; i < samples.Length; i++ )
			samples[i] = (short)(mix[i] / channels);
		return new WwiseVorbis.Sound( rate, samples );
	}
}
