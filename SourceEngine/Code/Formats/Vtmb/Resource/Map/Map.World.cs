using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Source1.Vtmb;

partial class MapLoader
{
	private const float WorldFragmentSize = 1024.0f;
	private readonly Dictionary<(int TexData, int Page), Material> _worldMaterials = [];
	private readonly HashSet<int> _skippedTexData = [];
	private readonly Dictionary<int, Vector2> _mappingSizes = [];

	private sealed class MaterialGroup( Material material )
	{
		public readonly Material Material = material;
		public readonly bool IsTranslucent = material.Flags.IsTranslucent;
		/// <summary>Meshes by 1024-unit cell and sealed region (-1 when the face is drawn from every region).</summary>
		public readonly Dictionary<(Vector3 Cell, int Region), MeshGroup> Chunks = [];
	}

	private sealed class MeshGroup
	{
		public readonly List<WorldVertex> Vertices = [];
		public readonly List<int> Indices = [];
	}

	/// <summary>
	/// The world model. Opaque surfaces are cut into 1024-unit cells and drawn through aggregates, one fragment
	/// per cell, so they cull per cell; translucent surfaces stay in one ordinary model. Each sealed region gets its
	/// own renderers, tagged so cameras elsewhere leave them out.
	/// </summary>
	private void BuildWorldGeometry( BspFile bsp, GameObject world )
	{
		var water = new Dictionary<(Material Material, float Height, bool Above, int Region), MeshGroup>();
		var groups = CollectFaces( bsp, 0, chunked: true, water );
		BuildWaterSurfaces( world, water );
		var translucentChunks = new Dictionary<int, List<(Material Material, MeshGroup Chunk)>>();
		var maxFragments = Math.Max( 1, AggregateRenderer.MaxFragments );
		foreach ( var (key, group) in groups )
		{
			foreach ( var regionChunks in group.Chunks.Where( chunk => chunk.Value.Indices.Count > 0 ).GroupBy( chunk => chunk.Key.Region ) )
			{
				var region = regionChunks.Key;
				var chunks = regionChunks.Select( chunk => chunk.Value ).ToArray();
				if ( group.IsTranslucent )
				{
					if ( !translucentChunks.TryGetValue( region, out var list ) )
						translucentChunks.Add( region, list = [] );
					foreach ( var chunk in chunks )
						list.Add( (group.Material, chunk) );
					continue;
				}

				for ( int offset = 0; offset < chunks.Length; offset += maxFragments )
				{
					var builder = Model.Builder;
					var (bounds, fragments) = AddAggregateMesh( builder, group.Material, chunks.AsSpan( offset, Math.Min( maxFragments, chunks.Length - offset ) ) );
					var regionSuffix = region >= 0 ? $"_r{region}" : "";
					var model = CreateModel( builder.WithViewBounds( bounds ), $"world_{key.TexData}_{key.Page}{regionSuffix}_{offset / maxFragments}" );
					var child = new GameObject( true, $"world {bsp.GetTexDataString( key.TexData )}" )
					{
						Parent = world,
						IsStatic = true
					};
					child.Tags.Add( "world" );
					TagRegion( child, region );
					var renderer = child.AddComponent<AggregateRenderer>( false );
					renderer.Fragments = fragments;
					renderer.Model = model;
					renderer.Enabled = true;
				}
			}
		}

		// A model draws its meshes, and a mesh its triangles, in the order they were added, with no sorting between them.
		// Every view of the 3D skybox comes from about its sky_camera, so there they go in farthest from it first:
		// sm_hub_1's downtown skyline card (sntbldgsd) was added after the street cards in front of it and drew over them.
		Vector3? skyEye = skybox && bsp.SkyCamera is { } skyCamera ? skyCamera.Vector( "origin" ) : null;
		foreach ( var (region, chunks) in translucentChunks )
		{
			if ( skyEye is { } eye )
			{
				foreach ( var (_, chunk) in chunks )
					SortTrianglesFarthestFirst( chunk, eye );
				chunks.Sort( ( a, b ) => FarthestDistance( b.Chunk, eye ).CompareTo( FarthestDistance( a.Chunk, eye ) ) );
			}

			var surfaces = Model.Builder;
			BBox? surfaceBounds = null;
			foreach ( var (material, chunk) in chunks )
			{
				var bounds = AddMesh( surfaces, material, chunk );
				surfaceBounds = surfaceBounds?.AddBBox( bounds ) ?? bounds;
			}

			BuildTranslucentRenderer( world, region, surfaces, surfaceBounds.Value );
		}
	}

	private void BuildTranslucentRenderer( GameObject world, int region, ModelBuilder surfaces, BBox surfaceBounds )
	{
		var target = world;
		if ( region >= 0 )
		{
			target = new GameObject( true, "world translucent" ) { Parent = world, IsStatic = true };
			target.Tags.Add( "world" );
			TagRegion( target, region );
		}
		var translucent = target.AddComponent<ModelRenderer>();
		translucent.Model = CreateModel( surfaces.WithViewBounds( surfaceBounds ), region >= 0 ? $"world_translucent_r{region}" : "world_translucent" );
		MarkSkybox( translucent );
	}

	/// <summary>The distance from <paramref name="eye"/> to a chunk's farthest vertex.</summary>
	private static float FarthestDistance( MeshGroup chunk, Vector3 eye )
	{
		var farthest = 0f;
		foreach ( var vertex in chunk.Vertices )
			farthest = MathF.Max( farthest, vertex.Position.DistanceSquared( eye ) );
		return farthest;
	}

	/// <summary>Reorders a chunk's triangles by their centre's distance from <paramref name="eye"/>, farthest first.</summary>
	private static void SortTrianglesFarthestFirst( MeshGroup chunk, Vector3 eye )
	{
		var indices = chunk.Indices;
		var triangles = new (float Distance, int A, int B, int C)[indices.Count / 3];
		for ( var t = 0; t < triangles.Length; t++ )
		{
			int a = indices[t * 3], b = indices[t * 3 + 1], c = indices[t * 3 + 2];
			var centre = (chunk.Vertices[a].Position + chunk.Vertices[b].Position + chunk.Vertices[c].Position) / 3f;
			triangles[t] = (centre.DistanceSquared( eye ), a, b, c);
		}

		// Stable, so coplanar triangles of one face keep their order.
		var ordered = triangles.Select( ( triangle, order ) => (triangle, order) )
			.OrderByDescending( x => x.triangle.Distance ).ThenBy( x => x.order ).ToArray();
		for ( var t = 0; t < ordered.Length; t++ )
		{
			indices[t * 3] = ordered[t].triangle.A;
			indices[t * 3 + 1] = ordered[t].triangle.B;
			indices[t * 3 + 2] = ordered[t].triangle.C;
		}
	}

	/// <summary>A brush entity's model as one ordinary model, positioned at its entity's origin.</summary>
	private Model BuildBrushModel( BspFile bsp, int modelIndex )
	{
		var groups = CollectFaces( bsp, modelIndex, chunked: false );
		var builder = Model.Builder;
		BBox? bounds = null;
		foreach ( var group in groups.Values.Distinct() )
		{
			foreach ( var chunk in group.Chunks.Values.Where( chunk => chunk.Indices.Count > 0 ) )
			{
				var chunkBounds = AddMesh( builder, group.Material, chunk );
				bounds = bounds?.AddBBox( chunkBounds ) ?? chunkBounds;
			}
		}

		return bounds is null ? null : CreateModel( builder.WithViewBounds( bounds.Value ), $"brush_{modelIndex}" );
	}

	private Dictionary<(int TexData, int Page), MaterialGroup> CollectFaces( BspFile bsp, int modelIndex, bool chunked,
		Dictionary<(Material Material, float Height, bool Above, int Region), MeshGroup> water = null )
	{
		var groups = new Dictionary<(int TexData, int Page), MaterialGroup>();
		ref var model = ref bsp.Models[modelIndex];
		for ( int faceIndex = model.FirstFace; faceIndex < model.FirstFace + model.FaceCount; faceIndex++ )
		{
			ref var face = ref bsp.Faces[faceIndex];
			if ( !InScene( bsp, faceIndex, modelIndex ) || !BspGeometry.IsRenderable( bsp, face ) )
				continue;
			ref var texInfo = ref bsp.TexInfos[face.TexInfo];
			var surface = _faceSurfaces[faceIndex];
			var key = (texInfo.TexData, surface.HasLightmap ? surface.Page : -1);
			if ( !groups.TryGetValue( key, out var group ) )
			{
				var material = LoadWorldMaterial( bsp, key.TexData, key.Item2 );
				if ( material is null )
					continue;
				groups.Add( key, group = new MaterialGroup( material ) );
			}

			var projection = new FaceProjection( texInfo, GetMappingSize( bsp, texInfo.TexData ), surface );
			var tangent = new Vector3( texInfo.TextureVecsS.x, texInfo.TextureVecsS.y, texInfo.TextureVecsS.z ).Normal;
			var plane = bsp.Planes[face.PlaneNum];
			var region = modelIndex == 0 && !skybox ? bsp.FaceRegion( faceIndex ) : -1;
			if ( water is not null && face.DispInfo == -1 && _waterParameters.TryGetValue( group.Material, out var waterSettings )
				&& Math.Abs( plane.Normal.z ) > 0.9999f )
			{
				var above = waterSettings.Settings.Boolean( "$abovewater", plane.Normal.z > 0 );
				var waterKey = (group.Material, plane.Dist / plane.Normal.z, above, region);
				if ( !water.TryGetValue( waterKey, out var waterMesh ) )
					water.Add( waterKey, waterMesh = new MeshGroup() );
				BuildFace( bsp, face, faceIndex, projection, tangent, waterMesh );
				continue;
			}

			var cell = (chunked && !group.IsTranslucent ? FaceCell( bsp, face ) : Vector3.Zero, region);
			if ( !group.Chunks.TryGetValue( cell, out var mesh ) )
				group.Chunks.Add( cell, mesh = new MeshGroup() );
			if ( face.DispInfo != -1 )
				BuildDisplacement( bsp, face, surface, projection, tangent, mesh );
			else
				BuildFace( bsp, face, faceIndex, projection, tangent, mesh );
		}

		return groups;
	}

	private static Vector3 FaceCell( BspFile bsp, BspFace face )
	{
		var center = Vector3.Zero;
		for ( int edge = 0; edge < face.NumEdges; edge++ )
			center += bsp.FaceVertex( face, edge );
		center /= face.NumEdges * WorldFragmentSize;
		return new Vector3( MathF.Floor( center.x ), MathF.Floor( center.y ), MathF.Floor( center.z ) );
	}

	/// <summary>
	/// An aggregate draws one mesh whose draw calls share a material, one draw call per fragment. The chunks are
	/// concatenated into one buffer and each becomes a sub mesh over its own index and vertex range.
	/// </summary>
	private static (BBox Bounds, List<AggregateFragmentInfo> Fragments) AddAggregateMesh( ModelBuilder builder, Material material, ReadOnlySpan<MeshGroup> chunks )
	{
		var vertices = new List<WorldVertex>();
		var indices = new List<int>();
		var tracePositions = new List<Vector3>();
		var traceIndices = new List<int>();
		var fragments = new List<AggregateFragmentInfo>( chunks.Length );
		var ranges = new List<(int Index, int IndexCount, int Vertex, int VertexCount)>( chunks.Length );
		BBox? bounds = null;
		foreach ( var chunk in chunks )
		{
			var chunkBounds = new BBox( chunk.Vertices[0].Position, chunk.Vertices[0].Position );
			foreach ( var vertex in chunk.Vertices )
			{
				chunkBounds = chunkBounds.AddPoint( vertex.Position );
				tracePositions.Add( vertex.Position );
			}

			foreach ( var index in chunk.Indices )
				traceIndices.Add( vertices.Count + index );
			ranges.Add( (indices.Count, chunk.Indices.Count, vertices.Count, chunk.Vertices.Count) );
			vertices.AddRange( chunk.Vertices );
			// Indices stay chunk-relative; each draw call supplies its base vertex.
			indices.AddRange( chunk.Indices );
			fragments.Add( new AggregateFragmentInfo( chunkBounds ) );
			bounds = bounds?.AddBBox( chunkBounds ) ?? chunkBounds;
		}

		var mesh = new Mesh( material );
		mesh.CreateVertexBuffer( vertices.Count, vertices );
		mesh.CreateIndexBuffer( indices.Count, indices );
		mesh.Bounds = bounds.Value;
		mesh.SetVertexRange( ranges[0].Vertex, ranges[0].VertexCount );
		mesh.SetIndexRange( ranges[0].Index, ranges[0].IndexCount );
		for ( int i = 1; i < ranges.Count; i++ )
			mesh.AddSubMesh( material, ranges[i].Index, ranges[i].IndexCount, ranges[i].Vertex, ranges[i].VertexCount );
		builder.AddMesh( mesh );
		builder.AddTraceMesh( tracePositions, traceIndices );
		return (bounds.Value, fragments);
	}

	private static BBox AddMesh( ModelBuilder builder, Material material, MeshGroup chunk )
	{
		var positions = new Vector3[chunk.Vertices.Count];
		var bounds = new BBox( chunk.Vertices[0].Position, chunk.Vertices[0].Position );
		for ( int i = 0; i < positions.Length; i++ )
		{
			positions[i] = chunk.Vertices[i].Position;
			bounds = bounds.AddPoint( positions[i] );
		}

		var mesh = new Mesh( material );
		mesh.CreateVertexBuffer( chunk.Vertices.Count, chunk.Vertices );
		mesh.CreateIndexBuffer( chunk.Indices.Count, chunk.Indices );
		mesh.Bounds = bounds;
		builder.AddMesh( mesh );
		builder.AddTraceMesh( positions, CollectionsMarshal.AsSpan( chunk.Indices ) );
		return bounds;
	}

	private void BuildFace( BspFile bsp, BspFace face, int faceIndex, FaceProjection projection, Vector3 tangent, MeshGroup group )
	{
		int vertBase = group.Vertices.Count;
		var faceNormal = bsp.Planes[face.PlaneNum].Normal;
		bool hasVertNormals = bsp.VertNormalIndices.Length > 0;
		var normalBase = bsp.FaceVertexNormalOffsets[faceIndex];
		for ( int e = 0; e < face.NumEdges; e++ )
		{
			var position = bsp.FaceVertex( face, e );
			var normal = hasVertNormals ? bsp.VertNormals[bsp.VertNormalIndices[normalBase + e]] : faceNormal;
			group.Vertices.Add( new WorldVertex( position, normal, tangent, projection.TextureUV( position ), projection.LightmapUV( position ) ) );
		}

		for ( int e = 1; e < face.NumEdges - 1; e++ )
		{
			group.Indices.Add( vertBase );
			group.Indices.Add( vertBase + e + 1 );
			group.Indices.Add( vertBase + e );
		}
	}

	/// <summary>
	/// Maps a face's texture and lightmap axes. Lightmap coordinates are luxel space, offset by the face's
	/// lightmap mins and half a luxel so bilinear sampling stays inside the face's own block.
	/// </summary>
	private readonly struct FaceProjection
	{
		private readonly Vector3 textureS, textureT, lightmapS, lightmapT;
		private readonly float textureOffsetS, textureOffsetT, lightmapOffsetS, lightmapOffsetT;
		private readonly Vector2 mappingSize;

		public FaceProjection( BspTexInfo info, Vector2 mappingSize, FaceSurface surface )
		{
			this.mappingSize = mappingSize;
			textureS = new Vector3( info.TextureVecsS.x, info.TextureVecsS.y, info.TextureVecsS.z );
			textureT = new Vector3( info.TextureVecsT.x, info.TextureVecsT.y, info.TextureVecsT.z );
			textureOffsetS = info.TextureVecsS.w;
			textureOffsetT = info.TextureVecsT.w;
			lightmapS = new Vector3( info.LightmapVecsS.x, info.LightmapVecsS.y, info.LightmapVecsS.z ) * surface.InverseAtlasSize.x;
			lightmapT = new Vector3( info.LightmapVecsT.x, info.LightmapVecsT.y, info.LightmapVecsT.z ) * surface.InverseAtlasSize.y;
			lightmapOffsetS = (info.LightmapVecsS.w - surface.LightmapMinsS + 0.5f + surface.OffsetX) * surface.InverseAtlasSize.x;
			lightmapOffsetT = (info.LightmapVecsT.w - surface.LightmapMinsT + 0.5f + surface.OffsetY) * surface.InverseAtlasSize.y;
		}

		public Vector2 TextureUV( Vector3 position ) => new( (Vector3.Dot( position, textureS ) + textureOffsetS) / mappingSize.x,
			(Vector3.Dot( position, textureT ) + textureOffsetT) / mappingSize.y );

		public Vector2 LightmapUV( Vector3 position ) => new( Vector3.Dot( position, lightmapS ) + lightmapOffsetS,
			Vector3.Dot( position, lightmapT ) + lightmapOffsetT );
	}

	[StructLayout( LayoutKind.Sequential )]
	private struct WorldVertex
	{
		[VertexLayout.Position]
		public Vector3 Position;
		[VertexLayout.Normal]
		public Vector3 Normal;
		[VertexLayout.Tangent]
		public Vector4 Tangent;
		[VertexLayout.TexCoord]
		public Vector2 TexCoord;
		[VertexLayout.TexCoord( 1 )]
		public Vector2 LightmapCoord;
		/// <summary>White, with the <c>WorldVertexTransition</c> blend in alpha.</summary>
		[VertexLayout.Color]
		public Color32 Color;

		public WorldVertex( Vector3 position, Vector3 normal, Vector3 tangent, Vector2 texCoord, Vector2 lightmapCoord, float blend = 0 )
		{
			Position = position;
			Normal = normal;
			Tangent = new Vector4( tangent.x, tangent.y, tangent.z, -1.0f );
			TexCoord = texCoord;
			LightmapCoord = lightmapCoord;
			Color = new Color32( 255, 255, 255, (byte)Math.Clamp( MathF.Round( blend * 255 ), 0, 255 ) );
		}
	}
}
