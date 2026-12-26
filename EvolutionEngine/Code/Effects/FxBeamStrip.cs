using System;

namespace EvolutionEngine;

/// <summary>
/// Ribbons of triangles in world space, built anew each frame. The engine's own lines always turn to the camera
/// or keep one direction, while the ribbons of the game have two edges that each go their own way.
/// </summary>
internal sealed class FxBeamStrip : SceneDynamicObject
{
	Vertex _low, _high;
	bool _joined;
	BBox? _bounds;

	public FxBeamStrip( SceneWorld world, Material material ) : base( world )
	{
		Transform = Transform.Zero;
		Material = material;
		// The effect shader takes the vertices of lines as they are, with x of the texture along the line.
		Attributes.Set( "SamplerIndex", 0 );
		Flags.CastShadows = false;
		Flags.IsOpaque = false;
		Flags.IsTranslucent = true;
	}

	/// <summary>Removes everything.</summary>
	public void Begin()
	{
		Clear();
		Init( Graphics.PrimitiveType.Triangles );
		_joined = false;
		_bounds = null;
	}

	/// <summary>Starts another ribbon.</summary>
	public void Break() => _joined = false;

	/// <summary>Continues the ribbon to a next pair of points.</summary>
	/// <param name="lowUv">Where the point is in the texture, with x along the ribbon and y over its width.</param>
	/// <param name="highUv">The same for the other edge.</param>
	/// <param name="color">As it looks on screen.</param>
	/// <param name="along">How far this is over the whole ribbon, from 0 to 1. The shader gets it as its second coordinate.</param>
	public void Add( Vector3 low, Vector3 high, Vector2 lowUv, Vector2 highUv, Color color, float along )
	{
		var tint = color.ToColor32();
		var second = new Vector4( along, 0, 0, 0 );
		var a = new Vertex( low, Vector3.Up, Vector3.Forward, new Vector4( lowUv.x, lowUv.y, 0, 0 ) ) { Color = tint, TexCoord1 = second };
		var b = new Vertex( high, Vector3.Up, Vector3.Forward, new Vector4( highUv.x, highUv.y, 0, 0 ) ) { Color = tint, TexCoord1 = second };
		if ( _joined )
		{
			AddVertex( _low );
			AddVertex( _high );
			AddVertex( a );
			AddVertex( a );
			AddVertex( _high );
			AddVertex( b );
		}
		(_low, _high, _joined) = (a, b, true);
		_bounds = (_bounds ?? new BBox( low, low )).AddPoint( low ).AddPoint( high );
	}

	/// <summary>Has to come after the last point.</summary>
	public void End()
	{
		RenderingEnabled = _bounds is not null;
		if ( _bounds is { } bounds ) Bounds = bounds.Grow( 1 );
	}

	/// <summary>
	/// How much there is at a point of a course from 0 to 1. The game writes it as two such points: it grows up to the
	/// first, and goes from the second on.
	/// </summary>
	public static float Envelope( float at, (float In, float Out) range )
	{
		if ( at < range.In ) return at / range.In;
		return at > range.Out ? (1 - at) / (1 - range.Out) : 1;
	}

	/// <summary>Multiplies the light of a colour, which is not what its numbers for the screen are.</summary>
	public static Color Dim( Color color, float light )
	{
		float scale = MathF.Pow( light.Clamp( 0, 1 ), 1 / 2.2f );
		return new( color.r * scale, color.g * scale, color.b * scale, color.a );
	}
}
