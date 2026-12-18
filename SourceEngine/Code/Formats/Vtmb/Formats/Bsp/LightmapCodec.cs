using System;

namespace Source1.Vtmb;

/// <summary>
/// Decodes lump 8 luxels and converts them to the gamma-space texels Bloodlines' DX8 lightmap pages hold.
/// The world shader multiplies those texels by two (<c>mat_overbright 2</c>), so a texel of 0.5 is full brightness.
/// </summary>
internal static class LightmapCodec
{
	public const int StyleCount = 64;
	private static readonly float[] ExponentScales = BuildExponentScales();
	private static readonly byte[] GammaTable = BuildGammaTable();

	private static float[] BuildExponentScales()
	{
		var result = new float[256];
		for ( int i = 0; i < result.Length; i++ )
			result[i] = (float)(Math.Pow( 2.0, (sbyte)i ) / 255.0);
		return result;
	}

	/// <summary>Linear light in 1/1024 steps to the overbright gamma texel: <c>0.5 * linear^(1/2.2)</c>, clamped.</summary>
	private static byte[] BuildGammaTable()
	{
		var result = new byte[4096];
		for ( int i = 0; i < result.Length; i++ )
			result[i] = (byte)Math.Clamp( Math.Round( Math.Pow( i / 1024.0, 1.0 / 2.2 ) * 0.5 * 255.0 ), 0, 255 );
		return result;
	}

	/// <summary>A <c>ColorRGBExp32</c> luxel as linear light, where 1.0 is a stored value of 255.</summary>
	public static Vector3 Decode( ReadOnlySpan<byte> sample )
	{
		float scale = ExponentScales[sample[3]];
		return new Vector3( sample[0] * scale, sample[1] * scale, sample[2] * scale );
	}

	public static byte ToTexel( float linear ) => GammaTable[(int)Math.Clamp( MathF.Round( linear * 1024.0f ), 0, GammaTable.Length - 1 )];

	/// <summary>A style's brightness at <paramref name="frame"/>: <c>'a'</c> is 0, <c>'m'</c> is 1, <c>'z'</c> about 2.08.</summary>
	public static float StyleValue( string pattern, int frame )
	{
		if ( string.IsNullOrEmpty( pattern ) )
			return 1.0f;
		int index = (frame % pattern.Length + pattern.Length) % pattern.Length;
		return (pattern[index] - 'a') * 22.0f / 264.0f;
	}
}
