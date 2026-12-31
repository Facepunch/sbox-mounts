using System;
using System.Collections.Generic;

namespace Mgs2Tanker.Formats;

public enum GuardCall { Suspicious, Alert, Pursue, Clear, Hurt, Down, Fire }

/// <summary>Mono SPU ADPCM samples in the US Tanker stage bank. All stages share this vocabulary.</summary>
public static class GuardAudio
{
	public const string Bank = "us/stage/w00a/pk000000.sdx";
	public const int Rate = 16000;
	static readonly (int A, int B)[] Filters = { (0,0), (60,0), (115,-52), (98,-55), (122,-60) };

	public static Dictionary<GuardCall, short[]> Read( byte[] data )
	{
		var clips = new Dictionary<GuardCall, short[]>();
		// These are byte offsets in the Master Collection bank, not portable sample numbers.
		if ( data.Length != 1138688 || data[0] != 1 || data[4] != 125 ) return clips;
		void Clip( GuardCall cue, int start, int end )
		{
			if ( Decode( data.AsSpan( start, end - start ) ) is { Length: > 0 } samples )
				clips[cue] = samples;
		}
		Clip( GuardCall.Suspicious, 0xfd1a0, 0xfe570 );
		Clip( GuardCall.Alert, 0xc24e0, 0xc42f0 );
		Clip( GuardCall.Pursue, 0xb0030, 0xb2e80 );
		Clip( GuardCall.Clear, 0x95a80, 0x96e30 );
		Clip( GuardCall.Hurt, 0x7c830, 0x7d710 );
		Clip( GuardCall.Down, 0xd6f10, 0xd9190 );
		Clip( GuardCall.Fire, 0x94250, 0x95a60 );
		return clips;
	}

	// Short synthesized muzzle report. Keep it on a separate channel from speech.
	public static short[] RifleReport()
	{
		var samples = new short[Rate * 3 / 20];
		var random = new Random( 172 );
		float low = 0;
		for ( int i = 0; i < samples.Length; i++ )
		{
			float t = i / (float)Rate;
			float noise = (float)random.NextDouble() * 2 - 1;
			low += 0.24f * (noise - low);
			float transient = noise * MathF.Exp( -t * 100 );
			float tail = (low + 0.28f * MathF.Sin( 575 * t )) * MathF.Exp( -t * 33 );
			samples[i] = (short)(Math.Clamp( transient + tail, -1, 1 ) * 28500);
		}
		return samples;
	}

	public static short[] Decode( ReadOnlySpan<byte> data )
	{
		if ( data.Length == 0 || data.Length % 16 != 0 || (data[^15] & 1) == 0 ) return Array.Empty<short>();
		var pcm = new short[data.Length / 16 * 28];
		int a = 0, b = 0, n = 0;
		for ( int block = 0; block < data.Length; block += 16 )
		{
			int filter = data[block] >> 4, shift = data[block] & 15;
			if ( filter >= Filters.Length || shift > 12 || data[block+1] > 7 ) return Array.Empty<short>();
			var (f, g) = Filters[filter];
			for ( int k = 0; k < 28; k++ )
			{
				int bits = data[block + 2 + k / 2] >> (4 * (k % 2));
				int delta = ((bits << 28) >> 16) >> shift;
				int sample = Math.Clamp( delta + ((a * f + b * g + 32) >> 6), -32768, 32767 );
				pcm[n++] = (short)sample;
				b = a;
				a = sample;
			}
		}
		return pcm;
	}
}
