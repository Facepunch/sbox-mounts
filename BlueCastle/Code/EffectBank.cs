using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BlueCastle;

// Fortune City stores each effects bank inside streamedassets.big.
// Los Perdidos ships the same banks as individual files in data/audio.
internal sealed record EffectBank( string File, Entry? Archive )
{
	internal sealed record Sample( string Name, EffectBank Bank, Entry Wave, int Offset, int Size, int Channels, uint Rate );

	// Index short, standalone prop and door effects. The _p banks hold
	// additional variations for the same object.
	internal static bool Selected( string file )
	{
		string name = Path.GetFileNameWithoutExtension( file ).ToLowerInvariant();
		if ( !name.StartsWith( "fx_" ) || !file.EndsWith( ".big", StringComparison.OrdinalIgnoreCase ) ) return false;
		name = name[3..];
		if ( name.EndsWith( "_p" ) ) name = name[..^2];
		return name.StartsWith( "door_" ) || name is "door" or "doorbanging" or "doorhandle" or
			"barrel_large" or "barrel_small" or "barrelstack" or "baseballbat" or "basketball" or "boxofbottles" or
			"boxofnails" or "cardboardbox" or "chairmetal" or "chairplastic" or "chairs" or "crate" or "cratemilitary" or
			"crowbar" or "fireaxe" or "fireextinguisher" or "garbagebag" or "garbagebagpile" or "garbagecan" or
			"garbagecan_metal" or "garbagecan_plastic" or "garbagecanplastic" or "handbag" or "leadpipe" or
			"metalbarricade" or "metalbaseballbat" or "plywood" or "sandbag" or "shovel" or "sledgehammer" or "stepladder";
	}

	internal IEnumerable<Sample> Index( Stream stream )
	{
		byte[] data;
		if ( Archive is { } package ) data = package.Read( stream );
		else
		{
			if ( stream.Length is < 24 or > 8 * 1024 * 1024 ) yield break;
			data = new byte[(int)stream.Length];
			stream.ReadExactly( data );
		}

		foreach ( var (file, wave) in BigArchive.Open( data ) )
		{
			if ( wave.Compressed || !file.EndsWith( ".adw", StringComparison.OrdinalIgnoreCase ) ) continue;
			string name = file[..^4].ToLowerInvariant();
			if ( name.Length is 0 or > 96 || !name.All( c => char.IsAsciiLetterOrDigit( c ) || c is '_' or '-' ) ) continue;
			if ( Header( name, wave, data ) is { } sample ) yield return sample;
		}
	}

	Sample Header( string name, Entry entry, byte[] data )
	{
		var wave = entry.View( data );
		if ( wave.Length < 78 || !wave.StartsWith( "RIFF"u8 ) || BitConverter.ToInt32( wave[4..] ) != wave.Length - 8 ||
			!wave[8..].StartsWith( "WAVEfmt "u8 ) || BitConverter.ToInt32( wave[16..] ) != 50 ) return null;

		// Microsoft ADPCM, 128 samples per block per channel.
		var format = wave[20..];
		int channels = BitConverter.ToUInt16( format[2..] );
		uint rate = BitConverter.ToUInt32( format[4..] );
		if ( BitConverter.ToUInt16( format ) != 2 || channels is < 1 or > 2 || rate is < 8000 or > 96000 ||
			BitConverter.ToUInt16( format[12..] ) != 70 * channels || BitConverter.ToUInt16( format[14..] ) != 4 ||
			BitConverter.ToUInt16( format[18..] ) != 128 || BitConverter.ToUInt16( format[20..] ) != 7 ) return null;

		// The metadata chunk moves from after the samples to before them in DR3.
		for ( int i = 70; i <= wave.Length - 8; )
		{
			int length = BitConverter.ToInt32( wave[(i + 4)..] );
			if ( length < 0 || length > wave.Length - i - 8 ) return null;
			if ( wave[i..].StartsWith( "data"u8 ) )
			{
				int block = 70 * channels;
				if ( length == 0 || length % block != 0 || length / block * 128 > rate * 10 ) return null;
				for ( int j = i + 8; j < i + 8 + length; j += block )
					if ( wave[j] >= 7 || (channels == 2 && wave[j + 1] >= 7) ) return null;
				return new( name, this, entry, i + 8, length, channels, rate );
			}
			i += 8 + length + (length & 1);
		}
		return null;
	}

	static readonly int[] Adaptation = [230, 230, 230, 230, 307, 409, 512, 614, 768, 614, 512, 409, 307, 230, 230, 230];

	internal byte[] Decode( Stream stream, Sample sample )
	{
		if ( Archive is not { } package ) return Decode( sample.Wave.Read( stream ), sample );
		var data = package.Read( stream );
		return Decode( sample.Wave.View( data ), sample );
	}

	static byte[] Decode( ReadOnlySpan<byte> wave, Sample sample )
	{
		int channels = sample.Channels;
		int block = 70 * channels;
		int count = sample.Size / block;
		var pcm = new byte[count * 128 * channels * 2];
		for ( int i = 0; i < count; i++ )
		{
			var data = wave.Slice( sample.Offset + i * block, block );
			for ( int side = 0; side < channels; side++ )
			{
				int predictor = data[side];
				if ( predictor >= 7 ) throw new InvalidDataException( "Invalid ADPCM predictor" );
				int a = BitConverter.ToInt16( wave[(42 + 4 * predictor)..] );
				int b = BitConverter.ToInt16( wave[(44 + 4 * predictor)..] );
				int step = BitConverter.ToUInt16( data[(channels + 2 * side)..] );
				int recent = BitConverter.ToInt16( data[(3 * channels + 2 * side)..] );
				int older = BitConverter.ToInt16( data[(5 * channels + 2 * side)..] );

				// Each channel starts with two literal values in reverse order.
				int at = 2 * (i * 128 * channels + side);
				for ( int j = 0; j < 128; j++, at += 2 * channels )
				{
					int value = j == 0 ? older : recent;
					if ( j >= 2 )
					{
						int nibble = (j - 2) * channels + side;
						int pair = data[7 * channels + nibble / 2];
						int code = (nibble & 1) == 0 ? pair >> 4 : pair & 15;
						int prediction = (recent * a + older * b) / 256;
						value = Math.Clamp( prediction + (code < 8 ? code : code - 16) * step, short.MinValue, short.MaxValue );
						older = recent;
						recent = value;
						step = Math.Clamp( (step * Adaptation[code]) >> 8, 16, 1048576 );
					}

					pcm[at] = (byte)value;
					pcm[at + 1] = (byte)(value >> 8);
				}
			}
		}
		return pcm;
	}
}
