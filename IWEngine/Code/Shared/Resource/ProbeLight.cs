namespace IWEngine;

/// <summary>Light for everything on a map that isn't a wall. The engine keeps it as small maps of all directions, one for each point.</summary>
static class ProbeLight
{
	const int LightTile = 8, DistanceTile = 16;
	/// <summary>How far outside of the points things are lit like at the edge.</summary>
	const float Beyond = 20000;

	/// <summary>The ways in which a point's light is asked for.</summary>
	static Vector3[] Ways()
	{
		var ways = new Vector3[LightTile * LightTile];
		// The engine looks the other way
		for ( int i = 0; i < ways.Length; i++ ) ways[i] = -Unfold( new Vector2( i % LightTile + 0.5f, i / LightTile + 0.5f ) / LightTile );
		return ways;
	}

	/// <summary>What the points give off, for a volume with so many of them. It's slow, but safe on any thread.</summary>
	/// <param name="known">Which of them there are, or null when nobody has to know.</param>
	/// <inheritdoc cref="Fill"/>
	public static byte[] Shine( Vector3Int count, Func<int, int, int, Func<Vector3, Vector3>> prepare, byte[] known = null )
	{
		var ways = Ways();
		var light = new byte[count.x * count.y * count.z * LightTile * LightTile * 8];
		Sandbox.Utility.Parallel.For( 0, count.y * count.z, row =>
		{
			int py = row % count.y, pz = row / count.y;
			for ( int px = 0; px < count.x; px++ )
			{
				if ( prepare( px, py, pz ) is not { } shine ) continue;
				if ( known is not null ) RealLight.Put( known, (row * count.x + px) * 8 + 6, 1 );
				for ( int i = 0; i < ways.Length; i++ )
				{
					var color = shine( ways[i] );
					int to = (((pz * count.y + py) * LightTile + i / LightTile) * count.x * LightTile + px * LightTile + i % LightTile) * 8;
					for ( int c = 0; c < 3; c++ ) RealLight.Put( light, to + c * 2, color[c] );
					RealLight.Put( light, to + 6, 1 );
				}
			}
		} );
		return light;
	}

	static Texture Solid( int width, int height, int depth, ImageFormat format, byte[] data ) => Texture.CreateVolume( width, height, depth, format ).WithData( data ).Finish();
	static Texture Irradiance( Vector3Int count, byte[] light ) => Solid( count.x * LightTile, count.y * LightTile, count.z, ImageFormat.RGBA16161616F, light );

	/// <summary>Give a volume other light than before, such as when lamps come on.</summary>
	/// <returns>What to dispose of with the map. That of before isn't needed any more.</returns>
	public static Texture Relight( IndirectLightVolume volume, byte[] light )
	{
		volume.IrradianceTexture = Irradiance( volume.ProbeCounts, light );
		// It only looks at its pictures when it starts
		volume.Enabled = false;
		volume.Enabled = true;
		return volume.IrradianceTexture;
	}

	/// <summary>Fill a volume whose place and density are known already.</summary>
	/// <param name="prepare">Gets a point by its three numbers and gives what tells the real light from each side of it, or null where nothing is known. Has to be safe on any thread.</param>
	/// <returns>What to dispose of with the map.</returns>
	public static Texture[] Fill( IndirectLightVolume volume, Func<int, int, int, Func<Vector3, Vector3>> prepare )
	{
		var count = volume.ProbeCounts;
		var known = new byte[count.x * count.y * count.z * 8];
		var light = Shine( count, prepare, known );
		// Nothing is in the way of any of them, as the map's own light already knows about its walls.
		// It's red all over, which takes eight times less room in blocks
		var distance = new byte[count.x * count.y * count.z * DistanceTile * DistanceTile / 2];
		for ( int i = 0; i < distance.Length; i += 8 ) (distance[i + 1], distance[i + 3]) = (0xF8, 0xF8);

		volume.IrradianceTexture = Irradiance( count, light );
		volume.DistanceTexture = Solid( count.x * DistanceTile, count.y * DistanceTile, count.z, ImageFormat.DXT1, distance );
		volume.RelocationTexture = Solid( count.x, count.y, count.z, ImageFormat.RGBA16161616F, known );
		volume.BakeVersion = 1;
		volume.BlendDistance = Beyond;
		volume.Enabled = true;
		return [volume.IrradianceTexture, volume.DistanceTexture, volume.RelocationTexture];
	}

	/// <summary>The direction that belongs to a place on a square that's folded around a ball.</summary>
	static Vector3 Unfold( Vector2 at )
	{
		at = at * 2 - Vector2.One;
		float z = 1 - MathF.Abs( at.x ) - MathF.Abs( at.y );
		if ( z < 0 ) at = new( (1 - MathF.Abs( at.y )) * (at.x >= 0 ? 1 : -1), (1 - MathF.Abs( at.x )) * (at.y >= 0 ? 1 : -1) );
		return new Vector3( at.x, at.y, z ).Normal;
	}
}
