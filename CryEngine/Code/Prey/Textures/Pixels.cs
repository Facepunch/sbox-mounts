using System;
using System.Collections.Generic;
using Prey.Formats;

namespace Prey.Textures;

/// <summary>An image, four bytes to a pixel.</summary>
internal sealed class Pixels( int width, int height )
{
	public readonly int Width = width, Height = height;
	public readonly byte[] Data = new byte[width * height * 4];

	public Pixels Halved()
	{
		var result = new Pixels( Math.Max( Width / 2, 1 ), Math.Max( Height / 2, 1 ) );
		for ( int y = 0; y < result.Height; y++ )
		{
			int y0 = Math.Min( y * 2, Height - 1 ) * Width, y1 = Math.Min( y * 2 + 1, Height - 1 ) * Width;
			for ( int x = 0; x < result.Width; x++ )
			{
				int x0 = Math.Min( x * 2, Width - 1 ), x1 = Math.Min( x * 2 + 1, Width - 1 );
				int to = (y * result.Width + x) * 4;
				for ( int c = 0; c < 4; c++ )
					result.Data[to + c] = (byte)((Data[(y0 + x0) * 4 + c] + Data[(y0 + x1) * 4 + c] + Data[(y1 + x0) * 4 + c] + Data[(y1 + x1) * 4 + c] + 2) / 4);
			}
		}
		return result;
	}

	/// <summary>
	/// A surface's normals and how rough it is, the way the game has them: the normal's X and Y in one texture, each from
	/// -1 to 1, and how smooth it is in another. Here X, Y, Z and the roughness are the four channels.
	/// </summary>
	public static Pixels Surface( DdsFile normals, DdsFile gloss, float shininess )
	{
		var mip = normals.Mips[0];
		var result = new Pixels( mip.Width, mip.Height );
		var smooth = gloss is not null && gloss.Mips[0].Width == mip.Width && gloss.Mips[0].Height == mip.Height ? gloss.Mips[0].Data : null;
		float smoothest = Math.Clamp( shininess / 255f, 0, 1 );
		bool signed = normals.Format == DdsFile.Packing.Bc5Signed;
		int across = (mip.Width + 3) / 4;
		Span<float> xs = stackalloc float[16], ys = stackalloc float[16], glosses = stackalloc float[16];
		for ( int by = 0; by < (mip.Height + 3) / 4; by++ )
		{
			for ( int bx = 0; bx < across; bx++ )
			{
				int block = by * across + bx;
				Channel( mip.Data.AsSpan( block * 16, 8 ), xs, signed );
				Channel( mip.Data.AsSpan( block * 16 + 8, 8 ), ys, signed );
				glosses.Fill( 0.5f );
				if ( smooth is not null )
					Channel( smooth.AsSpan( block * 8, 8 ), glosses, false );

				for ( int i = 0; i < 16; i++ )
				{
					int px = bx * 4 + (i & 3), py = by * 4 + (i >> 2);
					if ( px >= mip.Width || py >= mip.Height )
						continue;
					float x = signed ? xs[i] : xs[i] * 2 - 1, y = signed ? ys[i] : ys[i] * 2 - 1;
					float z = MathF.Sqrt( Math.Max( 1 - x * x - y * y, 0 ) );
					int to = (py * mip.Width + px) * 4;
					result.Data[to] = (byte)Math.Clamp( x * 127.5f + 128, 0, 255 );
					result.Data[to + 1] = (byte)Math.Clamp( y * 127.5f + 128, 0, 255 );
					result.Data[to + 2] = (byte)Math.Clamp( z * 127.5f + 128, 0, 255 );
					result.Data[to + 3] = (byte)Math.Clamp( (1 - glosses[i] * smoothest) * 255 + 0.5f, 0, 255 );
				}
			}
		}
		return result;
	}

	/// <summary>Unpacks a colour picture, whichever way it's packed. Null when it isn't one.</summary>
	public static Pixels From( DdsFile file )
	{
		if ( file is null )
			return null;
		var mip = file.Mips[0];
		switch ( file.Format )
		{
			case DdsFile.Packing.Bc1:
				return FromBc1( mip );
			case DdsFile.Packing.Bc3:
				return FromBc1( mip, 16, 8 );
			case DdsFile.Packing.Bgra:
				var plain = new Pixels( mip.Width, mip.Height );
				for ( int i = 0; i + 3 < plain.Data.Length; i += 4 )
					(plain.Data[i], plain.Data[i + 1], plain.Data[i + 2], plain.Data[i + 3]) = (mip.Data[i + 2], mip.Data[i + 1], mip.Data[i], mip.Data[i + 3]);
				return plain;
			case DdsFile.Packing.Bc7:
				var result = new Pixels( mip.Width, mip.Height );
				int across = (mip.Width + 3) / 4;
				Span<byte> pixels = stackalloc byte[64];
				for ( int block = 0; block < across * ((mip.Height + 3) / 4); block++ )
				{
					Bc7.DecodeBlock( mip.Data.AsSpan( block * 16, 16 ), pixels );
					for ( int i = 0; i < 16; i++ )
					{
						int x = block % across * 4 + (i & 3), y = block / across * 4 + (i >> 2);
						if ( x < mip.Width && y < mip.Height )
							pixels.Slice( i * 4, 4 ).CopyTo( result.Data.AsSpan( (y * mip.Width + x) * 4, 4 ) );
					}
				}
				return result;
			default:
				return null;
		}
	}

	/// <summary>Takes on how clear a picture is that has that packed beside its colours.</summary>
	public Pixels Clear( DdsFile file )
	{
		if ( file.Format != DdsFile.Packing.Bc3 )
			return this;
		var data = file.Mips[0].Data;
		int across = (Width + 3) / 4;
		Span<int> steps = stackalloc int[8];
		for ( int block = 0; block < across * ((Height + 3) / 4); block++ )
		{
			int at = block * 16, a = data[at], b = data[at + 1];
			(steps[0], steps[1]) = (a, b);
			for ( int i = 1; i < 7; i++ )
				steps[i + 1] = a > b ? ((7 - i) * a + i * b) / 7 : i < 5 ? ((5 - i) * a + i * b) / 5 : i == 5 ? 0 : 255;
			ulong which = 0;
			for ( int i = 0; i < 6; i++ )
				which |= (ulong)data[at + 2 + i] << (i * 8);
			for ( int i = 0; i < 16; i++, which >>= 3 )
			{
				int x = block % across * 4 + (i & 3), y = block / across * 4 + (i >> 2);
				if ( x < Width && y < Height )
					Data[(y * Width + x) * 4 + 3] = (byte)steps[(int)(which & 7)];
			}
		}
		return this;
	}

	/// <summary>The same as large as this at most, and only as many pixels across and down as halve evenly.</summary>
	public Pixels Fitted( int most )
	{
		static int Even( int size, int most )
		{
			if ( size <= most && size % 4 == 0 )
				return size;
			int even = 4;
			while ( even * 2 <= Math.Min( size, most ) )
				even *= 2;
			return even;
		}
		int width = Even( Width, most ), height = Even( Height, most );
		if ( width == Width && height == Height )
			return this;
		var result = new Pixels( width, height );
		for ( int y = 0; y < height; y++ )
		{
			int y0 = y * Height / height, y1 = Math.Max( (y + 1) * Height / height, y0 + 1 );
			for ( int x = 0; x < width; x++ )
			{
				int x0 = x * Width / width, x1 = Math.Max( (x + 1) * Width / width, x0 + 1 );
				for ( int c = 0; c < 4; c++ )
				{
					int sum = 0;
					for ( int v = y0; v < y1; v++ )
					{
						for ( int u = x0; u < x1; u++ )
							sum += Data[(v * Width + u) * 4 + c];
					}
					result.Data[(y * width + x) * 4 + c] = (byte)(sum / ((y1 - y0) * (x1 - x0)));
				}
			}
		}
		return result;
	}

	static readonly float[] toLight = MakeToLight();

	static float[] MakeToLight()
	{
		var table = new float[256];
		for ( int i = 0; i < 256; i++ )
			table[i] = i / 255f <= 0.04045f ? i / 255f / 12.92f : MathF.Pow( (i / 255f + 0.055f) / 1.055f, 2.4f );
		return table;
	}

	static byte FromLight( float x ) => (byte)Math.Clamp( (x <= 0.0031308f ? x * 12.92f : 1.055f * MathF.Pow( x, 1 / 2.4f ) - 0.055f) * 255 + 0.5f, 0, 255 );

	/// <summary>
	/// The game has one texture for the light that a surface scatters and one for what it mirrors. Here there's one for its
	/// colour, and how much of it is metal is in the last channel.
	/// </summary>
	public static Pixels Metal( Pixels diffuse, Pixels mirrors, float[] strength )
	{
		const float plain = 0.04f;
		var result = new Pixels( diffuse.Width, diffuse.Height );
		for ( int y = 0; y < result.Height; y++ )
		{
			for ( int x = 0; x < result.Width; x++ )
			{
				int to = (y * result.Width + x) * 4, from = (y * mirrors.Height / result.Height * mirrors.Width + x * mirrors.Width / result.Width) * 4;
				float dr = toLight[diffuse.Data[to]], dg = toLight[diffuse.Data[to + 1]], db = toLight[diffuse.Data[to + 2]];
				float sr = toLight[mirrors.Data[from]] * strength[0], sg = toLight[mirrors.Data[from + 1]] * strength[1], sb = toLight[mirrors.Data[from + 2]] * strength[2];
				float most = Math.Clamp( MathF.Max( sr, MathF.Max( sg, sb ) ), 0, 1 );
				float metal = 0;
				if ( most > plain )
				{
					float light = MathF.Sqrt( 0.299f * dr * dr + 0.587f * dg * dg + 0.114f * db * db ), shine = MathF.Sqrt( 0.299f * sr * sr + 0.587f * sg * sg + 0.114f * sb * sb );
					float b = light * (1 - most) / (1 - plain) + shine - 2 * plain, c = plain - shine;
					metal = Math.Clamp( (-b + MathF.Sqrt( MathF.Max( b * b - 4 * plain * c, 0 ) )) / (2 * plain), 0, 1 );
				}
				float keep = (1 - most) / (1 - plain) / MathF.Max( 1 - metal, 0.001f ), all = metal * metal;
				byte Mix( float d, float s ) => FromLight( Math.Clamp( d * keep * (1 - all) + (s - plain * (1 - metal)) / MathF.Max( metal, 0.001f ) * all, 0, 1 ) );
				result.Data[to] = Mix( dr, sr );
				result.Data[to + 1] = Mix( dg, sg );
				result.Data[to + 2] = Mix( db, sb );
				result.Data[to + 3] = (byte)(metal * 255 + 0.5f);
			}
		}
		return result;
	}

	/// <summary>An eye, whose iris is told apart by the last channel and gets its colour here.</summary>
	public Pixels Eyed( float[] iris )
	{
		var result = new Pixels( Width, Height );
		for ( int i = 0; i < Data.Length; i += 4 )
		{
			float part = Data[i + 3] / 255f, light = (toLight[Data[i]] + toLight[Data[i + 1]] + toLight[Data[i + 2]]) / 3;
			for ( int c = 0; c < 3; c++ )
				result.Data[i + c] = FromLight( Math.Clamp( toLight[Data[i + c]] * (1 - part) + light * iris[c] * 5 * part, 0, 1 ) );
			result.Data[i + 3] = 255;
		}
		return result;
	}

	/// <summary>
	/// What a Typhon mirrors, cut out like the strands of it are. The black of its skin scatters next to nothing: all there
	/// is to see of it is what it mirrors.
	/// </summary>
	public Pixels Oiled( float[] strength )
	{
		var result = new Pixels( Width, Height );
		for ( int i = 0; i < Data.Length; i += 4 )
		{
			for ( int c = 0; c < 3; c++ )
				result.Data[i + c] = FromLight( Math.Clamp( strength[c], 0, 1 ) );
			result.Data[i + 3] = Data[i + 3];
		}
		return result;
	}

	/// <summary>
	/// The game lights Typhon by nothing around them but always by the same picture: a dark place with one cold blue light in
	/// it, and an ember of red. This is what their wet skin mirrors of that, wherever they are.
	/// </summary>
	/// <param name="surface">Normals, before they're packed.</param>
	public static Pixels Sheen( Pixels surface )
	{
		var result = new Pixels( surface.Width, surface.Height );
		for ( int y = 0; y < result.Height; y++ )
		{
			for ( int x = 0; x < result.Width; x++ )
			{
				int to = (y * result.Width + x) * 4;
				// Bumps are a little steeper here, so that more of them catch the light
				float nx = (surface.Data[to] / 127.5f - 1) * 1.6f, ny = (surface.Data[to + 1] / 127.5f - 1) * 1.6f, nz = MathF.Max( surface.Data[to + 2] / 127.5f - 1, 0.05f );
				float length = MathF.Sqrt( nx * nx + ny * ny + nz * nz );
				(nx, ny, nz) = (nx / length, ny / length, nz / length);
				float rx = 2 * nz * nx, ry = 2 * nz * ny, rz = 2 * nz * nz - 1;
				float blue = MathF.Max( rx * 0.44f + ry * 0.5f + rz * 0.745f, 0 ), red = MathF.Max( rx * -0.68f + ry * -0.3f + rz * 0.67f, 0 );
				float cold = MathF.Pow( blue, 26 ) + MathF.Pow( blue, 5 ) * 0.1f, warm = MathF.Pow( red, 12 ) * 0.16f;
				result.Data[to] = FromLight( Math.Clamp( cold * 0.33f + warm, 0, 1 ) );
				result.Data[to + 1] = FromLight( Math.Clamp( cold * 0.72f + warm * 0.2f, 0, 1 ) );
				result.Data[to + 2] = FromLight( Math.Clamp( cold + warm * 0.1f, 0, 1 ) );
				result.Data[to + 3] = 255;
			}
		}
		return result;
	}

	/// <summary>One picture of a sheet of them.</summary>
	public Pixels Cut( int left, int top, int width, int height )
	{
		var result = new Pixels( width, height );
		for ( int y = 0; y < height; y++ )
			Array.Copy( Data, ((top + y) * Width + left) * 4, result.Data, y * width * 4, width * 4 );
		return result;
	}

	/// <summary>How solid each pixel of a colour picture is that's packed with that, from 0 to 1.</summary>
	public static float[] Alpha( DdsFile.Mip mip )
	{
		var result = new float[mip.Width * mip.Height];
		int across = (mip.Width + 3) / 4;
		Span<float> values = stackalloc float[16];
		for ( int block = 0; block < across * ((mip.Height + 3) / 4); block++ )
		{
			Channel( mip.Data.AsSpan( block * 16, 8 ), values, false );
			for ( int i = 0; i < 16; i++ )
			{
				int x = block % across * 4 + (i & 3), y = block / across * 4 + (i >> 2);
				if ( x < mip.Width && y < mip.Height )
					result[y * mip.Width + x] = values[i];
			}
		}
		return result;
	}

	/// <param name="stride">How many bytes there are to a block, and which of them its colours begin at.</param>
	public static Pixels FromBc1( DdsFile.Mip mip, int stride = 8, int start = 0 )
	{
		var result = new Pixels( mip.Width, mip.Height );
		int across = (mip.Width + 3) / 4;
		Span<int> colors = stackalloc int[12];
		for ( int block = 0; block < across * ((mip.Height + 3) / 4); block++ )
		{
			var from = mip.Data.AsSpan( block * stride + start, 8 );
			int a = from[0] | from[1] << 8, b = from[2] | from[3] << 8;
			bool four = a > b || stride > 8;
			for ( int i = 0; i < 2; i++ )
			{
				int packed = i == 0 ? a : b;
				colors[i * 3] = (packed >> 11) * 255 / 31;
				colors[i * 3 + 1] = (packed >> 5 & 63) * 255 / 63;
				colors[i * 3 + 2] = (packed & 31) * 255 / 31;
			}
			for ( int c = 0; c < 3; c++ )
			{
				colors[6 + c] = four ? (colors[c] * 2 + colors[3 + c]) / 3 : (colors[c] + colors[3 + c]) / 2;
				colors[9 + c] = four ? (colors[c] + colors[3 + c] * 2) / 3 : 0;
			}
			for ( int i = 0; i < 16; i++ )
			{
				int x = block % across * 4 + (i & 3), y = block / across * 4 + (i >> 2);
				if ( x >= mip.Width || y >= mip.Height )
					continue;
				int which = (from[4 + (i >> 2)] >> ((i & 3) * 2) & 3) * 3, to = (y * mip.Width + x) * 4;
				for ( int c = 0; c < 3; c++ )
					result.Data[to + c] = (byte)colors[which + c];
				result.Data[to + 3] = 255;
			}
		}
		return result;
	}

	/// <summary>One channel of a block of 4 by 4 pixels: two values, and for each pixel how far between them it is.</summary>
	static void Channel( ReadOnlySpan<byte> block, Span<float> values, bool signed )
	{
		float a = signed ? Math.Max( (sbyte)block[0] / 127f, -1 ) : block[0] / 255f;
		float b = signed ? Math.Max( (sbyte)block[1] / 127f, -1 ) : block[1] / 255f;
		bool full = signed ? (sbyte)block[0] > (sbyte)block[1] : block[0] > block[1];
		ulong bits = 0;
		for ( int i = 0; i < 6; i++ )
			bits |= (ulong)block[2 + i] << (8 * i);
		for ( int i = 0; i < 16; i++ )
		{
			int index = (int)(bits >> (3 * i)) & 7;
			values[i] = index switch
			{
				0 => a,
				1 => b,
				_ when full => (a * (8 - index) + b * (index - 1)) / 7,
				6 => signed ? -1 : 0,
				7 => 1,
				_ => (a * (6 - index) + b * (index - 1)) / 5,
			};
		}
	}

	/// <summary>
	/// The normals and roughness the way s&amp;box's shaders take them: which way the normal leans in red and green, the
	/// roughness in blue. Sizes are made before that, since what comes out can't be averaged.
	/// </summary>
	void Pack()
	{
		var d = Data;
		for ( int i = 0; i < d.Length; i += 4 )
		{
			float x = d[i] / 127.5f - 1, y = -(d[i + 1] / 127.5f - 1), z = Math.Max( d[i + 2] / 127.5f - 1, 0 );
			float sum = Math.Max( Math.Abs( x ) + Math.Abs( y ) + z, 0.001f );
			float px = x / sum, py = y / sum;
			d[i] = (byte)Math.Clamp( ((px + py) * 0.5f + 0.50196f) * 255 + 0.5f, 0, 255 );
			d[i + 1] = (byte)Math.Clamp( ((px - py) * 0.5f + 0.50196f) * 255 + 0.5f, 0, 255 );
			d[i + 2] = d[i + 3];
			d[i + 3] = 255;
		}
	}

	/// <summary>Every size of this surface as BC7, smallest first.</summary>
	/// <param name="normals">It's normals and roughness, rather than a colour.</param>
	public byte[] EncodeSurface( out int mips, bool normals = true )
	{
		var levels = new List<Pixels>();
		for ( var level = this; ; level = level.Halved() )
		{
			levels.Add( level );
			if ( level.Width == 1 && level.Height == 1 )
				break;
		}

		mips = levels.Count;
		var output = new List<byte>();
		levels.Reverse();
		foreach ( var level in levels )
		{
			if ( normals )
				level.Pack();
			output.AddRange( level.Encode() );
		}
		return output.ToArray();
	}

	byte[] Encode()
	{
		int across = (Width + 3) / 4, down = (Height + 3) / 4;
		var output = new byte[across * down * 16];
		Span<byte> block = stackalloc byte[64];
		for ( int by = 0; by < down; by++ )
		{
			for ( int bx = 0; bx < across; bx++ )
			{
				for ( int i = 0; i < 16; i++ )
				{
					int x = Math.Min( bx * 4 + (i & 3), Width - 1 ), y = Math.Min( by * 4 + (i >> 2), Height - 1 );
					Data.AsSpan( (y * Width + x) * 4, 4 ).CopyTo( block.Slice( i * 4, 4 ) );
				}
				Bc7.EncodeMode6( block, output.AsSpan( (by * across + bx) * 16, 16 ) );
			}
		}
		return output;
	}
}
