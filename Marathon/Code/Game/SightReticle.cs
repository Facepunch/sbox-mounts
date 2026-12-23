using Marathon.Formats;

namespace Marathon.Game;

/// <summary>
/// The reticle a sight shows while aiming. It is part of the sight's own model, drawn in render
/// stage 18 as a flat shape in metres: X to the right, Y up, zero on the line of sight. Its
/// vertex shader holds it at a fixed distance straight in front of the eye.
///
/// Red dots, the Stryder's chevron and the Ares cross are plain triangles coloured from a shared
/// atlas. The scopes' is a single quad whose pixel shader draws two rings.
/// </summary>
internal sealed class SightReticle
{
	/// <summary>
	/// Metres from the eye. The game feeds this in at runtime, so it isn't in the files. This
	/// value is the mount's: it puts the scopes' outer ring just inside the screen's height.
	/// </summary>
	const float Distance = 0.1f;

	/// <summary>The scope quad's half size in metres, and the ring radii in units of the quad (from its material).</summary>
	const float ScopeQuad = 0.05f, RingRadius = 0.5f, RingThickness = 0.0005f;

	static readonly uint[] ScopeMaterials = [0x80AB6620, 0x80AB6B6C];

	readonly List<(Vector2 A, Vector2 B, Vector2 C, Color Color)> shapes = new();
	bool scope;

	static readonly Dictionary<uint, SightReticle> cache = new();

	/// <summary>The reticle of a sight model, or null if it has none (iron sights).</summary>
	internal static SightReticle Get( uint sight )
	{
		if ( sight == 0 ) return null;
		if ( cache.TryGetValue( sight, out var r ) ) return r;
		if ( MarathonMount.Current is not { } mount ) return null;
		r = new SightReticle();
		try { r.Read( mount, sight ); }
		catch ( Exception e ) { Log.Warning( $"Marathon: reticle of {sight:x8}: {e.Message}" ); }
		return cache[sight] = r.scope || r.shapes.Count > 0 ? r : null;
	}

	void Read( MarathonMount mount, uint sight )
	{
		var model = GearModel.Read( mount.ReadTag( sight ) );
		foreach ( var mesh in model.Meshes )
		{
			var vb = mount.ReadTagData( mesh.VertexBuffers[0] );
			var ib = mount.ReadTagData( mesh.IndexBuffer );
			var uvs = mesh.VertexBuffers[1] != 0xFFFFFFFF ? mount.ReadTagData( mesh.VertexBuffers[1] ) : null;
			if ( vb is null || ib is null ) continue;
			bool wide = BufferHeader.Is32Bit( mount.ReadTag( mesh.IndexBuffer ) );
			foreach ( var part in mesh.Parts )
			{
				if ( part.Stage != 18 || (part.LodMask & 1) == 0 ) continue;
				if ( ScopeMaterials.Contains( part.Material ) ) { scope = true; continue; }
				// The M77's display is lit in this stage too; a reticle is centred on the line of sight.
				var atlas = mount.LoadTexture( GearModelLoader.MaterialTexture( mount, part.Material, 0 ) );
				var pixels = atlas?.GetBitmap( 0 );
				if ( pixels is null ) continue;
				var index = GearModelLoader.Triangles( ib, wide, part );
				for ( int i = 0; i + 2 < index.Count; i += 3 )
				{
					var a = GearModelLoader.ReadVertex( model, vb, uvs, index[i] );
					var b = GearModelLoader.ReadVertex( model, vb, uvs, index[i + 1] );
					var c = GearModelLoader.ReadVertex( model, vb, uvs, index[i + 2] );
					if ( MathF.Abs( a.Position.x ) > 1f || MathF.Abs( a.Position.y ) > 1f ) continue;
					var uv = (a.TexCoord + b.TexCoord + c.TexCoord) / 3f;
					var color = pixels.GetPixel( (int)((uv.x - MathF.Floor( uv.x )) * (pixels.Width - 1)), (int)((uv.y - MathF.Floor( uv.y )) * (pixels.Height - 1)) );
					static Vector2 P( GearVertex v ) => new( v.Position.x / 39.37f, v.Position.y / 39.37f );
					// Shapes are stored front to back.
					shapes.Insert( 0, (P( a ), P( b ), P( c ), color.WithAlpha( 1 )) );
				}
			}
		}
	}

	/// <param name="tanHalfFov">Tangent of half the view's vertical field of view, unzoomed.</param>
	/// <param name="spread">Radius of the weapon's spread on screen, in pixels.</param>
	/// <param name="onTarget">The scope's rings turn red.</param>
	internal void Draw( Painter painter, Vector2 center, float tanHalfFov, float spread, bool onTarget )
	{
		float scale = Screen.Height * 0.5f / tanHalfFov / Distance;
		Vector2 At( Vector2 p ) => center + new Vector2( p.x, -p.y ) * scale;
		foreach ( var (a, b, c, color) in shapes )
		{
			painter.Fill = color;
			painter.Triangle( At( a ), At( b ), At( c ) );
		}
		if ( !scope ) return;

		float quad = 2f * ScopeQuad * scale;
		// The shader's grey (0.43) and red are drawn at three times their brightness.
		var tint = onTarget ? new Color( 1, 0, 0 ) : Color.White;
		Ring( painter, center, quad * RingRadius, MathF.Max( quad * RingThickness, 1f ), tint.WithAlpha( onTarget ? 1f : 0.3f ) );
		// The game moves the inner ring at runtime; here it shows the spread.
		Ring( painter, center, Math.Clamp( spread, 0.02f * quad, 0.45f * quad ), MathF.Max( quad * 0.0003f, 1f ), tint.WithAlpha( onTarget ? 1f : 0.3f ) );
		painter.Fill = new Color( 0.949f, 0.949f, 0.949f );
		float d = MathF.Max( Screen.Height / 1080f, 1f ) * 1.5f;
		painter.Quad( center + new Vector2( 0, -d ), center + new Vector2( d, 0 ), center + new Vector2( 0, d ), center + new Vector2( -d, 0 ) );
	}

	static void Ring( Painter painter, Vector2 center, float radius, float width, Color color )
	{
		painter.Fill = color;
		painter.Ring( center, radius - width * 0.5f, radius + width * 0.5f );
	}
}
