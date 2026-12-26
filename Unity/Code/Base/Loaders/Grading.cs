using System.Buffers.Binary;

namespace Unity;

/// <summary>
/// High definition colour grading: shadows, midtones and highlights, then lift, gamma and gain, each a colour with an
/// offset in w. The limits are where shadows end and highlights begin, in luminance. All in linear sRGB.
/// </summary>
internal sealed record Grading( Vector4 Shadows, Vector4 Midtones, Vector4 Highlights, Vector4 Limits, Vector4 Lift, Vector4 Gamma, Vector4 Gain )
{
	public static readonly Vector4 Neutral = new( 1, 1, 1, 0 );

	static float Luminance( Vector3 c ) => c.x * 0.2126f + c.y * 0.7152f + c.z * 0.0722f;

	// Shadows, midtones and highlights are gamma colours, and their offset counts four times over when it brightens.
	static Vector3 Tone( Vector4 c )
	{
		float offset = c.w * (c.w < 0 ? 1 : 4);
		var linear = new Color( c.x, c.y, c.z ).ToLinear();
		return new( MathF.Max( linear.x + offset, 0 ), MathF.Max( linear.y + offset, 0 ), MathF.Max( linear.z + offset, 0 ) );
	}

	// Lift, gamma and gain are gamma colours, scaled once linear, that keep only their colour away from grey, plus the offset
	// as it is. Unity 6.4's pipeline does it so; older ones scaled the gamma colour and its offset together.
	static Vector3 Wheel( Vector4 c, float scale )
	{
		var linear = new Color( c.x, c.y, c.z ).ToLinear();
		var colour = new Vector3( linear.x, linear.y, linear.z ) * scale;
		return colour - Luminance( colour ) + c.w;
	}

	static float Smoothstep( float from, float to, float x )
	{
		float t = Math.Clamp( (x - from) / (to - from), 0, 1 );
		return t * t * (3 - 2 * t);
	}

	public Vector3 Apply( Vector3 c )
	{
		float luminance = Luminance( c );
		float shadows = 1 - Smoothstep( Limits.x, Limits.y, luminance ), highlights = Smoothstep( Limits.z, Limits.w, luminance );
		c = c * Tone( Shadows ) * shadows + c * Tone( Midtones ) * (1 - shadows - highlights) + c * Tone( Highlights ) * highlights;
		c = c * (Wheel( Gain, 0.8f ) + 1) + Wheel( Lift, 0.15f );
		var gamma = Wheel( Gamma, 0.8f ) + 1;
		return new( Power( c.x, gamma.x ), Power( c.y, gamma.y ), Power( c.z, gamma.z ) );
	}

	static float Power( float x, float gamma ) => MathF.Sign( x ) * MathF.Pow( MathF.Abs( x ), 1 / MathF.Max( gamma, 0.001f ) );

	/// <summary>The colour that grades to this one.</summary>
	public Vector3 Invert( Vector3 target )
	{
		var c = target;
		for ( int i = 0; i < 16; i++ )
		{
			var graded = Apply( c );
			c *= new Vector3( Ratio( target.x, graded.x ), Ratio( target.y, graded.y ), Ratio( target.z, graded.z ) );
		}
		return c;
	}

	static float Ratio( float target, float graded ) => graded > 0 ? target / graded : 1;

	/// <summary>Grading as a lookup for tonemap.shader: 32 blue slices, red across and green down, over LogC to go past white.</summary>
	public Texture Lookup( string name )
	{
		const int size = 32;
		var bytes = new byte[size * size * size * 8];
		for ( int blue = 0; blue < size; blue++ )
			for ( int green = 0; green < size; green++ )
				for ( int red = 0; red < size; red++ )
				{
					var c = Apply( new Vector3( LogCToLinear( red / (size - 1f) ), LogCToLinear( green / (size - 1f) ), LogCToLinear( blue / (size - 1f) ) ) );
					var texel = bytes.AsSpan( (green * size * size + blue * size + red) * 8 );
					BinaryPrimitives.WriteHalfLittleEndian( texel, (Half)c.x );
					BinaryPrimitives.WriteHalfLittleEndian( texel[2..], (Half)c.y );
					BinaryPrimitives.WriteHalfLittleEndian( texel[4..], (Half)c.z );
					BinaryPrimitives.WriteHalfLittleEndian( texel[6..], (Half)1 );
				}
		return Texture.Create( size * size, size, ImageFormat.RGBA16161616F ).WithName( name ).WithData( bytes ).Finish();
	}

	/// <summary>ALEXA LogC (EI 1000), the encoding Unity's grading lookups span.</summary>
	static float LogCToLinear( float t ) => t > 5.301883f * 0.011361f + 0.092819f
		? (MathF.Pow( 10, (t - 0.386036f) / 0.244161f ) - 0.047996f) / 5.555556f
		: (t - 0.092819f) / 5.301883f;
}
