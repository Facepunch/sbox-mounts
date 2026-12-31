namespace IWEngine;

/// <summary>
/// The games multiply pictures with light the way both are on a screen. The engine does it with real amounts of
/// light, and gets the same result when the light is turned into those as well.
/// </summary>
static class RealLight
{
	public static float Linear( float value ) => MathF.Pow( MathF.Max( 0, value ), 2.2f );
	/// <summary>A share of what's on the screen, as the share of real light that the engine works with.</summary>
	public static byte Share( byte share ) => (byte)MathF.Round( Linear( share / 255f ) * 255 );

	/// <summary>Write one number of a picture whose colours have 16 bits.</summary>
	public static void Put( byte[] data, int at, float value )
	{
		ushort bits = BitConverter.HalfToUInt16Bits( (Half)value );
		(data[at], data[at + 1]) = ((byte)bits, (byte)(bits >> 8));
	}
}
