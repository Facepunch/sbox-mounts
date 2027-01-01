using System;
using System.Collections.Generic;

namespace IWEngine.CallOfDuty2.Formats;

/// <summary>
/// Smaller versions of pictures with holes, for further away. Just mixing neighbours makes leaves thinner and thinner until they
/// come and go with every step, so each version is made to cover as much as the whole picture does.
/// </summary>
public static class Leaves
{
	const int Half = 128;

	/// <summary>The picture itself, followed by all the smaller ones.</summary>
	public static byte[][] Shrink( byte[] data, int width, int height )
	{
		var levels = new List<byte[]> { data };
		float covered = Covered( data, 1 );
		var last = data;
		while ( width > 1 || height > 1 )
		{
			int wide = Math.Max( 1, width / 2 ), high = Math.Max( 1, height / 2 );
			var next = new byte[wide * high * 4];
			for ( int y = 0; y < high; y++ )
				for ( int x = 0; x < wide; x++ )
				{
					// What can't be seen has little say in the colour, but some where nothing can be
					int r = 0, g = 0, b = 0, a = 0, share = 0;
					for ( int i = 0; i < 4; i++ )
					{
						int from = (Math.Min( height - 1, y * 2 + i / 2 ) * width + Math.Min( width - 1, x * 2 + i % 2 )) * 4, weight = last[from + 3] + 1;
						(r, g, b, a, share) = (r + last[from] * weight, g + last[from + 1] * weight, b + last[from + 2] * weight, a + last[from + 3], share + weight);
					}
					int to = (y * wide + x) * 4;
					(next[to], next[to + 1], next[to + 2], next[to + 3]) = ((byte)(r / share), (byte)(g / share), (byte)(b / share), (byte)(a / 4));
				}
			// Mixed from what isn't scaled yet, or it would add up
			var shown = (byte[])[.. next];
			float scale = ScaleFor( next, covered );
			for ( int i = 3; i < shown.Length; i += 4 ) shown[i] = (byte)Math.Min( 255, shown[i] * scale );
			levels.Add( shown );
			(last, width, height) = (next, wide, high);
		}
		return [.. levels];
	}

	static float Covered( byte[] data, float scale )
	{
		int count = 0;
		for ( int i = 3; i < data.Length; i += 4 ) if ( data[i] * scale >= Half ) count++;
		return count * 4f / data.Length;
	}

	static float ScaleFor( byte[] data, float covered )
	{
		float low = 0.25f, high = 8;
		for ( int i = 0; i < 10; i++ )
		{
			float middle = (low + high) / 2;
			if ( Covered( data, middle ) < covered ) low = middle;
			else high = middle;
		}
		return high;
	}
}
