using System;

namespace UnrealEngine2.Formats;

internal struct UnrealLight
{
	public byte Hue, Saturation;
	public float Brightness, Radius;

	// UE2 interpolates between red, green and blue. Saturation adds white.
	public readonly Color Tint
	{
		get
		{
			Color hue = Hue <= 85 ? new( (85 - Hue) / 85f, Hue / 85f, 0 )
				: Hue <= 170 ? new( 0, (170 - Hue) / 85f, (Hue - 85) / 85f )
				: new( (Hue - 170) / 85f, 0, (255 - Hue) / 84f );
			return Color.Lerp( hue, Color.White, Saturation / 255f );
		}
	}

	public static float Intensity( float brightness )
	{
		float value = brightness * (1.4f / 255);
		return Math.Clamp( 0.7f * value / (MathF.Sqrt( value ) + 0.01f), 0, 1 );
	}

	public static float WorldRadius( float radius ) => (radius + 1) * 25;
}
