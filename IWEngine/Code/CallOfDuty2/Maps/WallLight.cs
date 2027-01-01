using IWEngine.CallOfDuty2.Formats;

namespace IWEngine.CallOfDuty2;

/// <summary>The sun of a map.</summary>
/// <param name="Way">Where it stands.</param>
/// <param name="Color">How bright it is where it shines, as on a screen.</param>
readonly record struct MapSun( Vector3 Way, Vector3 Color )
{
	/// <summary>The same as real light.</summary>
	public Color Real => new( RealLight.Linear( Color.x ), RealLight.Linear( Color.y ), RealLight.Linear( Color.z ) );

	public static MapSun Of( Dictionary<string, string>[] things )
	{
		var about = things.FirstOrDefault( x => x.GetValueOrDefault( "classname" ) == "worldspawn" ) ?? [];
		var turn = GameWorld.Three( about.GetValueOrDefault( "sundirection" ) ?? "-45 45 0" );
		var color = GameWorld.Three( about.GetValueOrDefault( "suncolor" ) ?? "1 1 1" ).ToVector();
		float most = MathF.Max( color.x, MathF.Max( color.y, color.z ) );
		// Some were written from 0 to 255
		if ( most > 1 ) color /= most;
		float power = GameWorld.Number( about.GetValueOrDefault( "sunlight" ), 1 ), spread = GameWorld.Number( about.GetValueOrDefault( "diffusefraction" ) );
		return new( Rotation.From( turn.X, turn.Y, 0 ).Forward, color * power * (1 - Math.Clamp( spread, 0, 1 )) );
	}
}

/// <summary>
/// The pictures of light on a map's walls. The makers painted what comes from everywhere, and the game adds the sun while it runs. The engine
/// has a sun of its own, so that people cast shadows, and only what that falls short of goes on the walls.
/// </summary>
sealed class WallLight
{
	/// <summary>How wide each picture is.</summary>
	public const int Size = GameWorld.SunSize;
	const int Half = GameWorld.LightSize, Page = Half * Half * 4, SunAt = Page * 3;
	/// <summary>The sun also counts this far around triangles, as edges are mixed with what's next to them.</summary>
	const float Edge = 1.5f;

	/// <summary>How much of the sun each place could get, and how its corners tint it.</summary>
	readonly float[] _shine = new float[Size * Size];
	readonly Vector3[] _tint = new Vector3[Size * Size];
	readonly byte[] _sure = new byte[Size * Size];

	static float[] Real => field ??= Enumerable.Range( 0, 256 ).Select( x => RealLight.Linear( x / 255f ) ).ToArray();

	/// <summary>Everything together for all of a level's pictures, the way the engine wants it.</summary>
	public static byte[][] Paint( GameWorld world, MapSun sun )
	{
		var done = new byte[world.Sheets.Length][];
		Sandbox.Utility.Parallel.For( 0, done.Length, i =>
		{
			var light = new WallLight();
			Array.Fill( light._tint, Vector3.One );
			foreach ( var surface in world.Surfaces ) if ( surface.Sheet == i ) light.Add( world.Vertices, surface.Indices, sun.Way );
			done[i] = light.Finish( world.Sheets[i], sun );
		} );
		return done;
	}

	void Add( WorldVertex[] all, int[] corners, Vector3 sun )
	{
		for ( int i = 0; i + 2 < corners.Length; i += 3 )
		{
			ref readonly WorldVertex one = ref all[corners[i]], two = ref all[corners[i + 1]], three = ref all[corners[i + 2]];
			Vector2 a = new Vector2( one.LightU, one.LightV ) * Size, b = new Vector2( two.LightU, two.LightV ) * Size, c = new Vector2( three.LightU, three.LightV ) * Size;
			float area = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
			if ( MathF.Abs( area ) < 0.0001f ) continue;
			var (na, nb, nc) = (Vector3.Dot( one.Normal.ToVector(), sun ), Vector3.Dot( two.Normal.ToVector(), sun ), Vector3.Dot( three.Normal.ToVector(), sun ));
			var (ta, tb, tc) = (TintOf( one ), TintOf( two ), TintOf( three ));
			// How far a dot may be outside, as a share of the triangle's height over that side
			float slackA = Edge * (c - b).Length / MathF.Abs( area ), slackB = Edge * (a - c).Length / MathF.Abs( area ), slackC = Edge * (b - a).Length / MathF.Abs( area );
			int left = Math.Max( 0, (int)(MathF.Min( a.x, MathF.Min( b.x, c.x ) ) - Edge) ), right = Math.Min( Size - 1, (int)(MathF.Max( a.x, MathF.Max( b.x, c.x ) ) + Edge) );
			int top = Math.Max( 0, (int)(MathF.Min( a.y, MathF.Min( b.y, c.y ) ) - Edge) ), bottom = Math.Min( Size - 1, (int)(MathF.Max( a.y, MathF.Max( b.y, c.y ) ) + Edge) );
			for ( int y = top; y <= bottom; y++ )
				for ( int x = left; x <= right; x++ )
				{
					float px = x + 0.5f, py = y + 0.5f;
					float wb = ((px - a.x) * (c.y - a.y) - (py - a.y) * (c.x - a.x)) / area, wc = ((b.x - a.x) * (py - a.y) - (b.y - a.y) * (px - a.x)) / area, wa = 1 - wb - wc;
					if ( wa < -slackA || wb < -slackB || wc < -slackC ) continue;
					int to = y * Size + x;
					byte sure = wa >= 0 && wb >= 0 && wc >= 0 ? (byte)2 : (byte)1;
					if ( _sure[to] >= sure ) continue;
					(wa, wb, wc) = (MathF.Max( 0, wa ), MathF.Max( 0, wb ), MathF.Max( 0, wc ));
					float sum = wa + wb + wc;
					_sure[to] = sure;
					_shine[to] = MathF.Max( 0, (na * wa + nb * wb + nc * wc) / sum );
					_tint[to] = (ta * wa + tb * wb + tc * wc) / sum;
				}
		}
	}

	static Vector3 TintOf( in WorldVertex vertex ) => new( Real[vertex.R], Real[vertex.G], Real[vertex.B] );

	byte[] Finish( byte[] sheet, MapSun sun )
	{
		var data = new byte[Size * Size * 8];
		var real = sun.Real;
		for ( int y = 0; y < Size; y++ )
		{
			float sy = Math.Clamp( y / 2f - 0.25f, 0, Half - 1 );
			int y0 = (int)sy, y1 = Math.Min( y0 + 1, Half - 1 );
			for ( int x = 0; x < Size; x++ )
			{
				float sx = Math.Clamp( x / 2f - 0.25f, 0, Half - 1 );
				int x0 = (int)sx, x1 = Math.Min( x0 + 1, Half - 1 ), at = y * Size + x;
				float shine = sheet[SunAt + at] / 255f * _shine[at];
				for ( int k = 0; k < 3; k++ )
				{
					int page = k * Page;
					float one = MathX.Lerp( sheet[page + (y0 * Half + x0) * 4], sheet[page + (y0 * Half + x1) * 4], sx - x0 ), two = MathX.Lerp( sheet[page + (y1 * Half + x0) * 4], sheet[page + (y1 * Half + x1) * 4], sx - x0 );
					float light = RealLight.Linear( MathX.Lerp( one, two, sy - y0 ) / 255 * MapLight.Power + sun.Color[k] * shine ) - real[k] * shine;
					RealLight.Put( data, at * 8 + k * 2, MathF.Max( 0, light ) * _tint[at][k] );
				}
				RealLight.Put( data, at * 8 + 6, 1 );
			}
		}
		return data;
	}

	/// <summary>What was painted somewhere, and how much sun is there.</summary>
	public static (Vector3 Light, float Sun) Look( byte[] sheet, float u, float v )
	{
		int wrap( float at, int size ) => Math.Clamp( (int)(at * size), 0, size - 1 );
		int at = (wrap( v, Half ) * Half + wrap( u, Half )) * 4;
		return (new Vector3( sheet[at], sheet[Page + at], sheet[Page * 2 + at] ) / 255, sheet[SunAt + wrap( v, Size ) * Size + wrap( u, Size )] / 255f);
	}
}
