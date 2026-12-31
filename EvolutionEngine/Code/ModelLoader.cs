using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <param name="assetPath">The model's path in the game.</param>
/// <param name="filter">Picks triangles by part and centre, to load a piece of the model. Null loads all of it.</param>
public sealed class ModelLoader( string assetPath, Func<int, Vector3, bool> filter = null ) : ResourceLoader<WarframeMount>
{
	internal const float InchesPerMeter = 39.37008f;

	[StructLayout( LayoutKind.Sequential, Pack = 1 )]
	struct Vertex
	{
		[VertexLayout.Position]
		public Vector3 Position;
		[VertexLayout.Normal]
		public Vector3 Normal;
		[VertexLayout.Tangent]
		public Vector4 Tangent;
		[VertexLayout.TexCoord]
		public Vector2 TexCoord;
		/// <summary>Effects keep masks for fading in these.</summary>
		[VertexLayout.Color]
		public Color32 Color;
	}

	/// <summary>Gives the filter the centre of all triangles connected to the one it picks, so a piece is taken as a whole.</summary>
	public bool FilterByPiece { get; init; }
	/// <summary>Moves the model, which this mount uses to put a magazine where its gun has it.</summary>
	public Transform Placement { get; init; } = Transform.Zero;
	/// <summary>Another model to include, such as a magazine that the game keeps apart from its gun. The filter does not apply to it.</summary>
	public (string AssetPath, Transform Placement)? Attachment { get; init; }

	sealed record Source( string AssetPath, ModelData Data, Vertex[] Vertices, Material[] Materials, Func<int, Vector3, bool> Filter );

	/// <summary>A model does not keep its materials alive. Without this they lose their textures when a scene loads.</summary>
	Material[] _materials;

	protected override object Load()
	{
		var sources = new List<Source> { ReadSource( assetPath, Placement, filter ) };
		if ( Attachment is { } attachment ) sources.Add( ReadSource( attachment.AssetPath, attachment.Placement, null ) );
		_materials = sources.SelectMany( x => x.Materials ).ToArray();
		var builder = Model.Builder.WithName( Path );

		var tracePoints = new List<Vector3>();
		var traceIndices = new List<int>();
		for ( int lod = 0; lod < ModelData.LodCount; lod++ )
		{
			// The coarsest levels are often the same geometry.
			if ( lod > 0 && sources.SelectMany( x => x.Data.Parts ).All( x => x.LodStarts[lod] == x.LodStarts[lod - 1] && x.LodCounts[lod] == x.LodCounts[lod - 1] ) ) break;
			foreach ( var source in sources )
			{
				for ( int partIndex = 0; partIndex < source.Data.Parts.Count; partIndex++ )
				{
					int i = partIndex;
					var part = source.Data.Parts[i];
					if ( part.LodCounts[lod] == 0 ) continue;
					var (partVertices, partIndices) = ExtractPart( source.Vertices, source.Data.Indices.AsSpan( part.LodStarts[lod], part.LodCounts[lod] ), source.Filter is null ? null : center => source.Filter( i, center ), FilterByPiece );
					if ( partIndices.Count == 0 ) continue;
					var mesh = new Mesh( source.Materials[i] ) { Bounds = BBox.FromPoints( partVertices.Select( x => x.Position ) ) };
					mesh.CreateVertexBuffer( partVertices.Count, partVertices );
					mesh.CreateIndexBuffer( partIndices.Count, partIndices );
					builder.AddMesh( mesh, lod );
					if ( lod > 0 ) continue;
					traceIndices.AddRange( partIndices.Select( x => x + tracePoints.Count ) );
					tracePoints.AddRange( partVertices.Select( x => x.Position ) );
				}
			}
		}

		if ( traceIndices.Count > 0 ) builder.AddTraceMesh( tracePoints, traceIndices );
		AddCollision( builder, sources[0].Data.Collision, tracePoints );
		return builder.Create();
	}

	protected override void Shutdown()
	{
		_materials = null;
		base.Shutdown();
	}

	Source ReadSource( string path, Transform placement, Func<int, Vector3, bool> pieceFilter )
	{
		var data = ModelData.Read( Host.ModelHeaders.Read( path ), Host.ModelBodies.Read( path ), Host.ModelDetails.Read( path ) );
		var materials = data.Parts.Select( ( _, i ) => LoadMaterial( Host, path, data.Materials.ElementAtOrDefault( i ) ) ).ToArray();
		var vertices = ReadVertices( data );
		if ( placement != Transform.Zero )
		{
			foreach ( ref var vertex in vertices.AsSpan() )
			{
				vertex.Position = placement.PointToWorld( vertex.Position );
				vertex.Normal = placement.Rotation * vertex.Normal;
				vertex.Tangent = new Vector4( placement.Rotation * (Vector3)vertex.Tangent, vertex.Tangent.w );
			}
		}
		return new( path, data, vertices, materials, pieceFilter );
	}

	internal static Material LoadMaterial( WarframeMount host, string modelPath, string name )
	{
		if ( !string.IsNullOrEmpty( name ) && MaterialBuilder.Create( host, PackagesBin.ResolvePath( PackagesBin.FolderOf( modelPath ), name ) ) is { } material )
			return material;
		return Material.Load( "materials/default/white.vmat" );
	}

	/// <summary>Converts from the game's space, which is left-handed with y up and z forward.</summary>
	internal static Vector3 ToWorld( Vector3 v ) => new( v.z, -v.x, v.y );

	static Vertex[] ReadVertices( ModelData data )
	{
		var scale = data.Scale * (InchesPerMeter / short.MaxValue);
		var vertices = new Vertex[data.Vertices.Length / ModelData.VertexSize];
		for ( int i = 0; i < vertices.Length; i++ )
		{
			var src = data.Vertices.AsSpan( i * ModelData.VertexSize, ModelData.VertexSize );
			var position = new Vector3( BinaryPrimitives.ReadInt16LittleEndian( src ), BinaryPrimitives.ReadInt16LittleEndian( src[2..] ), BinaryPrimitives.ReadInt16LittleEndian( src[4..] ) );
			// Changing handedness flips the bitangent.
			float bitangentSign = BinaryPrimitives.ReadInt16LittleEndian( src[6..] ) < 0 ? 1 : -1;
			vertices[i] = new Vertex
			{
				Position = ToWorld( position * scale ),
				Normal = ToWorld( ReadDirection( src[8..] ) ),
				Tangent = new Vector4( ToWorld( ReadDirection( src[12..] ) ), bitangentSign ),
				TexCoord = new Vector2( (float)BinaryPrimitives.ReadHalfLittleEndian( src[16..] ), (float)BinaryPrimitives.ReadHalfLittleEndian( src[18..] ) ),
				Color = new Color32( (byte)((src[7] & 0x7F) * 2), src[11], src[15], src[6] )
			};
		}
		return vertices;
	}

	/// <summary>Reads an octahedral unit vector with 12 bits per coordinate.</summary>
	internal static Vector3 ReadDirection( ReadOnlySpan<byte> src )
	{
		int bits = src[0] << 16 | src[1] << 8 | src[2];
		float x = (bits >> 12) / 4095f * 2 - 1, y = (bits & 0xFFF) / 4095f * 2 - 1;
		float z = 1 - MathF.Abs( x ) - MathF.Abs( y );
		if ( z < 0 ) (x, y) = (MathF.CopySign( 1 - MathF.Abs( y ), x ), MathF.CopySign( 1 - MathF.Abs( x ), y ));
		return new Vector3( x, y, z ).Normal;
	}

	/// <summary>Copies the vertices a part uses. The winding is reversed because the handedness changes.</summary>
	static (List<Vertex> Vertices, List<int> Indices) ExtractPart( Vertex[] source, ReadOnlySpan<int> sourceIndices, Func<Vector3, bool> filter, bool byPiece )
	{
		var centers = filter is null ? null : byPiece ? PieceCenters( source, sourceIndices ) : TriangleCenters( source, sourceIndices );
		var vertices = new List<Vertex>();
		var indices = new List<int>( sourceIndices.Length );
		var remap = new Dictionary<int, int>();
		for ( int i = 0; i + 3 <= sourceIndices.Length; i += 3 )
		{
			if ( filter is not null && !filter( centers[i / 3] ) ) continue;
			for ( int corner = 2; corner >= 0; corner-- )
			{
				int index = sourceIndices[i + corner];
				if ( !remap.TryGetValue( index, out int target ) )
				{
					remap[index] = target = vertices.Count;
					vertices.Add( source[index] );
				}
				indices.Add( target );
			}
		}
		return (vertices, indices);
	}

	static Vector3[] TriangleCenters( Vertex[] source, ReadOnlySpan<int> indices )
	{
		var centers = new Vector3[indices.Length / 3];
		for ( int i = 0; i < centers.Length; i++ )
			centers[i] = (source[indices[i * 3]].Position + source[indices[i * 3 + 1]].Position + source[indices[i * 3 + 2]].Position) / 3;
		return centers;
	}

	/// <summary>For each triangle, the centre of the bounds of everything it is connected to. Vertices split by a seam still connect.</summary>
	static Vector3[] PieceCenters( Vertex[] source, ReadOnlySpan<int> indices )
	{
		var points = new Dictionary<Vector3, int>();
		var corners = new int[indices.Length / 3 * 3];
		var parents = new List<int>();
		for ( int i = 0; i < corners.Length; i++ )
		{
			var position = source[indices[i]].Position;
			if ( !points.TryGetValue( position, out corners[i] ) )
			{
				points[position] = corners[i] = parents.Count;
				parents.Add( parents.Count );
			}
			if ( i % 3 > 0 ) parents[Root( corners[i] )] = Root( corners[i - 1] );
		}

		var bounds = new Dictionary<int, BBox>();
		foreach ( var (position, point) in points )
			bounds[Root( point )] = bounds.TryGetValue( Root( point ), out var box ) ? box.AddPoint( position ) : new BBox( position, position );
		var centers = new Vector3[corners.Length / 3];
		for ( int i = 0; i < centers.Length; i++ ) centers[i] = bounds[Root( corners[i * 3] )].Center;
		return centers;

		int Root( int point )
		{
			while ( parents[point] != point ) point = parents[point] = parents[parents[point]];
			return point;
		}
	}

	internal static void AddCollision( ModelBuilder builder, List<CollisionShape> shapes, List<Vector3> points )
	{
		bool added = false;
		foreach ( var shape in shapes )
		{
			var rotation = new Rotation( shape.Rotation.x, shape.Rotation.y, shape.Rotation.z, shape.Rotation.w );
			Vector3 Place( Vector3 local ) => ToWorld( shape.Position + rotation * local ) * InchesPerMeter;
			var vertices = shape.Vertices.Select( x => ToWorld( x ) * InchesPerMeter ).ToList();
			switch ( shape.Type )
			{
				case CollisionType.Sphere:
					builder.AddCollisionSphere( shape.Radius * InchesPerMeter, Place( Vector3.Zero ) );
					break;
				case CollisionType.Capsule:
					var end = new Vector3( shape.HalfHeight, 0, 0 );
					builder.AddCollisionCapsule( Place( -end ), Place( end ), shape.Radius * InchesPerMeter );
					break;
				case CollisionType.Box:
					var corners = Enumerable.Range( 0, 8 ).Select( i => Place( shape.HalfExtents * new Vector3( (i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1 ) ) ).ToList();
					builder.AddCollisionHull( corners );
					break;
				case CollisionType.Convex:
					builder.AddCollisionHull( vertices );
					break;
				case CollisionType.Mesh:
					var indices = shape.Indices;
					for ( int i = 0; i + 3 <= indices.Count; i += 3 ) (indices[i], indices[i + 2]) = (indices[i + 2], indices[i]);
					builder.AddCollisionMesh( vertices, indices );
					break;
				default:
					continue;
			}
			added = true;
		}
		// Weapons and attachments have no shapes of their own.
		if ( !added && points.Count >= 4 ) builder.AddCollisionHull( OutermostPoints( points ) );
	}

	/// <summary>The engine drops hulls with too many edges, so this picks the furthest point in evenly spread directions.</summary>
	static List<Vector3> OutermostPoints( List<Vector3> points )
	{
		const int directions = 40;
		const float goldenAngle = 2.3999632f;
		var result = new HashSet<Vector3>();
		for ( int i = 0; i < directions; i++ )
		{
			float z = 1 - (2 * i + 1f) / directions;
			float radius = MathF.Sqrt( 1 - z * z );
			var direction = new Vector3( MathF.Cos( i * goldenAngle ) * radius, MathF.Sin( i * goldenAngle ) * radius, z );
			result.Add( points.MaxBy( x => x.Dot( direction ) ) );
		}
		return result.ToList();
	}
}
