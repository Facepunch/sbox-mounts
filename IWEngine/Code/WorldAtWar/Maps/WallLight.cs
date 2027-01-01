using IWEngine.WorldAtWar.Formats;

namespace IWEngine.WorldAtWar;

/// <summary>
/// One of the pictures of the light on a map's walls. The makers painted most of it, and the game adds one lamp to each
/// surface while it runs. The engine can't do that, so the lamps are painted on here.
/// </summary>
sealed class WallLight
{
	/// <summary>Lamps also paint this far around their triangles, as edges are mixed with what's next to them.</summary>
	const float Edge = 1.5f;

	public int Width { get; private init; }
	public int Height { get; private init; }

	/// <summary>Plain light above light from one side, with half as many dots. Which side is in the alpha of both.</summary>
	byte[] _painted;
	/// <summary>How much of its lamp reaches each place.</summary>
	byte[] _reach;
	/// <summary>Which lamp that is, and how much of it there is in the end.</summary>
	byte[] _lamp, _sure;
	float[] _shine;

	/// <returns>Null when it isn't there.</returns>
	public static WallLight Read( ZoneImage painted, ZoneImage reach )
	{
		if ( painted?.Embedded is null || ZonePicture.Read( painted ) is not { Format: PixelFormat.Rgba8 } light ) return null;
		int width = light.Width * 2, height = light.Height;
		var shade = reach?.Embedded is null ? null : ZonePicture.Read( reach );
		return new()
		{
			Width = width,
			Height = height,
			_painted = light.Data,
			_lamp = new byte[width * height],
			_sure = new byte[width * height],
			_shine = new float[width * height],
			_reach = shade is { Format: PixelFormat.Luminance } one && one.Width == width && one.Height == height ? one.Data : null
		};
	}

	/// <summary>Work out what a lamp does to a piece of the level. Not for several threads at once.</summary>
	public void Add( ModelPiece piece, Transform at, int lamp, MapLamps lamps )
	{
		if ( _reach is null || lamp == 0 ) return;
		var size = new Vector2( Width, Height );
		for ( int i = 0; i + 2 < piece.Indices.Length; i += 3 )
		{
			int ia = piece.Indices[i], ib = piece.Indices[i + 1], ic = piece.Indices[i + 2];
			Vector2 a = piece.Sheet[ia] * size, b = piece.Sheet[ib] * size, c = piece.Sheet[ic] * size;
			float area = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
			if ( MathF.Abs( area ) < 0.0001f ) continue;
			// How far a dot may be outside, as a share of the triangle's height over that side
			float slackA = Edge * (c - b).Length / MathF.Abs( area ), slackB = Edge * (a - c).Length / MathF.Abs( area ), slackC = Edge * (b - a).Length / MathF.Abs( area );
			int left = Math.Max( 0, (int)(MathF.Min( a.x, MathF.Min( b.x, c.x ) ) - Edge) ), right = Math.Min( Width - 1, (int)(MathF.Max( a.x, MathF.Max( b.x, c.x ) ) + Edge) );
			int top = Math.Max( 0, (int)(MathF.Min( a.y, MathF.Min( b.y, c.y ) ) - Edge) ), bottom = Math.Min( Height - 1, (int)(MathF.Max( a.y, MathF.Max( b.y, c.y ) ) + Edge) );
			for ( int y = top; y <= bottom; y++ )
				for ( int x = left; x <= right; x++ )
				{
					float px = x + 0.5f, py = y + 0.5f;
					float wb = ((px - a.x) * (c.y - a.y) - (py - a.y) * (c.x - a.x)) / area, wc = ((b.x - a.x) * (py - a.y) - (b.y - a.y) * (px - a.x)) / area, wa = 1 - wb - wc;
					if ( wa < -slackA || wb < -slackB || wc < -slackC ) continue;
					int to = y * Width + x;
					byte sure = wa >= 0 && wb >= 0 && wc >= 0 ? (byte)2 : (byte)1;
					if ( _sure[to] >= sure ) continue;
					(wa, wb, wc) = (MathF.Max( 0, wa ), MathF.Max( 0, wb ), MathF.Max( 0, wc ));
					float sum = wa + wb + wc;
					var place = at.PointToWorld( (piece.Vertices[ia].Position * wa + piece.Vertices[ib].Position * wb + piece.Vertices[ic].Position * wc) / sum );
					var facing = at.NormalToWorld( (piece.Vertices[ia].Normal * wa + piece.Vertices[ib].Normal * wb + piece.Vertices[ic].Normal * wc).Normal );
					(_sure[to], _lamp[to], _shine[to]) = (sure, (byte)lamp, _reach[to] == 0 ? 0 : _reach[to] / 255f * lamps.Shine( lamp, place, facing ));
				}
		}
	}

	/// <summary>All of it together, the way the engine wants it.</summary>
	public byte[] Finish( MapLamps lamps, bool powered )
	{
		var data = new byte[Width * Height * 8];
		int width = Width / 2, height = Height / 2, half = width * height * 4;
		Sandbox.Utility.Parallel.For( 0, Height, y =>
		{
			float sy = Math.Clamp( y / 2f - 0.25f, 0, height - 1 );
			int y0 = (int)sy, y1 = Math.Min( y0 + 1, height - 1 );
			for ( int x = 0; x < Width; x++ )
			{
				float sx = Math.Clamp( x / 2f - 0.25f, 0, width - 1 );
				int x0 = (int)sx, x1 = Math.Min( x0 + 1, width - 1 );
				float read( int from )
				{
					float one = MathX.Lerp( _painted[from + (y0 * width + x0) * 4], _painted[from + (y0 * width + x1) * 4], sx - x0 ), two = MathX.Lerp( _painted[from + (y1 * width + x0) * 4], _painted[from + (y1 * width + x1) * 4], sx - x0 );
					return MathX.Lerp( one, two, sy - y0 ) / 255;
				}
				// What the game's shader works out for a flat wall: the plain light, and the share of the light from one side that reaches it
				float u = read( 3 ) * 4.08f - 2.08f, v = read( half + 3 ) * 4.06451607f - 2.06451607f;
				float share = MathF.Min( 1, 0.4f + 0.6f * MathF.Pow( 2, -(u * u + v * v) ) );
				int at = y * Width + x;
				var own = lamps.ColorOf( _lamp[at], powered );
				for ( int k = 0; k < 3; k++ )
				{
					float light = RealLight.Linear( read( k ) + read( half + k ) * share + own[k] * _shine[at] );
					// The engine has a sun of its own, so that people cast shadows. Only what it falls short of goes here
					if ( lamps.IsSun( _lamp[at] ) ) light = MathF.Max( 0, light - RealLight.Linear( own[k] ) * _shine[at] );
					RealLight.Put( data, at * 8 + k * 2, light );
				}
				RealLight.Put( data, at * 8 + 6, 1 );
			}
		} );
		return data;
	}
}
