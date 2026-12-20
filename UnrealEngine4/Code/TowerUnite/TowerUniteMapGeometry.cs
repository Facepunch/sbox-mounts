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
		return new Part
		{
			Material = material,
			Vertices = vertices,
			Indices = indices,
			Bounds = new BBox { Mins = min, Maxs = max },
			Shadows = shadows,
			Solo = solo && vertices.Length > 1024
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

	internal void Build( GameObject parent, string baseName )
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
				while ( first + count < list.Count && count < maxFragments )
				{
					var part = list[first + count].Part;
					if ( count > 0 && ( part.Solo || vertices + part.Vertices.Length > maxVertices || indices + part.Indices.Length > maxIndices ) ) break;
					vertices += part.Vertices.Length;
					indices += part.Indices.Length;
					count++;
				}
				if ( count == 0 ) break;
				BuildBatch( parent, $"{baseName}_{index++}", kvp.Key.Material, kvp.Key.Shadows, list, first, count );
				first += count;
			}
		}
		_batches.Clear();
	}

	void BuildBatch( GameObject parent, string name, Material material, bool shadows, List<(Part Part, Transform Transform)> list, int first, int count )
	{
		var vertexCount = 0;
		var indexCount = 0;
		for ( var i = 0; i < count; i++ )
		{
			var part = list[first + i].Part;
			vertexCount += part.Vertices.Length;
			indexCount += part.Indices.Length;
		}
		if ( vertexCount == 0 || indexCount < 3 ) return;

		var vertices = new MapVertex[vertexCount];
		var indices = new int[indexCount];
		var fragments = new List<AggregateFragmentInfo>( count );
		var bounds = default( BBox );
		var hasBounds = false;
		var vertexOffset = 0;
		var indexOffset = 0;
		BBox firstBounds = default;
		var firstVertexCount = 0;
		var firstIndexCount = 0;

		for ( var i = 0; i < count; i++ )
		{
			var (part, transform) = list[first + i];
			Array.Copy( part.Vertices, 0, vertices, vertexOffset, part.Vertices.Length );
			var mirrored = IsMirrored( transform );
			for ( var t = 0; t + 2 < part.Indices.Length; t += 3 )
			{
				// Submesh draw calls supply the vertex offset as base vertex; keep indices local to the part.
				indices[indexOffset + t] = part.Indices[t];
				indices[indexOffset + t + 1] = mirrored ? part.Indices[t + 2] : part.Indices[t + 1];
				indices[indexOffset + t + 2] = mirrored ? part.Indices[t + 1] : part.Indices[t + 2];
			}
			// The model buffer holds untransformed part vertices; each fragment's placement is on the component.
			bounds = hasBounds ? bounds.AddBBox( part.Bounds ) : part.Bounds;
			hasBounds = true;
			fragments.Add( new AggregateFragmentInfo( part.Bounds ) { LocalTransform = transform } );
			if ( i == 0 )
			{
				firstBounds = part.Bounds;
				firstVertexCount = part.Vertices.Length;
				firstIndexCount = part.Indices.Length;
			}
			vertexOffset += part.Vertices.Length;
			indexOffset += part.Indices.Length;
		}
		if ( !hasBounds ) return;

		var mesh = new Mesh( material ) { Bounds = bounds };
		mesh.CreateVertexBuffer( vertices.Length, vertices );
		mesh.CreateIndexBuffer( indices.Length, indices );
		mesh.SetVertexRange( 0, firstVertexCount );
		mesh.SetIndexRange( 0, firstIndexCount );
		vertexOffset = firstVertexCount;
		indexOffset = firstIndexCount;
		for ( var i = 1; i < count; i++ )
		{
			var part = list[first + i].Part;
			mesh.AddSubMesh( material, indexOffset, part.Indices.Length, vertexOffset, part.Vertices.Length );
			vertexOffset += part.Vertices.Length;
			indexOffset += part.Indices.Length;
		}

		var model = Model.Builder.WithName( name ).WithViewBounds( bounds ).AddMesh( mesh ).Create();
		if ( model is null || !model.IsValid || model.IsError ) return;
		_models.Add( model );

		var go = new GameObject( parent, true, name ) { IsStatic = true };
		var renderer = go.AddComponent<AggregateRenderer>();
		renderer.Model = model;
		renderer.Fragments = fragments;
		renderer.RenderType = shadows ? ModelRenderer.ShadowRenderType.On : ModelRenderer.ShadowRenderType.Off;
		renderer.Enabled = true;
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
