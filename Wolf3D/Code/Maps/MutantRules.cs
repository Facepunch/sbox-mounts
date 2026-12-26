using System;

namespace Wolf3D;

internal static class MutantRules
{
	internal static bool Biped( string name ) =>
		name.Contains( "biped", StringComparison.OrdinalIgnoreCase ) ||
		name.Contains( "bip01", StringComparison.OrdinalIgnoreCase );

	internal static bool Proportions( float x, float y, float z ) => z is >= 48 and <= 100 && Math.Max( x, y ) < z;

	internal static ReadOnlySpan<(float X, float Y)> Offsets => offsets;
	static readonly (float X, float Y)[] offsets = Build();
	static (float, float)[] Build()
	{
		var result = new (float, float)[32];
		int i = 0;
		foreach ( int r in new[] { 32, 48, 64, 96 } )
			for ( int angle = 0; angle < 360; angle += 45 )
			{
				double a = angle * Math.PI / 180;
				result[i++] = ((float)(Math.Cos( a ) * r), (float)(Math.Sin( a ) * r));
			}
		return result;
	}
}
