using System.Numerics;
using V3 = System.Numerics.Vector3;
using V4 = System.Numerics.Vector4;

namespace Unity;

/// <summary>
/// Blurs a cube map's mips by roughness, as s&amp;box does for its own probes. HDRP keeps probes as one sharp mip and
/// filters them as it loads, and with one mip every surface would mirror the room.
/// </summary>
internal static class CubeFilter
{
	/// <summary>s&amp;box's own probes have seven mips (envmap_filtering's NUM_MIPS).</summary>
	const int Levels = 7;
	const int Samples = 48;

	/// <summary>
	/// The mips, small to large with a mip's faces together, or null for a format it can't filter. <paramref name="turn"/>
	/// turns what each texel shows.
	/// </summary>
	public static byte[] Filter( TextureData data, out int mips, Quaternion? turn = null )
	{
		mips = Math.Min( Levels, BitOperations.Log2( (uint)data.Width ) + 1 );
		if ( data.Faces != 6 || data.Width != data.Height || data.Format != ImageFormat.RGBA16161616F || mips < 2 ) return null;

		// A box pyramid of the cube to read from, down to one texel, so each sample reads the size of its lobe
		var source = Decode( data );
		if ( turn is { } rotation ) source = Turn( source, rotation );
		var pyramid = new List<V4[][]> { source };
		for ( int size = data.Width / 2; size >= 1; size /= 2 ) pyramid.Add( Downsample( pyramid[^1], size ) );

		var levels = new V4[mips][][];
		levels[0] = pyramid[0];
		for ( int mip = 1; mip < mips; mip++ )
		{
			float roughness = MathF.Pow( (float)mip / mips, 2 );
			levels[mip] = Convolve( pyramid, data.Width >> mip, roughness * roughness );
		}

		int bytes = 0;
		for ( int mip = 0; mip < mips; mip++ ) bytes += 6 * (data.Width >> mip) * (data.Width >> mip) * 8;
		var result = new byte[bytes];
		int position = 0;
		for ( int mip = mips - 1; mip >= 0; mip-- )
			foreach ( var face in levels[mip] )
				foreach ( var texel in face )
				{
					var span = result.AsSpan( position, 8 );
					BitConverter.TryWriteBytes( span, (Half)texel.X );
					BitConverter.TryWriteBytes( span[2..], (Half)texel.Y );
					BitConverter.TryWriteBytes( span[4..], (Half)texel.Z );
					BitConverter.TryWriteBytes( span[6..], (Half)texel.W );
					position += 8;
				}
		return result;
	}

	static V4[][] Decode( TextureData data )
	{
		int size = data.Width, face = size * size * 8;
		var faces = new V4[6][];
		for ( int f = 0; f < 6; f++ )
		{
			var texels = faces[f] = new V4[size * size];
			var span = data.Pixels.AsSpan( f * face, face );
			for ( int i = 0; i < texels.Length; i++ )
			{
				var texel = span.Slice( i * 8, 8 );
				texels[i] = new( Finite( BitConverter.ToHalf( texel ) ), Finite( BitConverter.ToHalf( texel[2..] ) ),
					Finite( BitConverter.ToHalf( texel[4..] ) ), Finite( BitConverter.ToHalf( texel[6..] ) ) );
			}
		}
		return faces;
	}

	static V4[][] Turn( V4[][] source, Quaternion rotation )
	{
		int size = (int)MathF.Sqrt( source[0].Length );
		var faces = new V4[6][];
		for ( int f = 0; f < 6; f++ )
		{
			var texels = faces[f] = new V4[size * size];
			for ( int y = 0; y < size; y++ )
				for ( int x = 0; x < size; x++ )
					texels[y * size + x] = Bilinear( source, V3.Transform( Direction( f, (x + 0.5f) / size * 2 - 1, (y + 0.5f) / size * 2 - 1 ), rotation ) );
		}
		return faces;
	}

	static float Finite( Half value ) => Half.IsFinite( value ) ? Math.Max( (float)value, 0 ) : 0;

	static V4[][] Downsample( V4[][] source, int size )
	{
		var faces = new V4[6][];
		for ( int f = 0; f < 6; f++ )
		{
			var from = source[f];
			var texels = faces[f] = new V4[size * size];
			for ( int y = 0; y < size; y++ )
				for ( int x = 0; x < size; x++ )
				{
					int i = y * 2 * size * 2 + x * 2, row = size * 2;
					texels[y * size + x] = (from[i] + from[i + 1] + from[i + row] + from[i + row + 1]) * 0.25f;
				}
		}
		return faces;
	}

	/// <summary>GGX importance sampling with each sample read from the pyramid's mip that matches its solid angle
	/// (GPU Gems 3's filtered importance sampling), with the view along the normal.</summary>
	static V4[][] Convolve( List<V4[][]> pyramid, int size, float alpha )
	{
		float a2 = alpha * alpha;
		float texelAngle = 4 * MathF.PI / (6f * pyramid[0][0].Length);
		var directions = new V3[Samples];
		var weights = new float[Samples];
		var mips = new float[Samples];
		for ( int i = 0; i < Samples; i++ )
		{
			// The half vector about +z, and the light reflected about it
			float u = (i + 0.5f) / Samples, v = ReverseBits( (uint)i ) / 4294967296f;
			float cosTheta = MathF.Sqrt( (1 - u) / (1 + (a2 - 1) * u) ), sinTheta = MathF.Sqrt( 1 - cosTheta * cosTheta );
			float phi = 2 * MathF.PI * v;
			directions[i] = new( 2 * cosTheta * sinTheta * MathF.Cos( phi ), 2 * cosTheta * sinTheta * MathF.Sin( phi ), 2 * cosTheta * cosTheta - 1 );
			weights[i] = Math.Max( directions[i].Z, 0 );
			float d = a2 / (MathF.PI * MathF.Pow( cosTheta * cosTheta * (a2 - 1) + 1, 2 ));
			float sampleAngle = 1 / (Samples * Math.Max( d / 4, 1e-6f ));
			mips[i] = Math.Clamp( 0.5f * MathF.Log2( sampleAngle / texelAngle ) + 1, 0, pyramid.Count - 1 );
		}

		var faces = new V4[6][];
		for ( int f = 0; f < 6; f++ ) faces[f] = new V4[size * size];
		for ( int row = 0; row < 6 * size; row++ )
		{
			int f = row / size, y = row % size;
			for ( int x = 0; x < size; x++ )
			{
				var normal = Direction( f, (x + 0.5f) / size * 2 - 1, (y + 0.5f) / size * 2 - 1 );
				var tangent = MathF.Abs( normal.Z ) < 0.999f ? V3.Normalize( V3.Cross( V3.UnitZ, normal ) ) : new V3( 1, 0, 0 );
				var bitangent = V3.Cross( normal, tangent );
				V4 sum = default;
				float total = 0;
				for ( int i = 0; i < Samples; i++ )
				{
					if ( weights[i] <= 0 ) continue;
					var l = tangent * directions[i].X + bitangent * directions[i].Y + normal * directions[i].Z;
					sum += Sample( pyramid, l, mips[i] ) * weights[i];
					total += weights[i];
				}
				faces[f][y * size + x] = total > 0 ? sum / total : Sample( pyramid, normal, 0 );
			}
		}
		return faces;
	}

	static uint ReverseBits( uint bits )
	{
		bits = (bits << 16) | (bits >> 16);
		bits = ((bits & 0x55555555) << 1) | ((bits & 0xAAAAAAAA) >> 1);
		bits = ((bits & 0x33333333) << 2) | ((bits & 0xCCCCCCCC) >> 2);
		bits = ((bits & 0x0F0F0F0F) << 4) | ((bits & 0xF0F0F0F0) >> 4);
		return ((bits & 0x00FF00FF) << 8) | ((bits & 0xFF00FF00) >> 8);
	}

	/// <summary>A texel's direction, by the graphics APIs' cube layout: faces +x, -x, +y, -y, +z, -z, rows from the top.</summary>
	static V3 Direction( int face, float s, float t ) => V3.Normalize( face switch
	{
		0 => new V3( 1, -t, -s ),
		1 => new V3( -1, -t, s ),
		2 => new V3( s, 1, t ),
		3 => new V3( s, -1, -t ),
		4 => new V3( s, -t, 1 ),
		_ => new V3( -s, -t, -1 )
	});

	static V4 Sample( List<V4[][]> pyramid, V3 direction, float mip )
	{
		int lower = (int)mip;
		if ( lower >= pyramid.Count - 1 ) return Bilinear( pyramid[^1], direction );
		float blend = mip - lower;
		var a = Bilinear( pyramid[lower], direction );
		return blend <= 0 ? a : V4.Lerp( a, Bilinear( pyramid[lower + 1], direction ), blend );
	}

	/// <summary>Bilinear within the face the direction points at, clamped at its edges.</summary>
	static V4 Bilinear( V4[][] faces, V3 d )
	{
		float ax = MathF.Abs( d.X ), ay = MathF.Abs( d.Y ), az = MathF.Abs( d.Z );
		int face; float s, t, ma;
		if ( ax >= ay && ax >= az ) { face = d.X > 0 ? 0 : 1; ma = ax; s = d.X > 0 ? -d.Z : d.Z; t = -d.Y; }
		else if ( ay >= az ) { face = d.Y > 0 ? 2 : 3; ma = ay; s = d.X; t = d.Y > 0 ? d.Z : -d.Z; }
		else { face = d.Z > 0 ? 4 : 5; ma = az; s = d.Z > 0 ? d.X : -d.X; t = -d.Y; }

		var texels = faces[face];
		int size = (int)MathF.Sqrt( texels.Length );
		float x = Math.Clamp( (s / ma + 1) * 0.5f * size - 0.5f, 0, size - 1 ), y = Math.Clamp( (t / ma + 1) * 0.5f * size - 0.5f, 0, size - 1 );
		int x0 = (int)x, y0 = (int)y, x1 = Math.Min( x0 + 1, size - 1 ), y1 = Math.Min( y0 + 1, size - 1 );
		float fx = x - x0, fy = y - y0;
		var top = V4.Lerp( texels[y0 * size + x0], texels[y0 * size + x1], fx );
		var bottom = V4.Lerp( texels[y1 * size + x0], texels[y1 * size + x1], fx );
		return V4.Lerp( top, bottom, fy );
	}
}
