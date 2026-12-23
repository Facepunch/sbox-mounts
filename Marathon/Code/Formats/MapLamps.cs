namespace Marathon.Formats;

/// <summary>
/// The lamps of an area (class 8080854B). Each is a volume in the map, with small shaders that light what is inside;
/// colour and cone are found among the constants of the first.
/// </summary>
internal static class MapLamps
{
	/// <param name="Reach">In metres.</param>
	/// <param name="Color">Linear, multiplied by its strength.</param>
	/// <param name="Cone">Cosine of the angle from its Y axis at which the light ends; below zero it shines all round.</param>
	public readonly record struct Lamp( Vector3 Position, Rotation Rotation, float Reach, Vector3 Color, float Cone );

	const int LampSize = 0x130, PlaceSize = 0x20;

	public static IEnumerable<Lamp> Read( byte[] d, Func<uint, byte[]> tag, Func<uint, byte[]> data )
	{
		var (count, lamps) = TigerArray.Of( d, 0x30 );
		var (placeCount, places) = TigerArray.Of( d, 0x40 );
		for ( int i = 0; i < Math.Min( count, placeCount ); i++ )
		{
			int at = lamps + i * LampSize, place = places + i * PlaceSize;
			if ( tag( TigerArray.U32( d, at + 0xF4 ) ) is not { Length: > 0x2E8 } material || Shine( material, data ) is not { } shine ) continue;
			float reach = MathF.Max( MathF.Abs( TigerArray.F( d, at + 0x90 ) ), MathF.Max( MathF.Abs( TigerArray.F( d, at + 0xA4 ) ), MathF.Abs( TigerArray.F( d, at + 0xB8 ) ) ) );
			yield return new Lamp( TigerArray.Vector( d, place + 0x10 ), TigerArray.Turn( d, place ), reach, shine.Color, shine.Cone );
		}
	}

	/// <summary>A colour is followed by its own brightness, which tells it from other constants.</summary>
	static bool IsColor( float r, float g, float b, float brightness )
	{
		float real = r * 0.3f + g * 0.59f + b * 0.11f;
		return r >= 0 && g >= 0 && b >= 0 && real > 0.002f && MathF.Abs( real - brightness ) < real * 0.02f;
	}

	static (Vector3 Color, float Cone)? Shine( byte[] material, Func<uint, byte[]> data )
	{
		float[] c;
		try { c = new DxilMaterial( material, null, data ).Constants; }
		catch ( Exception e ) when ( e is ArgumentException or IndexOutOfRangeException ) { return null; }

		var color = Vector3.Zero;
		float cone = -1;
		for ( int r = 45; r * 4 + 3 < c.Length; r++ )
		{
			var v = new Vector3( c[r * 4], c[r * 4 + 1], c[r * 4 + 2] );
			if ( IsColor( v.x, v.y, v.z, c[r * 4 + 3] ) ) { if ( v.Length > color.Length ) color = v; }
			// Scale and offset that fade the light from its axis outwards; they add up to one.
			else if ( MathF.Abs( v.x + v.y - 1 ) < 0.002f && v.x is > 0.3f and < 200 && v.x != 1 && c[r * 4 + 3] == 0 && r < 54 ) cone = -v.y / v.x;
		}
		if ( color.Length > 0.002f ) return (color, cone);

		// A flickering lamp: its colour, and its strength at the brightest, are constants of the program that makes it flicker.
		var (count, at) = TigerArray.Of( material, 0x2A8 );
		float strength = 0;
		for ( int i = 0; i < count; i++ )
		{
			float x = TigerArray.F( material, at + i * 16 ), y = TigerArray.F( material, at + i * 16 + 4 ), z = TigerArray.F( material, at + i * 16 + 8 ), w = TigerArray.F( material, at + i * 16 + 12 );
			if ( x != y && IsColor( x, y, z, w ) ) color = new( x, y, z );
			else if ( x == y && y == z && z == w && x is > 1 and < 1000 ) strength = MathF.Max( strength, x );
		}
		return color.Length > 0.002f ? (color * MathF.Max( 1, strength * 0.5f ), cone) : null;
	}
}
