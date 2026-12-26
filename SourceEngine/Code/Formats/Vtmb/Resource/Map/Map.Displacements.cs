using System;

namespace Source1.Vtmb;

partial class MapLoader
{
	/// <summary>
	/// A displacement grid over its base quad. Lightmap coordinates span the face's luxel block corner to corner,
	/// and the per-vertex alpha (0-255) drives the <c>WorldVertexTransition</c> blend.
	/// </summary>
	private void BuildDisplacement( BspFile bsp, BspFace face, FaceSurface surface, FaceProjection projection, Vector3 tangent, MeshGroup group )
	{
		var disp = bsp.DispInfos[face.DispInfo];
		int size = (1 << disp.Power) + 1;
		Span<Vector3> corners = stackalloc Vector3[4];
		BspGeometry.GetDisplacementCorners( bsp, face, corners );
		int vertBase = group.Vertices.Count;
		for ( int y = 0; y < size; y++ )
		{
			float ty = y / (float)(size - 1);
			for ( int x = 0; x < size; x++ )
			{
				float tx = x / (float)(size - 1);
				var basePosition = BspGeometry.DisplacementBasePosition( corners, tx, ty );
				var uv = projection.TextureUV( basePosition );
				var vertex = bsp.DispVerts[disp.DispVertStart + x + y * size];
				var lightmap = Vector2.Zero;
				if ( surface.HasLightmap )
					lightmap = new Vector2( (tx * (surface.Width - 1) + 0.5f + surface.OffsetX) * surface.InverseAtlasSize.x,
						(ty * (surface.Height - 1) + 0.5f + surface.OffsetY) * surface.InverseAtlasSize.y );
				group.Vertices.Add( new WorldVertex( basePosition + vertex.Vector * vertex.Dist, Vector3.Up, tangent, uv, lightmap,
					Math.Clamp( vertex.Alpha / 255.0f, 0, 1 ) ) );
			}
		}

		var faceNormal = bsp.Planes[face.PlaneNum].Normal;
		for ( int y = 0; y < size; y++ )
		{
			for ( int x = 0; x < size; x++ )
			{
				// Average the normals of the quads around the vertex.
				var center = Position( x, y );
				var accumulated = Vector3.Zero;
				if ( x < size - 1 && y < size - 1 )
					accumulated += Vector3.Cross( Position( x + 1, y ) - center, Position( x, y + 1 ) - center ).Normal;
				if ( x > 0 && y < size - 1 )
					accumulated += Vector3.Cross( Position( x, y + 1 ) - center, Position( x - 1, y ) - center ).Normal;
				if ( x > 0 && y > 0 )
					accumulated += Vector3.Cross( Position( x - 1, y ) - center, Position( x, y - 1 ) - center ).Normal;
				if ( x < size - 1 && y > 0 )
					accumulated += Vector3.Cross( Position( x, y - 1 ) - center, Position( x + 1, y ) - center ).Normal;
				var normal = accumulated.Normal;
				if ( normal.LengthSquared < 0.001f )
					normal = faceNormal;
				else if ( Vector3.Dot( normal, faceNormal ) < 0 )
					normal = -normal;
				var t = (tangent - normal * Vector3.Dot( normal, tangent )).Normal;
				if ( t.LengthSquared < 0.001f )
					t = tangent;
				int index = vertBase + x + y * size;
				var v = group.Vertices[index];
				v.Normal = normal;
				v.Tangent = new Vector4( t.x, t.y, t.z, -1.0f );
				group.Vertices[index] = v;
			}
		}

		BspGeometry.AddDisplacementIndices( group.Indices, vertBase, size, BspGeometry.DisplacementTriangleTags( bsp, disp ) );

		Vector3 Position( int x, int y ) => group.Vertices[vertBase + x + y * size].Position;
	}
}
