using System;

namespace ModernWarfareTwo.Formats;

/// <summary>
/// Packs bump maps to a quarter of their size (BC7). Only red and green change over a picture; blue and alpha are the same
/// everywhere, so two of the format's ways to write a block are enough.
/// </summary>
public static class Bc7
{
	static ReadOnlySpan<byte> Fine => [0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64];
	static ReadOnlySpan<byte> Rough => [0, 21, 43, 64];

	/// <param name="data">Four bytes for each pixel.</param>
	/// <param name="blue">What blue is everywhere. Alpha is full.</param>
	public static byte[] Pack( byte[] data, int width, int height, byte blue )
	{
		int across = Math.Max( 1, (width + 3) / 4 ), down = Math.Max( 1, (height + 3) / 4 );
		var output = new byte[across * down * 16];
		Span<byte> red = stackalloc byte[16], green = stackalloc byte[16];
		for ( int by = 0; by < down; by++ )
			for ( int bx = 0; bx < across; bx++ )
			{
				for ( int i = 0; i < 16; i++ )
				{
					int at = (Math.Min( height - 1, by * 4 + i / 4 ) * width + Math.Min( width - 1, bx * 4 + i % 4 )) * 4;
					(red[i], green[i]) = (data[at], data[at + 1]);
				}
				Block( red, green, blue, output.AsSpan( (by * across + bx) * 16, 16 ) );
			}
		return output;
	}

	static void Block( ReadOnlySpan<byte> red, ReadOnlySpan<byte> green, byte blue, Span<byte> output )
	{
		int lowR = 255, highR = 0, lowG = 255, highG = 0, sumR = 0, sumG = 0;
		for ( int i = 0; i < 16; i++ )
		{
			(lowR, highR, lowG, highG) = (Math.Min( lowR, red[i] ), Math.Max( highR, red[i] ), Math.Min( lowG, green[i] ), Math.Max( highG, green[i] ));
			sumR += red[i];
			sumG += green[i];
		}
		// The line through the middle that the colours lie along
		float middleR = sumR / 16f, middleG = sumG / 16f, rr = 0, gg = 0, rg = 0;
		for ( int i = 0; i < 16; i++ )
		{
			float r = red[i] - middleR, g = green[i] - middleG;
			(rr, gg, rg) = (rr + r * r, gg + g * g, rg + r * g);
		}
		float turn = 0.5f * MathF.Atan2( 2 * rg, rr - gg ), alongR = MathF.Cos( turn ), alongG = MathF.Sin( turn ), least = 0, most = 0;
		for ( int i = 0; i < 16; i++ )
		{
			float at = (red[i] - middleR) * alongR + (green[i] - middleG) * alongG;
			(least, most) = (Math.Min( least, at ), Math.Max( most, at ));
		}
		int r0 = Half( middleR + alongR * least ), g0 = Half( middleG + alongG * least ), r1 = Half( middleR + alongR * most ), g1 = Half( middleG + alongG * most );
		Span<byte> fine = stackalloc byte[16], stepsR = stackalloc byte[16], stepsG = stackalloc byte[16];
		int lineLoss = 0, boxLoss = 0;
		for ( int i = 0; i < 16; i++ )
		{
			float at = most - least < 0.001f ? 0 : ((red[i] - middleR) * alongR + (green[i] - middleG) * alongG - least) / (most - least);
			fine[i] = (byte)Math.Clamp( (int)(at * 15 + 0.5f), 0, 15 );
			int r = Between( r0 << 1 | 1, r1 << 1 | 1, Fine[fine[i]] ) - red[i], g = Between( g0 << 1 | 1, g1 << 1 | 1, Fine[fine[i]] ) - green[i];
			lineLoss += r * r + g * g;
		}
		// Red and green each on their own, with fewer steps
		int g0b = lowG >> 1, g1b = highG >> 1;
		for ( int i = 0; i < 16; i++ )
		{
			stepsR[i] = Closest( red[i], lowR, highR );
			stepsG[i] = Closest( green[i], g0b << 1 | g0b >> 6, g1b << 1 | g1b >> 6 );
			int r = Between( lowR, highR, Rough[stepsR[i]] ) - red[i], g = Between( g0b << 1 | g0b >> 6, g1b << 1 | g1b >> 6, Rough[stepsG[i]] ) - green[i];
			boxLoss += r * r + g * g;
		}

		var bits = new Writer( output );
		if ( lineLoss <= boxLoss )
		{
			// The first pixel has to be in the first half
			if ( fine[0] > 7 )
			{
				(r0, r1, g0, g1) = (r1, r0, g1, g0);
				for ( int i = 0; i < 16; i++ ) fine[i] = (byte)(15 - fine[i]);
			}
			bits.Put( 1 << 6, 7 );
			foreach ( int end in (ReadOnlySpan<int>)[r0, r1, g0, g1, blue >> 1, blue >> 1, 127, 127] ) bits.Put( end, 7 );
			bits.Put( 3, 2 );
			for ( int i = 0; i < 16; i++ ) bits.Put( fine[i], i == 0 ? 3 : 4 );
			return;
		}
		if ( stepsR[0] > 1 )
		{
			(lowR, highR) = (highR, lowR);
			for ( int i = 0; i < 16; i++ ) stepsR[i] = (byte)(3 - stepsR[i]);
		}
		if ( stepsG[0] > 1 )
		{
			(g0b, g1b) = (g1b, g0b);
			for ( int i = 0; i < 16; i++ ) stepsG[i] = (byte)(3 - stepsG[i]);
		}
		// Red and alpha change places, as alpha has steps of its own
		bits.Put( 1 << 5, 6 );
		bits.Put( 1, 2 );
		foreach ( int end in (ReadOnlySpan<int>)[127, 127, g0b, g1b, blue >> 1, blue >> 1] ) bits.Put( end, 7 );
		bits.Put( lowR, 8 );
		bits.Put( highR, 8 );
		for ( int i = 0; i < 16; i++ ) bits.Put( stepsG[i], i == 0 ? 1 : 2 );
		for ( int i = 0; i < 16; i++ ) bits.Put( stepsR[i], i == 0 ? 1 : 2 );
	}

	static int Half( float value ) => Math.Clamp( (int)MathF.Round( (value - 1) / 2 ), 0, 127 );
	static int Between( int a, int b, int share ) => ((64 - share) * a + share * b + 32) >> 6;
	static byte Closest( int value, int low, int high ) => high <= low ? (byte)0 : (byte)Math.Clamp( ((value - low) * 6 + (high - low)) / ((high - low) * 2), 0, 3 );

	ref struct Writer( Span<byte> output )
	{
		readonly Span<byte> _output = output;
		int _at;

		public void Put( int value, int count )
		{
			for ( int i = 0; i < count; i++, _at++ )
				if ( (value >> i & 1) != 0 ) _output[_at >> 3] |= (byte)(1 << (_at & 7));
		}
	}
}
