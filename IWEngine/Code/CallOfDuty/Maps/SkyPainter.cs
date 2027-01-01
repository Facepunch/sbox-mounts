using IWEngine.CallOfDuty.Formats;

namespace IWEngine.CallOfDuty;

/// <summary>Puts the six pictures of a sky together the way the engine wants them.</summary>
static class SkyPainter
{
	const int Size = 512;

	/// <returns>The sides in the engine's order, or null when some are missing.</returns>
	public static Pixels[] Read( GameMount game, string sky )
	{
		if ( sky is null ) return null;
		var pictures = new Dictionary<string, Pixels>();
		foreach ( var side in new[] { "rt", "lf", "bk", "ft", "up", "dn" } )
			if ( game.ReadPicture( $"{sky}_{side}" ) is { } picture ) pictures[side] = new( PixelFormat.Rgba8, picture.Width, picture.Height, TextureDecoder.ToRgba( picture ) );
		if ( !pictures.ContainsKey( "ft" ) ) return null;
		var sides = new Pixels[6];
		Sandbox.Utility.Parallel.For( 0, 6, i => sides[i] = Paint( i, pictures ) );
		return sides;
	}

	/// <summary>Where a side's right, lower and own direction point.</summary>
	static (Vector3 Right, Vector3 Down, Vector3 Way) SideOf( int side ) => side switch
	{
		0 => (new( 0, 0, -1 ), new( 0, -1, 0 ), new( 1, 0, 0 )),
		1 => (new( 0, 0, 1 ), new( 0, -1, 0 ), new( -1, 0, 0 )),
		2 => (new( 1, 0, 0 ), new( 0, 0, 1 ), new( 0, 1, 0 )),
		3 => (new( 1, 0, 0 ), new( 0, 0, -1 ), new( 0, -1, 0 )),
		4 => (new( 1, 0, 0 ), new( 0, -1, 0 ), new( 0, 0, 1 )),
		_ => (new( -1, 0, 0 ), new( 0, -1, 0 ), new( 0, 0, -1 ))
	};

	static Pixels Paint( int side, Dictionary<string, Pixels> pictures )
	{
		var (right, down, forward) = SideOf( side );
		var data = new byte[Size * Size * 4];
		for ( int y = 0; y < Size; y++ )
			for ( int x = 0; x < Size; x++ )
			{
				var way = right * ((x + 0.5f) / Size * 2 - 1) + down * ((y + 0.5f) / Size * 2 - 1) + forward;
				var (name, u, v) = Look( way );
				int to = (y * Size + x) * 4;
				data[to + 3] = 255;
				if ( !pictures.TryGetValue( name, out var picture ) ) continue;
				int px = Math.Clamp( (int)((u + 1) / 2 * picture.Width), 0, picture.Width - 1 ), py = Math.Clamp( (int)((v + 1) / 2 * picture.Height), 0, picture.Height - 1 );
				Array.Copy( picture.Data, (py * picture.Width + px) * 4, data, to, 3 );
			}
		return new( PixelFormat.Rgba8, Size, Size, data );
	}

	/// <summary>Which of the game's pictures is in a direction, and where in it: to the right and down, from -1 to 1.</summary>
	static (string, float, float) Look( Vector3 way )
	{
		float x = MathF.Abs( way.x ), y = MathF.Abs( way.y ), z = MathF.Abs( way.z );
		if ( x >= y && x >= z ) return way.x > 0 ? ("rt", -way.y / x, -way.z / x) : ("lf", way.y / x, -way.z / x);
		if ( y >= z ) return way.y > 0 ? ("bk", way.x / y, -way.z / y) : ("ft", -way.x / y, -way.z / y);
		return way.z > 0 ? ("up", -way.y / z, way.x / z) : ("dn", -way.y / z, -way.x / z);
	}
}
