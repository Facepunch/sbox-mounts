using IWEngine.WorldAtWar.Formats;

namespace IWEngine.WorldAtWar;

/// <summary>
/// The sky that players see is a dome around them, with stars or a moon in front of it. This paints what stands still
/// into the six sides of a cube. The game also has a cube, but that is a tiny one, only for reflections.
/// </summary>
static class SkyPainter
{
	const int Size = 1024;
	const int Add = 2;

	/// <summary>How far the picture of a layer moves in a second. Those that stand still are painted.</summary>
	static Vector2 SpeedOf( ModelPiece piece ) => piece.Material?.Settings.GetValueOrDefault( "uvScroll" ) is { } speed ? new( speed.X, speed.Y ) : Vector2.Zero;

	/// <summary>The clouds that move, as something to draw around the eye.</summary>
	public static CloudLayer[] CloudsOf( ModelPiece[] dome, Func<ZoneMaterial, Pixels?> read )
	{
		float far = dome.SelectMany( x => x.Vertices ).Select( x => x.Position.Length ).DefaultIfEmpty( 1 ).Max();
		return dome.Where( x => SpeedOf( x ) != Vector2.Zero ).OrderBy( x => x.Material.SortKey ).Select( x => (Piece: x, Picture: read( x.Material )) ).Where( x => x.Picture is not null )
			.Select( x => new CloudLayer( x.Piece.Indices.Select( i => x.Piece.Vertices[i] ).Select( v => new Vertex
			{
				Position = v.Position * (MapClouds.Distance / far),
				Normal = -v.Position.Normal,
				Tangent = new( 1, 0, 0, 1 ),
				Color = v.Color,
				TexCoord0 = new( v.TexCoord.x, v.TexCoord.y, 0, 0 )
			} ).ToArray(), x.Picture.Value, SpeedOf( x.Piece ), AddsLight( x.Piece ) ) ).ToArray();
	}

	static bool AddsLight( ModelPiece piece ) => (piece.Material.StateBits >> 4 & 15) == Add;

	/// <param name="read">Gives the picture of a material.</param>
	/// <returns>Null when there's nothing to paint.</returns>
	public static Pixels[] Paint( ModelPiece[] dome, Func<ZoneMaterial, Pixels?> read )
	{
		var layers = dome.Where( x => x.Material is not null && SpeedOf( x ) == Vector2.Zero ).OrderBy( x => x.Material.SortKey )
			.Select( x => (Piece: x, Picture: read( x.Material )) ).Where( x => x.Picture is not null )
			.Select( x => new Layer( x.Piece, x.Picture.Value.Width, x.Picture.Value.Height, TextureDecoder.ToRgba( x.Picture.Value ) ) ).ToArray();
		if ( layers.Length == 0 ) return null;
		var sides = new Pixels[6];
		Sandbox.Utility.Parallel.ForEach( Enumerable.Range( 0, 6 ), i => sides[i] = PaintSide( i, layers ) );
		return sides;
	}

	sealed record Layer( ModelPiece Piece, int Width, int Height, byte[] Colors )
	{
		// The first one hides what's behind it, the others are see-through or only add light
		public bool Adds => AddsLight( Piece );

		public Vector4 At( float u, float v )
		{
			u = (u - MathF.Floor( u )) * Width - 0.5f;
			v = (v - MathF.Floor( v )) * Height - 0.5f;
			int x = (int)MathF.Floor( u ), y = (int)MathF.Floor( v );
			float right = u - x, below = v - y;
			return Vector4.Lerp( Vector4.Lerp( Pick( x, y ), Pick( x + 1, y ), right ), Vector4.Lerp( Pick( x, y + 1 ), Pick( x + 1, y + 1 ), right ), below );
		}

		Vector4 Pick( int x, int y )
		{
			int at = ((y + Height) % Height * Width + (x + Width) % Width) * 4;
			return new( Colors[at], Colors[at + 1], Colors[at + 2], Colors[at + 3] );
		}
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

	static Pixels PaintSide( int side, Layer[] layers )
	{
		var (right, down, way) = SideOf( side );
		var image = new float[Size * Size * 3];
		foreach ( var layer in layers )
		{
			var points = layer.Piece.Vertices;
			var seen = points.Select( x => new Vector3( Vector3.Dot( x.Position, right ), Vector3.Dot( x.Position, down ), Vector3.Dot( x.Position, way ) ) ).ToArray();
			for ( int i = 0; i + 2 < layer.Piece.Indices.Length; i += 3 )
			{
				int a = layer.Piece.Indices[i], b = layer.Piece.Indices[i + 1], c = layer.Piece.Indices[i + 2];
				Fill( image, layer, seen[a], seen[b], seen[c], points[a], points[b], points[c] );
			}
		}
		var data = new byte[Size * Size * 4];
		for ( int i = 0; i < Size * Size; i++ )
		{
			for ( int k = 0; k < 3; k++ ) data[i * 4 + k] = (byte)Math.Clamp( image[i * 3 + k] + 0.5f, 0, 255 );
			data[i * 4 + 3] = 255;
		}
		return new( PixelFormat.Rgba8, Size, Size, data );
	}

	/// <summary>
	/// Paint one triangle. How much each corner counts for the point in a direction comes from planes through the
	/// eye, so triangles that are partly behind it need no cutting.
	/// </summary>
	static void Fill( float[] image, Layer layer, Vector3 a, Vector3 b, Vector3 c, ModelVertex first, ModelVertex second, ModelVertex third )
	{
		if ( a.z <= 0 && b.z <= 0 && c.z <= 0 ) return;
		var (ofA, ofB, ofC) = (Vector3.Cross( b, c ), Vector3.Cross( c, a ), Vector3.Cross( a, b ));
		float whole = Vector3.Dot( a, ofA );
		if ( MathF.Abs( whole ) < 0.001f ) return;
		(ofA, ofB, ofC) = (ofA / whole, ofB / whole, ofC / whole);

		var (left, top, right, bottom) = (0, 0, Size - 1, Size - 1);
		if ( a.z > 0.01f && b.z > 0.01f && c.z > 0.01f )
		{
			int place( float value ) => (int)Math.Clamp( (value + 1) / 2 * Size, -1, Size );
			var (ax, bx, cx, ay, by, cy) = (place( a.x / a.z ), place( b.x / b.z ), place( c.x / c.z ), place( a.y / a.z ), place( b.y / b.z ), place( c.y / c.z ));
			(left, right) = (Math.Max( 0, Math.Min( ax, Math.Min( bx, cx ) ) - 1 ), Math.Min( Size - 1, Math.Max( ax, Math.Max( bx, cx ) ) + 1 ));
			(top, bottom) = (Math.Max( 0, Math.Min( ay, Math.Min( by, cy ) ) - 1 ), Math.Min( Size - 1, Math.Max( ay, Math.Max( by, cy ) ) + 1 ));
		}
		for ( int y = top; y <= bottom; y++ )
			for ( int x = left; x <= right; x++ )
			{
				var way = new Vector3( (x + 0.5f) / Size * 2 - 1, (y + 0.5f) / Size * 2 - 1, 1 );
				float one = Vector3.Dot( way, ofA ), two = Vector3.Dot( way, ofB ), three = Vector3.Dot( way, ofC ), sum = one + two + three;
				if ( one < 0 || two < 0 || three < 0 || sum <= 0 ) continue;
				(one, two, three) = (one / sum, two / sum, three / sum);
				var color = layer.At( first.TexCoord.x * one + second.TexCoord.x * two + third.TexCoord.x * three, first.TexCoord.y * one + second.TexCoord.y * two + third.TexCoord.y * three );
				float shown( byte p, byte q, byte r ) => (p * one + q * two + r * three) / 255;
				float cover = color.w / 255 * shown( first.Color.a, second.Color.a, third.Color.a );
				var light = new Vector3( color.x * shown( first.Color.r, second.Color.r, third.Color.r ), color.y * shown( first.Color.g, second.Color.g, third.Color.g ), color.z * shown( first.Color.b, second.Color.b, third.Color.b ) );
				int at = (y * Size + x) * 3;
				float left0 = layer.Adds ? 1 : layer.Piece.Material.SortKey <= Behind ? 0 : 1 - cover, much = layer.Adds ? cover : 1 - left0;
				image[at] = image[at] * left0 + light.x * much;
				image[at + 1] = image[at + 1] * left0 + light.y * much;
				image[at + 2] = image[at + 2] * left0 + light.z * much;
			}
	}

	/// <summary>The game's order for the dome itself. What's in front of it comes later.</summary>
	const int Behind = 5;
}
