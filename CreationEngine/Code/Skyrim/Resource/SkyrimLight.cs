namespace CreationEngine;

/// <summary>
/// The game's light, as the engine has it.
/// </summary>
static class SkyrimLight
{
	public const float Gamma = 2.2f;

	/// <summary>A gamma space color, scaled by a fade, in linear space.</summary>
	public static Color ToLinear( Color32 color, float fade )
	{
		return new Color( Channel( color.r ), Channel( color.g ), Channel( color.b ) );

		float Channel( byte value ) => MathF.Pow( value / 255f * fade, Gamma );
	}
}
