using System;

namespace Source1.Portals;

public sealed partial class PortalSurface
{
	// In a grazing view the eye can cross the coloured band while only half
	// the screen looks through the portal. Narrow the band in the plane of
	// the opening, keeping its silhouette and the linked view fixed.
	const float ViewRadius = 1 / 1.075f;
	const float ClearRadius = 0.7f;
	float _clearRadius;
	static Model _rim;

	void FitRim( Vector3 eye, float extent, float nearReach )
	{
		if ( extent <= ViewRadius * ClearRadius ) return;
		var offset = new Vector2( eye.y / Size.HalfWidth, eye.z / Size.HalfHeight ).Length;
		var clearance = ViewRadius - offset;
		var covered = clearance > 0 ? (ViewRadius - extent) / clearance : 0;

		// A close pass can fill the screen with the band before the eye
		// crosses. Narrow it over its physical width, reaching the edge by
		// the near plane. Include the approach from outside the oval.
		var width = Size.HalfWidth * ViewRadius * (1 - ClearRadius);
		var distance = MathF.Max( eye.x, -clearance * Size.HalfWidth );
		var reach = MathF.Min( width * 0.5f, nearReach );
		var t = ((width - distance) / (width - reach)).Clamp( 0, 1 );
		var grazing = t * t * (3 - 2 * t);
		_clearRadius = ClearRadius + (1 - ClearRadius) * MathF.Max( covered, grazing ).Clamp( 0, 1 );
	}

	// The renderer snapshots the mesh on first use. Animate its inner
	// ring with a morph so the cap and the surface use the same radius.
	// The two outer rings keep the opening and glow at their authored UVs.
	static Model Rim()
	{
		if ( _rim is { IsValid: true } ) return _rim;
		const int Segments = 64;
		var mesh = new Mesh( _material );
		var deltas = new MorphDelta[Segments];
		var vertices = new Vertex[1 + Segments * 3];
		var indices = new int[Segments * 15];
		var count = 0;
		vertices[0] = Point( Vector2.Zero, Vector2.Zero );
		for ( int i = 0; i < Segments; i++ )
		{
			var angle = i * MathF.Tau / Segments;
			var dir = new Vector2( MathF.Cos( angle ), MathF.Sin( angle ) );
			var edge = dir * ViewRadius;
			var corner = dir / MathF.Max( MathF.Abs( dir.x ), MathF.Abs( dir.y ) );
			vertices[1 + i] = Point( edge * ClearRadius, edge * ClearRadius );
			var outer = Point( edge, edge );
			vertices[1 + i + Segments] = outer;
			deltas[i] = new MorphDelta( 1 + i, outer.Position - vertices[1 + i].Position, Vector3.Zero );
			vertices[1 + i + 2 * Segments] = Point( corner, corner );

			var a = 1 + i;
			var b = 1 + (i + 1) % Segments;
			Triangle( 0, a, b );
			for ( int ring = 0; ring < 2; ring++ )
			{
				Triangle( a, a + Segments, b + Segments );
				Triangle( a, b + Segments, b );
				a += Segments;
				b += Segments;
			}
		}
		mesh.CreateVertexBuffer( vertices.Length, vertices );
		mesh.CreateIndexBuffer( indices.Length, indices );
		var bounds = Quad().Bounds;
		mesh.Bounds = bounds;
		mesh.AddMorph( "clear", deltas );
		return _rim = Model.Builder.AddMesh( mesh ).WithViewBounds( bounds ).Create();

		void Triangle( int a, int b, int c )
		{
			indices[count++] = a;
			indices[count++] = b;
			indices[count++] = c;
		}

		static Vertex Point( Vector2 p, Vector2 uv ) => new(
			new Vector3( SurfaceOffset, -p.x * HalfWidth, -p.y * HalfHeight ),
			Vector3.Forward, Vector3.Right, uv * 0.5f + 0.5f );
	}
}
