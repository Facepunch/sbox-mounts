namespace Marathon.Game;

/// <summary>
/// Quads of light drawn with marathon_gel.shader: rounds in flight, beams and bursts. Whoever owns one fills
/// it afresh every frame.
/// </summary>
internal sealed class GlowDrawing : SceneCustomObject
{
	public const float Metre = 39.37f;

	/// <summary>The Disinjector's own textures: the grenade's trail, the beam's core, its strands, what bends them, and the splash.</summary>
	public const uint Trail = 0x80AAF23F, Core = 0x80AAEADA, Strand = 0x80A5D0A0, CoreWarp = 0x80AAF269, StrandWarp = 0x80A69A28, Cells = 0x80A5CE9C, Noise = 0x80A5CFDC;

	static Material material;
	List<(Vertex[] Vertices, Style Look)> shown = [], next = [];
	BBox bounds;
	Vector3 eye;

	public GlowDrawing( SceneWorld world ) : base( world )
	{
		material ??= Material.FromShader( "shaders/marathon_gel.shader" );
		RenderLayer = SceneRenderLayer.Default;
		Flags.IsOpaque = false;
		Flags.IsTranslucent = true;
		Flags.CastShadows = false;
	}

	public void Begin( Vector3 at, Vector3 camera )
	{
		next = [];
		bounds = BBox.FromPositionAndSize( at, 8 );
		eye = camera;
	}

	public void End()
	{
		Transform = new Transform( bounds.Center );
		Bounds = bounds;
		shown = next;
	}

	readonly record struct Style( int Kind, Vector3 Tint, float Fade, Texture Shape, Texture Warp, Vector4 Scroll, float Bend, bool Fading );

	static Style Look( int kind, Vector3 tint, float fade, uint shape = 0, uint warp = 0, Vector4 scroll = default, float bend = 0, bool fading = false ) => new( kind, tint, fade,
		(shape != 0 ? MarathonMount.Current?.LoadTexture( shape ) : null) ?? Texture.White,
		(warp != 0 ? MarathonMount.Current?.LoadTexture( warp ) : null) ?? Texture.White, scroll, bend, fading );

	static Vertex At( Vector3 p, float u, float v ) => new() { Position = p, TexCoord0 = new Vector4( u, v, 0, 0 ), Color = Color32.White };
	static Vector3 Rgb( Color c, float bright ) => new Vector3( c.r, c.g, c.b ) * bright;

	void Facing( Vector3 at, float size, float turn, Style look, Vector4? part = null )
	{
		var view = (eye - at).Normal;
		var right = Rotation.LookAt( view ).Right;
		var up = right.Cross( view ).Normal;
		var (sin, cos) = MathF.SinCos( turn );
		var (x, y) = ((right * cos + up * sin) * size * 0.5f, (up * cos - right * sin) * size * 0.5f);
		// Pictures have their top at v 0. A part of one keeps its proportions.
		var p = part ?? new Vector4( 0, 0, 1, 1 );
		if ( part is not null ) (x, y) = (-x, y * (p.w - p.y) / (p.z - p.x)); // so that writing reads the right way round
		var (a, b, c, d) = (At( at - x - y, p.x, p.w ), At( at + x - y, p.z, p.w ), At( at + x + y, p.z, p.y ), At( at - x + y, p.x, p.y ));
		next.Add( ([a, b, c, a, c, d], look) );
		bounds = bounds.AddPoint( at + new Vector3( size ) ).AddPoint( at - new Vector3( size ) );
	}

	/// <summary>A round glow; sizes are in inches.</summary>
	public void Glow( Vector3 at, float size, Color color, float bright, float time ) =>
		Facing( at, size, 0, Look( 0, Rgb( color, bright ), 1, warp: Noise, scroll: new Vector4( 0, 0, 0.7f, time ), bend: 0.3f ) );

	/// <summary>The colours of a spark, from burnt out to hottest.</summary>
	const uint Heat = 0x80AAF268, Dot = 0x80A5CF30;

	/// <summary>One of the game's effect pictures in light, eaten away as <paramref name="left"/> goes from 1 to 0.</summary>
	/// <param name="ramp">Coloured by heat instead of by the tint alone.</param>
	/// <param name="part">Which part of the picture: left, top, right, bottom.</param>
	public void Burst( Vector3 at, float size, float turn, uint shape, Color color, float bright, float left, bool ramp = false, Vector4? part = null ) =>
		Facing( at, size, turn, Look( 4, Rgb( color, bright ), left, shape, Heat, bend: ramp ? 1 : 0 ), part );

	/// <summary>Many small round lights, drawn at once.</summary>
	public void Specks( IReadOnlyList<(Vector3 At, float Size)> all, Color color )
	{
		if ( all.Count == 0 ) return;
		var vertices = new Vertex[all.Count * 6];
		for ( int i = 0; i < all.Count; i++ )
		{
			var (at, size) = all[i];
			var x = (eye - at).Cross( Vector3.Up ).Normal * size;
			var y = x.Cross( (eye - at).Normal );
			var (a, b, c, d) = (At( at - x - y, 0, 0 ), At( at + x - y, 1, 0 ), At( at + x + y, 1, 1 ), At( at - x + y, 0, 1 ));
			int o = i * 6;
			(vertices[o], vertices[o + 1], vertices[o + 2], vertices[o + 3], vertices[o + 4], vertices[o + 5]) = (a, b, c, a, c, d);
			bounds = bounds.AddPoint( at );
		}
		next.Add( (vertices, Look( 4, Rgb( color, 1 ), 1, Dot )) );
	}

	/// <summary>The same, as something wet that hides what is behind it.</summary>
	public void Blot( Vector3 at, float size, float turn, uint shape, Color color, float left ) =>
		Facing( at, size, turn, Look( 5, Rgb( color, 1 ), left, shape ) );

	/// <summary>A blob of gel that is eaten away as <paramref name="left"/> goes from 1 to 0.</summary>
	public void Splash( Vector3 at, float size, float turn, Color color, float bright, float left ) =>
		Facing( at, size, turn, Look( 2, Rgb( color, bright ), left, Cells, scroll: new Vector4( 0.8f, turn, turn * 0.37f, 0 ) ) );

	/// <summary>A ribbon through points, turned to the camera, from its tail (u 0) to its head (u 1).</summary>
	void Ribbon( IReadOnlyList<Vector3> points, float width, Style look )
	{
		if ( points.Count < 2 ) return;
		var vertices = new Vertex[(points.Count - 1) * 6];
		(Vector3 A, Vector3 B) Edge( int i )
		{
			var along = points[Math.Min( i + 1, points.Count - 1 )] - points[Math.Max( i - 1, 0 )];
			var across = along.Cross( eye - points[i] ).Normal * width * 0.5f;
			bounds = bounds.AddPoint( points[i] + across ).AddPoint( points[i] - across );
			return (points[i] - across, points[i] + across);
		}
		var last = Edge( 0 );
		for ( int i = 1; i < points.Count; i++ )
		{
			var edge = Edge( i );
			float u = (i - 1f) / (points.Count - 1), w = (float)i / (points.Count - 1);
			var (a, b, c, d) = (At( last.A, u, 0 ), At( edge.A, w, 0 ), At( edge.B, w, 1 ), At( last.B, u, 1 ));
			int o = (i - 1) * 6;
			(vertices[o], vertices[o + 1], vertices[o + 2], vertices[o + 3], vertices[o + 4], vertices[o + 5]) = (a, b, c, a, c, d);
			last = edge;
		}
		next.Add( (vertices, look) );
	}

	public void Streak( Vector3 tail, Vector3 head, float width, Color color, float bright ) => Ribbon( [tail, head], width, Look( 3, Rgb( color, bright ), 1 ) );

	public void Tail( IReadOnlyList<Vector3> points, float width, Color color, float bright, float time ) =>
		Ribbon( points, width, Look( 1, Rgb( color, bright ), 1, Trail, CoreWarp, new Vector4( 1, -time * 2, 1, -time ), 0.1f, true ) );

	/// <summary>A core with two strands winding round it, as the game's beam has. How fast they run is the mount's choice.</summary>
	public void Beam( Vector3 from, Vector3 to, float time )
	{
		float metres = from.Distance( to ) / Metre;
		int pieces = Math.Clamp( (int)(metres * 2), 6, 48 );
		var tint = new Color( 1.913f, 6, 0.605f );
		var line = Enumerable.Range( 0, pieces + 1 ).Select( i => Vector3.Lerp( from, to, (float)i / pieces ) ).ToArray();
		Ribbon( line, 0.15f * Metre, Look( 1, Rgb( tint, 1 ), 1, Core, CoreWarp, new Vector4( metres / 6, -time * 5, metres / 4, -time * 3 ), 0.25f ) );
		foreach ( float side in new[] { 0f, 0.5f } )
			Ribbon( line, 0.3f * Metre, Look( 1, Rgb( tint, 0.35f ), 1, Strand, StrandWarp, new Vector4( metres / 3, side - time * 3.5f, metres / 5, side - time * 2 ), 0.3f ) );
		Glow( from, 0.25f * Metre, tint, 0.4f, time );
		Glow( to, 0.6f * Metre, tint, 0.6f, time );
	}

	public override void RenderSceneObject()
	{
		if ( material is null ) return;
		foreach ( var (vertices, look) in shown )
		{
			var set = new RenderAttributes();
			set.Set( "GelMode", new Vector4( look.Kind, look.Bend, look.Fading ? 1 : 0, 0 ) );
			set.Set( "GelTint", new Vector4( look.Tint.x, look.Tint.y, look.Tint.z, look.Fade ) );
			set.Set( "GelScroll", look.Scroll );
			set.Set( "GelShape", look.Shape );
			set.Set( "GelWarp", look.Warp );
			Graphics.Draw( vertices.AsSpan(), vertices.Length, material, set, Graphics.PrimitiveType.Triangles );
		}
	}
}
