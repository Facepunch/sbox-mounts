using System;
using System.Collections.Generic;

namespace IWEngine.CallOfDuty2.Formats;

/// <summary>Mixes a picture with a finer one that repeats more often, the way the game does while it draws. The result is packed (DXT1).</summary>
public static class FinePicture
{
	const int Most = 1024;

	/// <param name="often">How often the finer one repeats for each time that the other one does.</param>
	/// <returns>The picture and its smaller versions.</returns>
	public static (int Width, int Height, byte[][] Levels) Mix( Pixels picture, Pixels fine, (float U, float V) often )
	{
		int across = Math.Max( 1, (int)MathF.Round( often.U ) ), down = Math.Max( 1, (int)MathF.Round( often.V ) );
		int width = Math.Max( picture.Width, Math.Min( Most, fine.Width * across ) ), height = Math.Max( picture.Height, Math.Min( Most, fine.Height * down ) );
		var (coarse, small) = (TextureDecoder.ToRgba( picture ), TextureDecoder.ToRgba( fine ));
		var data = new byte[width * height * 4];
		for ( int y = 0; y < height; y++ )
		{
			int fy = (int)((long)y * fine.Height * down / height % fine.Height);
			float cy = (y + 0.5f) * picture.Height / height - 0.5f;
			int y0 = (int)MathF.Floor( cy ), rowA = Wrap( y0, picture.Height ) * picture.Width, rowB = Wrap( y0 + 1, picture.Height ) * picture.Width;
			float sy = cy - y0;
			for ( int x = 0; x < width; x++ )
			{
				int fx = (int)((long)x * fine.Width * across / width % fine.Width), to = (y * width + x) * 4, from = (fy * fine.Width + fx) * 4;
				float cx = (x + 0.5f) * picture.Width / width - 0.5f;
				int x0 = (int)MathF.Floor( cx ), a = Wrap( x0, picture.Width ), b = Wrap( x0 + 1, picture.Width );
				float sx = cx - x0;
				for ( int c = 0; c < 3; c++ )
				{
					float top = coarse[(rowA + a) * 4 + c] * (1 - sx) + coarse[(rowA + b) * 4 + c] * sx, bottom = coarse[(rowB + a) * 4 + c] * (1 - sx) + coarse[(rowB + b) * 4 + c] * sx;
					data[to + c] = (byte)Math.Clamp( top * (1 - sy) + bottom * sy + small[from + c] - 127, 0, 255 );
				}
				data[to + 3] = 255;
			}
		}
		var levels = new List<byte[]>();
		for ( var (w, h) = (width, height); ; (w, h) = (Math.Max( 1, w / 2 ), Math.Max( 1, h / 2 )) )
		{
			levels.Add( Pack( data, w, h ) );
			if ( w == 1 && h == 1 ) return (width, height, levels.ToArray());
			data = Halve( data, w, h );
		}
	}

	static int Wrap( int at, int size ) => (at % size + size) % size;

	static byte[] Halve( byte[] data, int width, int height )
	{
		int w = Math.Max( 1, width / 2 ), h = Math.Max( 1, height / 2 );
		var half = new byte[w * h * 4];
		for ( int y = 0; y < h; y++ )
			for ( int x = 0; x < w; x++ )
			{
				int x0 = Math.Min( width - 1, x * 2 ), x1 = Math.Min( width - 1, x * 2 + 1 ), y0 = Math.Min( height - 1, y * 2 ) * width, y1 = Math.Min( height - 1, y * 2 + 1 ) * width;
				for ( int c = 0; c < 4; c++ ) half[(y * w + x) * 4 + c] = (byte)((data[(y0 + x0) * 4 + c] + data[(y0 + x1) * 4 + c] + data[(y1 + x0) * 4 + c] + data[(y1 + x1) * 4 + c] + 2) / 4);
			}
		return half;
	}

	static byte[] Pack( byte[] data, int width, int height )
	{
		int across = Math.Max( 1, (width + 3) / 4 ), down = Math.Max( 1, (height + 3) / 4 );
		var output = new byte[across * down * 8];
		Span<int> block = stackalloc int[48];
		for ( int by = 0; by < down; by++ )
			for ( int bx = 0; bx < across; bx++ )
			{
				for ( int i = 0; i < 16; i++ )
				{
					int at = (Math.Min( height - 1, by * 4 + i / 4 ) * width + Math.Min( width - 1, bx * 4 + i % 4 )) * 4;
					(block[i * 3], block[i * 3 + 1], block[i * 3 + 2]) = (data[at], data[at + 1], data[at + 2]);
				}
				Block( block, output.AsSpan( (by * across + bx) * 8, 8 ) );
			}
		return output;
	}

	/// <summary>Four colours on a line from the darkest to the brightest of a block.</summary>
	static void Block( ReadOnlySpan<int> block, Span<byte> output )
	{
		int low = 0, high = 0, least = int.MaxValue, most = -1;
		for ( int i = 0; i < 16; i++ )
		{
			int bright = block[i * 3] * 2 + block[i * 3 + 1] * 4 + block[i * 3 + 2];
			if ( bright < least ) (least, low) = (bright, i);
			if ( bright > most ) (most, high) = (bright, i);
		}
		int r0 = block[high * 3], g0 = block[high * 3 + 1], b0 = block[high * 3 + 2], r1 = block[low * 3], g1 = block[low * 3 + 1], b1 = block[low * 3 + 2];
		int one = Short( r0, g0, b0 ), two = Short( r1, g1, b1 );
		// In this order there are four colours and no clear one
		if ( one < two ) (one, two, r0, g0, b0, r1, g1, b1) = (two, one, r1, g1, b1, r0, g0, b0);
		uint bits = 0;
		if ( one != two )
		{
			int dr = r0 - r1, dg = g0 - g1, db = b0 - b1, length = Math.Max( 1, dr * dr + dg * dg + db * db );
			for ( int i = 0; i < 16; i++ )
			{
				int along = (block[i * 3] - r1) * dr + (block[i * 3 + 1] - g1) * dg + (block[i * 3 + 2] - b1) * db;
				int step = Math.Clamp( (along * 6 + length) / (length * 2), 0, 3 );
				bits |= (step switch { 0 => 1u, 1 => 3u, 2 => 2u, _ => 0u }) << i * 2;
			}
		}
		BitConverter.TryWriteBytes( output, (ushort)one );
		BitConverter.TryWriteBytes( output[2..], (ushort)two );
		BitConverter.TryWriteBytes( output[4..], bits );
	}

	static int Short( int r, int g, int b ) => (r * 31 + 127) / 255 << 11 | (g * 63 + 127) / 255 << 5 | (b * 31 + 127) / 255;
}
