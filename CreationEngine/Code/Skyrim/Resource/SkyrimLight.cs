using CreationEngine.Formats;
using Sandbox.Rendering;

namespace CreationEngine;

/// <summary>
/// The light and fog of cells and worldspaces, as the engine has them.
/// </summary>
static class SkyrimLight
{
	public const float Gamma = 2.2f;

	/// <summary>The index that light probes know the directional light by.</summary>
	public const byte DirectionalIndex = 0;

	/// <summary>The sides of a light probe.</summary>
	public const int ProbeSides = 6;

	/// <summary>
	/// The fog's color goes from near to far as it gets thicker, but the engine's only has one. This is where in between
	/// is closest, since thicker fog matters more.
	/// </summary>
	const float FogColorFraction = 0.75f;

	/// <summary>The range of the most that exposure can brighten a view, from the engine's default up.</summary>
	const float MinMaxExposure = 3, MaxMaxExposure = 8;

	/// <summary>A gamma space color, scaled by a fade, in linear space.</summary>
	public static Color ToLinear( Color32 color, float fade )
	{
		return new Color( Channel( color.r ), Channel( color.g ), Channel( color.b ) );

		float Channel( byte value ) => MathF.Pow( value / 255f * fade, Gamma );
	}

	public static void SetFog( Fog fog, CellLighting lighting, Units units )
	{
		// Blending in gamma space over something dark is the same as raising how much there is to the gamma.
		fog.Mode = FogMode.Distance;
		fog.DistanceRange = new Vector2( lighting.FogNear, lighting.FogFar ) * units.Scale;
		fog.FalloffExponent = lighting.FogPower * Gamma;
		fog.MaximumOpacity = MathF.Pow( Math.Min( lighting.FogMax, 1 ), Gamma );
		fog.ColorSource = FogColorSource.Constant;
		fog.Color = ToLinear( Color32.Lerp( lighting.FogNearColor, lighting.FogFarColor, FogColorFraction ), 1 );
		fog.SunLightingEnabled = false;
	}

	public static void SetImageSpace( Tonemapping tonemapping, ColorAdjustments adjustments, ImageSpace imageSpace )
	{
		tonemapping.MinimumExposure = 1;
		tonemapping.MaximumExposure = Math.Clamp( imageSpace.EyeAdaptStrength, MinMaxExposure, MaxMaxExposure );

		// Contrast is left out, since the game's is around the average of what's seen and the engine's is around gray.
		adjustments.Saturation = imageSpace.Saturation;
		adjustments.Brightness = imageSpace.Brightness;
	}

	/// <summary>
	/// A single light probe, for ambient light that's the same everywhere.
	/// </summary>
	/// <param name="lighting">The light.</param>
	/// <param name="hasDirectional">Whether there's a directional light.</param>
	/// <param name="create">Creates a volume texture from its name, depth, format and data.</param>
	public static (Texture Color, Texture Indices, Texture Scalars) CreateProbe( CellLighting lighting, bool hasDirectional, Func<string, int, ImageFormat, byte[], Texture> create )
	{
		// A probe's sides are for what faces +X, +Y, +Z, -X, -Y and -Z, and are lit by what travels the other way.
		// For +X, that's what travels along -Y in the game's space.
		ReadOnlySpan<int> sides = [3, 0, 5, 2, 1, 4];
		var data = new byte[ProbeSides * 4 * sizeof( ushort )];
		for ( int i = 0; i < sides.Length; i++ )
		{
			var color = ToLinear( lighting.Ambient[sides[i]], 1 );
			Write( data, i * 4, color.r );
			Write( data, i * 4 + 1, color.g );
			Write( data, i * 4 + 2, color.b );
			Write( data, i * 4 + 3, 1 );
		}

		// What's lit by a probe only gets directional light that the probe has the index and strength of.
		byte[] indices = [255, 255, 255, 255];
		var strengths = new byte[indices.Length * sizeof( ushort )];
		if ( hasDirectional )
		{
			indices[0] = DirectionalIndex;
			Write( strengths, 0, 1 );
		}

		return (create( "ambient", ProbeSides, ImageFormat.RGBA16161616F, data ),
			create( "indices", 1, ImageFormat.RGBA8888, indices ),
			create( "strengths", 1, ImageFormat.RGBA16161616F, strengths ));

		static void Write( byte[] data, int index, float value ) => BitConverter.TryWriteBytes( data.AsSpan( index * sizeof( ushort ) ), (Half)value );
	}
}
