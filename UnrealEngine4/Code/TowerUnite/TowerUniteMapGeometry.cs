using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnrealEngine4.Formats;

namespace UnrealEngine4;

/// <summary>
/// Collects static map geometry into per-material GPU-driven aggregate batches.
/// Each placement is a fragment with its own transform; unique mesh vertex data is stored once per aggregate.
/// </summary>
internal sealed class TowerUniteMapGeometry
{
	[StructLayout( LayoutKind.Sequential )]
	internal struct MapVertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 Uv;
	}

	internal sealed class Part
	{
		public required Material Material;
		public required MapVertex[] Vertices;
		public required int[] Indices;
		public required BBox Bounds;
		public required bool Shadows;
		public bool Solo;
	}

	readonly Dictionary<(Material Material, bool Shadows), List<(Part Part, Transform Transform)>> _batches = [];
	readonly List<Model> _models = [];

	internal void Add( Part part, Transform transform )
	{
		var size = part.Bounds.Size;
		if ( size.x > 200000f || size.y > 200000f || size.z > 200000f ) return;
		var key = (part.Material, part.Shadows);
		if ( !_batches.TryGetValue( key, out var list ) ) _batches[key] = list = [];
		list.Add( (part, transform) );
	}

	static bool IsMirrored( in Transform transform ) =>
		transform.Scale.x * transform.Scale.y * transform.Scale.z < 0;

	internal static Part CreatePart( Material material, MapVertex[] vertices, int[] indices, bool shadows = true, bool solo = false )
	{
		var min = new Vector3( float.MaxValue, float.MaxValue, float.MaxValue );
		var max = new Vector3( float.MinValue, float.MinValue, float.MinValue );
		foreach ( var vertex in vertices )
		{
			var p = vertex.Position;
			min = new Vector3( MathF.Min( min.x, p.x ), MathF.Min( min.y, p.y ), MathF.Min( min.z, p.z ) );
			max = new Vector3( MathF.Max( max.x, p.x ), MathF.Max( max.y, p.y ), MathF.Max( max.z, p.z ) );
		}
		if ( vertices.Length == 0 ) min = max = Vector3.Zero;
		ComputeTangents( vertices, indices );
		var translucent = false;
		try { translucent = material.GetFeature( "UseTranslucent" ) != 0; } catch { }
		var size = max - min;
		var largeTranslucent = translucent && MathF.Max( size.x, MathF.Max( size.y, size.z ) ) > 100f;
		return new Part
		{
			Material = material,
			Vertices = vertices,
			Indices = indices,
			Bounds = new BBox { Mins = min, Maxs = max },
			Shadows = shadows,
			Solo = ( solo || largeTranslucent ) && vertices.Length > 1024
		};
	}

	internal static Part? CreatePart( UeMeshGeometry geometry, int sectionIndex, Material material, bool shadows = true )
	{
		if ( sectionIndex < 0 || sectionIndex >= geometry.Sections.Count ) return null;
		var section = geometry.Sections[sectionIndex];
		if ( section.NumTriangles <= 0 ) return null;
		var first = section.FirstIndex;
		var count = section.NumTriangles * 3;
		if ( first < 0 || first + count > geometry.Indices.Length ) count = Math.Max( 0, Math.Min( count, geometry.Indices.Length - first ) );
		count -= count % 3;
		if ( count <= 0 ) return null;

		var remap = new Dictionary<int, int>();
		var verts = new List<MapVertex>();
		var indices = new int[count];
		for ( var i = 0; i < count; i++ )
		{
			var original = (int)geometry.Indices[first + i];
			if ( (uint)original >= (uint)geometry.Positions.Length ) continue;
			if ( !remap.TryGetValue( original, out var local ) )
			{
				local = verts.Count;
				remap[original] = local;
				var p = Ue4Convert.Point( geometry.Positions[original] );
				var n = Ue4Convert.Vector( geometry.Normals.Length > original ? geometry.Normals[original] : new UeVector3( 0, 0, 1 ) );
				var uv = geometry.Uvs.Length > original ? Ue4Convert.Uv( geometry.Uvs[original] ) : default;
				verts.Add( new MapVertex { Position = p, Normal = n, Uv = uv } );
			}
			indices[i] = local;
		}
		if ( verts.Count == 0 || indices.Length < 3 ) return null;
		return CreatePart( material, verts.ToArray(), indices, shadows );
	}

	internal static bool HasUv3Quadrant( UeMeshGeometry geometry, int sectionIndex, int quadrant )
	{
		if ( sectionIndex < 0 || sectionIndex >= geometry.Sections.Count || geometry.UvChannels.Length < 2 ) return false;
		var section = geometry.Sections[sectionIndex];
		var first = section.FirstIndex;
		var count = Math.Min( section.NumTriangles * 3, geometry.Indices.Length - first );
		for ( var i = 0; i + 2 < count; i += 3 )
		{
			if ( SelectTile( geometry, (int)geometry.Indices[first + i], (int)geometry.Indices[first + i + 1], (int)geometry.Indices[first + i + 2] ) == quadrant ) return true;
		}
		return false;
	}

	/// <summary>Joins rectangles that share a whole edge, in place, until none are left to join.</summary>
	internal static void MergeRectangles( List<(float X0, float Y0, float X1, float Y1, float Z)> rects )
	{
		for ( var i = 0; i < rects.Count; i++ )
		{
			for ( var j = 0; j < rects.Count; j++ )
			{
				if ( i == j ) continue;
				var a = rects[i];
				var b = rects[j];
				if ( !Same( a.Z, b.Z ) ) continue;
				var column = Same( a.X0, b.X0 ) && Same( a.X1, b.X1 ) && ( Same( a.Y1, b.Y0 ) || Same( b.Y1, a.Y0 ) );
				var row = Same( a.Y0, b.Y0 ) && Same( a.Y1, b.Y1 ) && ( Same( a.X1, b.X0 ) || Same( b.X1, a.X0 ) );
				if ( !column && !row ) continue;
				rects[i] = (MathF.Min( a.X0, b.X0 ), MathF.Min( a.Y0, b.Y0 ), MathF.Max( a.X1, b.X1 ), MathF.Max( a.Y1, b.Y1 ), a.Z);
				rects.RemoveAt( j );
				i = -1;
				break;
			}
		}

		static bool Same( float a, float b ) => MathF.Abs( a - b ) < 1f;
	}

	/// <summary>
	/// Which packed material tile a triangle uses, or -1 when its indices are invalid. Packed meshes select it
	/// with a third UV channel. The fishing signs have none: their picture and backing panels are the only
	/// triangles spanning the whole texture, and everything else is the frame.
	/// </summary>
	static int SelectTile( UeMeshGeometry geometry, int a, int b, int c )
	{
		var vertexCount = (uint)geometry.Positions.Length;
		if ( (uint)a >= vertexCount || (uint)b >= vertexCount || (uint)c >= vertexCount ) return -1;
		if ( geometry.UvChannels.Length >= 3 )
		{
			var uv = geometry.UvChannels[2][a];
			return ( uv.X >= 0.5f ? 1 : 0 ) | ( uv.Y >= 0.5f ? 2 : 0 );
		}
		if ( !IsTextureCorner( geometry.Uvs[a] ) || !IsTextureCorner( geometry.Uvs[b] ) || !IsTextureCorner( geometry.Uvs[c] ) ) return 0;
		return geometry.Normals[a].Y > 0 ? 3 : 2;

		static bool IsTextureCorner( UeVector2 uv ) =>
			MathF.Abs( uv.X - MathF.Round( uv.X ) ) < 0.03f && MathF.Abs( uv.Y - MathF.Round( uv.Y ) ) < 0.03f;
	}

	internal static Part? CreateUv3Part( UeMeshGeometry geometry, int sectionIndex, Material material, int quadrant, bool shadows = true )
	{
		if ( sectionIndex < 0 || sectionIndex >= geometry.Sections.Count ) return null;
		if ( geometry.UvChannels.Length < 2 ) return null;
		var section = geometry.Sections[sectionIndex];
		if ( section.NumTriangles <= 0 ) return null;
		var first = section.FirstIndex;
		var count = section.NumTriangles * 3;
		if ( first < 0 || first + count > geometry.Indices.Length ) count = Math.Max( 0, Math.Min( count, geometry.Indices.Length - first ) );
		count -= count % 3;
		if ( count <= 0 ) return null;
		var remap = new Dictionary<int, int>();
		var verts = new List<MapVertex>();
		var indices = new List<int>( count );
		for ( var i = 0; i < count; i += 3 )
		{
			var a = (int)geometry.Indices[first + i];
			var b = (int)geometry.Indices[first + i + 1];
			var c = (int)geometry.Indices[first + i + 2];
			if ( SelectTile( geometry, a, b, c ) != quadrant ) continue;
			foreach ( var original in new[] { a, b, c } )
			{
				if ( (uint)original >= (uint)geometry.Positions.Length ) continue;
				if ( !remap.TryGetValue( original, out var local ) )
				{
					local = verts.Count;
					remap[original] = local;
					var p = Ue4Convert.Point( geometry.Positions[original] );
					var n = Ue4Convert.Vector( geometry.Normals.Length > original ? geometry.Normals[original] : new UeVector3( 0, 0, 1 ) );
					var uv = geometry.Uvs.Length > original ? Ue4Convert.Uv( geometry.Uvs[original] ) : default;
					verts.Add( new MapVertex { Position = p, Normal = n, Uv = uv } );
				}
				indices.Add( local );
			}
		}
		if ( verts.Count == 0 || indices.Count < 3 ) return null;
		return CreatePart( material, verts.ToArray(), indices.ToArray(), shadows );
	}

	internal static Part? CreatePart( UeMeshGeometry geometry, int sectionIndex, Material material, Vector3[] worldPositions, Vector3[] worldNormals, bool shadows = true, bool solo = false )
	{
		if ( sectionIndex < 0 || sectionIndex >= geometry.Sections.Count ) return null;
		var section = geometry.Sections[sectionIndex];
		if ( section.NumTriangles <= 0 ) return null;
		var first = section.FirstIndex;
		var count = section.NumTriangles * 3;
		if ( first < 0 || first + count > geometry.Indices.Length ) count = Math.Max( 0, Math.Min( count, geometry.Indices.Length - first ) );
		count -= count % 3;
		if ( count <= 0 ) return null;

		var remap = new Dictionary<int, int>();
		var verts = new List<MapVertex>();
		var indices = new int[count];
		for ( var i = 0; i < count; i++ )
		{
			var original = (int)geometry.Indices[first + i];
			if ( (uint)original >= (uint)worldPositions.Length ) continue;
			if ( !remap.TryGetValue( original, out var local ) )
			{
				local = verts.Count;
				remap[original] = local;
				verts.Add( new MapVertex
				{
					Position = worldPositions[original],
					Normal = worldNormals.Length > original ? worldNormals[original] : Vector3.Up,
					Uv = geometry.Uvs.Length > original ? Ue4Convert.Uv( geometry.Uvs[original] ) : default
				} );
			}
			indices[i] = local;
		}
		if ( verts.Count == 0 || indices.Length < 3 ) return null;
		return CreatePart( material, verts.ToArray(), indices, shadows, solo );
	}

	/// <summary>Create the aggregates, yielding after each so callers can spread the work over frames.</summary>
	internal IEnumerable<int> Build( GameObject parent, string baseName )
	{
		var index = 0;
		const int maxFragments = 512;
		const int maxVertices = 48000;
		const int maxIndices = 131072;
		foreach ( var kvp in _batches )
		{
			var list = kvp.Value;
			var first = 0;
			while ( first < list.Count )
			{
				var count = 0;
				var vertices = 0;
				var indices = 0;
				var variants = new HashSet<(Part Part, bool Mirrored)>();
				var soloBatch = false;
				while ( first + count < list.Count && count < maxFragments )
				{
					var (part, transform) = list[first + count];
					if ( count > 0 && soloBatch ) break;
					var key = (part, IsMirrored( transform ));
					var isNew = variants.Add( key );
					var addVertices = isNew ? part.Vertices.Length : 0;
					var addIndices = isNew ? part.Indices.Length : 0;
					if ( count > 0 && ( part.Solo || vertices + addVertices > maxVertices || indices + addIndices > maxIndices ) )
					{
						if ( isNew ) variants.Remove( key );
						break;
					}
					vertices += addVertices;
					indices += addIndices;
					soloBatch |= part.Solo;
					count++;
				}
				if ( count == 0 ) break;
				BuildBatch( parent, $"{baseName}_{index++}", kvp.Key.Material, kvp.Key.Shadows, list, first, count );
				first += count;
				yield return 0;
			}
		}
		_batches.Clear();
	}

	void BuildBatch( GameObject parent, string name, Material material, bool shadows, List<(Part Part, Transform Transform)> list, int first, int count )
	{
		// Store each unique mesh section's vertices and indices once per aggregate. Placements become
		// fragments that all reference the shared submesh range, with their own local transforms.
		var variants = new Dictionary<(Part Part, bool Mirrored), (int VertexOffset, int IndexOffset)>();
		var order = new List<(Part Part, bool Mirrored)>( count );
		void AddVariant( Part part, bool mirrored )
		{
			var key = (part, mirrored);
			if ( variants.ContainsKey( key ) ) return;
			variants[key] = (0, 0);
			order.Add( key );
		}
		AddVariant( list[first].Part, IsMirrored( list[first].Transform ) );
		for ( var i = 1; i < count; i++ )
			AddVariant( list[first + i].Part, IsMirrored( list[first + i].Transform ) );

		var vertexCount = 0;
		var indexCount = 0;
		for ( var i = 0; i < order.Count; i++ )
		{
			var key = order[i];
			variants[key] = (vertexCount, indexCount);
			vertexCount += key.Part.Vertices.Length;
			indexCount += key.Part.Indices.Length;
		}
		if ( vertexCount == 0 || indexCount < 3 ) return;

		var vertices = new MapVertex[vertexCount];
		var indices = new int[indexCount];
		for ( var i = 0; i < order.Count; i++ )
		{
			var key = order[i];
			var (vertexOffset, indexOffset) = variants[key];
			var part = key.Part;
			Array.Copy( part.Vertices, 0, vertices, vertexOffset, part.Vertices.Length );
			for ( var t = 0; t + 2 < part.Indices.Length; t += 3 )
			{
				indices[indexOffset + t] = part.Indices[t];
				indices[indexOffset + t + 1] = key.Mirrored ? part.Indices[t + 2] : part.Indices[t + 1];
				indices[indexOffset + t + 2] = key.Mirrored ? part.Indices[t + 1] : part.Indices[t + 2];
			}
		}

		var fragments = new List<AggregateFragmentInfo>( count );
		var bounds = default( BBox );
		var hasBounds = false;
		for ( var i = 0; i < count; i++ )
		{
			var (part, transform) = list[first + i];
			bounds = hasBounds ? bounds.AddBBox( part.Bounds ) : part.Bounds;
			hasBounds = true;
			fragments.Add( new AggregateFragmentInfo( part.Bounds ) { LocalTransform = transform } );
		}
		if ( !hasBounds ) return;

		var mesh = new Mesh( material ) { Bounds = bounds };
		mesh.CreateVertexBuffer( vertices.Length, vertices );
		mesh.CreateIndexBuffer( indices.Length, indices );
		var firstPlacement = list[first];
		var firstVariant = variants[(firstPlacement.Part, IsMirrored( firstPlacement.Transform))];
		mesh.SetVertexRange( firstVariant.VertexOffset, firstPlacement.Part.Vertices.Length );
		mesh.SetIndexRange( firstVariant.IndexOffset, firstPlacement.Part.Indices.Length );
		for ( var i = 1; i < count; i++ )
		{
			var (part, transform) = list[first + i];
			var (vertexOffset, indexOffset) = variants[(part, IsMirrored( transform ))];
			mesh.AddSubMesh( material, indexOffset, part.Indices.Length, vertexOffset, part.Vertices.Length );
		}

		var model = Model.Builder.WithName( name ).WithViewBounds( bounds ).AddMesh( mesh ).Create();
		if ( model is null || !model.IsValid || model.IsError ) return;
		_models.Add( model );

		// The renderer builds its scene objects when enabled, so configure it before enabling the object.
		var go = new GameObject( parent, false, name ) { IsStatic = true };
		var renderer = go.AddComponent<AggregateRenderer>();
		renderer.Model = model;
		renderer.Fragments = fragments;
		renderer.RenderType = shadows ? ModelRenderer.ShadowRenderType.On : ModelRenderer.ShadowRenderType.Off;
		go.Enabled = true;
	}

	static void ComputeTangents( MapVertex[] vertices, int[] indices )
	{
		var accum = new Vector3[vertices.Length];
		var bitangent = new Vector3[vertices.Length];
		for ( var t = 0; t + 2 < indices.Length; t += 3 )
		{
			var ia = indices[t];
			var ib = indices[t + 1];
			var ic = indices[t + 2];
			if ( (uint)ia >= (uint)vertices.Length || (uint)ib >= (uint)vertices.Length || (uint)ic >= (uint)vertices.Length ) continue;
			var p0 = vertices[ia].Position;
			var e1 = vertices[ib].Position - p0;
			var e2 = vertices[ic].Position - p0;
			var du1 = vertices[ib].Uv - vertices[ia].Uv;
			var du2 = vertices[ic].Uv - vertices[ia].Uv;
			var denom = du1.x * du2.y - du2.x * du1.y;
			if ( MathF.Abs( denom ) < 1e-10f ) continue;
			var r = 1f / denom;
			var sdir = ( e1 * du2.y - e2 * du1.y ) * r;
			var tdir = ( e2 * du1.x - e1 * du2.x ) * r;
			accum[ia] += sdir; accum[ib] += sdir; accum[ic] += sdir;
			bitangent[ia] += tdir; bitangent[ib] += tdir; bitangent[ic] += tdir;
		}
		for ( var i = 0; i < vertices.Length; i++ )
		{
			var n = vertices[i].Normal;
			if ( n.LengthSquared < 1e-12f ) n = Vector3.Up;
			var tangent = accum[i] - n * Vector3.Dot( n, accum[i] );
			if ( tangent.LengthSquared < 1e-12f )
			{
				var axis = MathF.Abs( n.z ) < 0.9f ? Vector3.Up : Vector3.Right;
				tangent = Vector3.Cross( axis, n );
			}
			tangent = tangent.Normal;
			var sign = Vector3.Dot( Vector3.Cross( n, tangent ), bitangent[i] ) < 0 ? -1f : 1f;
			vertices[i].Tangent = new Vector4( tangent.x, tangent.y, tangent.z, sign );
		}
	}

	internal void Clear() => _models.Clear();
}
