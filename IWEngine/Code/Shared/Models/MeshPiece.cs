using System.Runtime.InteropServices;

namespace IWEngine;

/// <summary>Up to four bones that move a vertex, and how much each of them does out of 255.</summary>
public struct VertexSkin
{
	public byte Bone0, Bone1, Bone2, Bone3, Weight0, Weight1, Weight2, Weight3;
}

[StructLayout( LayoutKind.Sequential )]
struct ModelVertex
{
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Vector3 Normal;
	[VertexLayout.Tangent] public Vector4 Tangent;
	[VertexLayout.TexCoord] public Vector2 TexCoord;
	[VertexLayout.Color] public Color32 Color;
}

/// <summary>The same vertex with its place in a picture of the light.</summary>
[StructLayout( LayoutKind.Sequential )]
struct LitVertex( ModelVertex vertex, Vector2 sheet )
{
	[VertexLayout.Position] public Vector3 Position = vertex.Position;
	[VertexLayout.Normal] public Vector3 Normal = vertex.Normal;
	[VertexLayout.Tangent] public Vector4 Tangent = vertex.Tangent;
	[VertexLayout.TexCoord] public Vector2 TexCoord = vertex.TexCoord;
	[VertexLayout.TexCoord( 1 )] public Vector2 Sheet = sheet;
	[VertexLayout.Color] public Color32 Color = vertex.Color;
}

/// <summary>The same vertex with the bones that move it.</summary>
[StructLayout( LayoutKind.Sequential )]
struct SkinnedVertex( ModelVertex vertex, VertexSkin skin )
{
	[VertexLayout.Position] public Vector3 Position = vertex.Position;
	[VertexLayout.Normal] public Vector3 Normal = vertex.Normal;
	[VertexLayout.Tangent] public Vector4 Tangent = vertex.Tangent;
	[VertexLayout.TexCoord] public Vector2 TexCoord = vertex.TexCoord;
	[VertexLayout.Color] public Color32 Color = vertex.Color;
	[VertexLayout.BlendIndices] public Color32 Bones = new( skin.Bone0, skin.Bone1, skin.Bone2, skin.Bone3 );
	[VertexLayout.BlendWeight] public Color32 Weights = new( skin.Weight0, skin.Weight1, skin.Weight2, skin.Weight3 );
}

/// <summary>One surface of a model, ready to upload. What it looks like is up to each game.</summary>
abstract class MeshPiece
{
	public ModelVertex[] Vertices { get; init; }
	/// <summary>Null when the model has no skeleton.</summary>
	public VertexSkin[] Skins { get; init; }
	/// <summary>Where each vertex is in a picture of the light. Only parts of a level have one.</summary>
	public Vector2[] Sheet { get; init; }
	public int[] Indices { get; init; }
	public BBox Bounds { get; init; }

	protected static BBox BoundsOf( ModelVertex[] vertices )
	{
		var bounds = new BBox( vertices[0].Position, vertices[0].Position );
		foreach ( var vertex in vertices ) bounds = bounds.AddPoint( vertex.Position );
		return bounds;
	}

	public Mesh ToMesh( Material material )
	{
		var mesh = new Mesh( material );
		if ( Skins is not null )
		{
			var bound = new SkinnedVertex[Vertices.Length];
			for ( int i = 0; i < bound.Length; i++ ) bound[i] = new( Vertices[i], Skins[i] );
			mesh.CreateVertexBuffer<SkinnedVertex>( bound.Length, bound.AsSpan() );
		}
		else if ( Sheet is not null )
		{
			var lit = new LitVertex[Vertices.Length];
			for ( int i = 0; i < lit.Length; i++ ) lit[i] = new( Vertices[i], Sheet[i] );
			mesh.CreateVertexBuffer<LitVertex>( lit.Length, lit.AsSpan() );
		}
		else mesh.CreateVertexBuffer<ModelVertex>( Vertices.Length, Vertices.AsSpan() );
		mesh.CreateIndexBuffer( Indices.Length, Indices.AsSpan() );
		mesh.Bounds = Bounds;
		return mesh;
	}
}
