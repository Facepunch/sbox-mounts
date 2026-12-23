namespace Marathon.Formats;

/// <summary>Packs baked pictures into block-compressed DDS files with all their mips, so they cost no more video memory than the game's own.</summary>
public static class BlockEncoder
{
	/// <param name="pixels">RGBA, 0 to 1, as they should be stored (already sRGB for colours).</param>
	/// <param name="format">71/72 BC1, 77/78 BC3, 83 BC5.</param>
	public static byte[] Dds( float[] pixels, int size, uint format )
	{
		int mips = 1;
		while ( size >> mips - 1 > 4 ) mips++;
		var info = new TigerTexture( 0, format, size, size, 1, 1, mips, 0xFFFFFFFF );
		using var file = new MemoryStream();
		file.Write( info.DdsHeader( 0, mips ) );
		Span<byte> block = stackalloc byte[16];
		Span<float> cell = stackalloc float[64];
		for ( int m = 0; m < mips; m++ )
		{
			for ( int by = 0; by < size; by += 4 )
				for ( int bx = 0; bx < size; bx += 4 )
				{
					for ( int y = 0; y < 4; y++ ) pixels.AsSpan( ((by + y) * size + bx) * 4, 16 ).CopyTo( cell[(y * 16)..] );
					block.Clear();
					if ( format == 83 )
					{
						Single( cell, 0, block );
						Single( cell, 1, block[8..] );
						file.Write( block );
					}
					else if ( format >= 77 )
					{
						Single( cell, 3, block );
						Color( cell, block[8..] );
						file.Write( block );
					}
					else
					{
						Color( cell, block );
						file.Write( block[..8] );
					}
				}
			if ( m + 1 < mips ) pixels = Half( pixels, size );
			size /= 2;
		}
		return file.ToArray();
	}

	static float[] Half( float[] p, int size )
	{
		int h = size / 2;
		var r = new float[h * h * 4];
		for ( int y = 0; y < h; y++ )
			for ( int x = 0; x < h; x++ )
				for ( int c = 0; c < 4; c++ )
				{
					int o = (y * 2 * size + x * 2) * 4 + c;
					r[(y * h + x) * 4 + c] = (p[o] + p[o + 4] + p[o + size * 4] + p[o + size * 4 + 4]) / 4;
				}
		return r;
	}

	static int Pack( float r, float g, float b ) =>
		(int)(Math.Clamp( r, 0, 1 ) * 31 + 0.5f) << 11 | (int)(Math.Clamp( g, 0, 1 ) * 63 + 0.5f) << 5 | (int)(Math.Clamp( b, 0, 1 ) * 31 + 0.5f);

	/// <summary>BC1: the two pixels furthest apart along the block's main direction are the ends.</summary>
	static void Color( ReadOnlySpan<float> p, Span<byte> block )
	{
		float mr = 0, mg = 0, mb = 0;
		for ( int i = 0; i < 64; i += 4 ) { mr += p[i]; mg += p[i + 1]; mb += p[i + 2]; }
		mr /= 16; mg /= 16; mb /= 16;
		float rr = 0, rg = 0, rb = 0, gg = 0, gb = 0, bb = 0;
		for ( int i = 0; i < 64; i += 4 )
		{
			float r = p[i] - mr, g = p[i + 1] - mg, b = p[i + 2] - mb;
			rr += r * r; rg += r * g; rb += r * b; gg += g * g; gb += g * b; bb += b * b;
		}
		float x = 0.6f, y = 1, z = 0.4f;
		for ( int k = 0; k < 6; k++ )
		{
			(x, y, z) = (rr * x + rg * y + rb * z, rg * x + gg * y + gb * z, rb * x + gb * y + bb * z);
			float most = MathF.Max( MathF.Abs( x ), MathF.Max( MathF.Abs( y ), MathF.Abs( z ) ) );
			if ( most < 1e-9f ) { (x, y, z) = (1, 1, 1); break; }
			x /= most; y /= most; z /= most;
		}
		int low = 0, high = 0;
		float least = float.MaxValue, greatest = float.MinValue;
		for ( int i = 0; i < 64; i += 4 )
		{
			float along = p[i] * x + p[i + 1] * y + p[i + 2] * z;
			if ( along < least ) { least = along; low = i; }
			if ( along > greatest ) { greatest = along; high = i; }
		}
		int c0 = Pack( p[high], p[high + 1], p[high + 2] ), c1 = Pack( p[low], p[low + 1], p[low + 2] );
		if ( c0 < c1 ) (c0, c1) = (c1, c0);
		(block[0], block[1], block[2], block[3]) = ((byte)c0, (byte)(c0 >> 8), (byte)c1, (byte)(c1 >> 8));
		if ( c0 == c1 ) return;

		float r0 = (c0 >> 11) / 31f, g0 = (c0 >> 5 & 63) / 63f, b0 = (c0 & 31) / 31f;
		float dr = (c1 >> 11) / 31f - r0, dg = (c1 >> 5 & 63) / 63f - g0, db = (c1 & 31) / 31f - b0;
		float length = dr * dr + dg * dg + db * db;
		uint bits = 0;
		for ( int i = 0; i < 16; i++ )
		{
			float t = ((p[i * 4] - r0) * dr + (p[i * 4 + 1] - g0) * dg + (p[i * 4 + 2] - b0) * db) / length;
			// Order in the block: end 0, end 1, a third, two thirds.
			uint k = t < 1 / 6f ? 0u : t < 0.5f ? 2u : t < 5 / 6f ? 3u : 1u;
			bits |= k << i * 2;
		}
		for ( int i = 0; i < 4; i++ ) block[4 + i] = (byte)(bits >> i * 8);
	}

	/// <summary>One channel in eight steps (BC4).</summary>
	static void Single( ReadOnlySpan<float> p, int channel, Span<byte> block )
	{
		float low = 1, high = 0;
		for ( int i = channel; i < 64; i += 4 ) { float v = Math.Clamp( p[i], 0, 1 ); low = MathF.Min( low, v ); high = MathF.Max( high, v ); }
		int a = (int)(high * 255 + 0.5f), b = (int)(low * 255 + 0.5f);
		block[0] = (byte)a;
		block[1] = (byte)b;
		if ( a == b ) return;
		ulong bits = 0;
		for ( int i = 0; i < 16; i++ )
		{
			int step = Math.Clamp( (int)((a - p[i * 4 + channel] * 255) / (a - b) * 7 + 0.5f), 0, 7 );
			bits |= (ulong)(step == 0 ? 0 : step == 7 ? 1 : step + 1) << i * 3;
		}
		for ( int i = 0; i < 6; i++ ) block[2 + i] = (byte)(bits >> i * 8);
	}
}
