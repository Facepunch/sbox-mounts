using System.Runtime.InteropServices;

namespace EvolutionEngine;

/// <summary>A vertex of a model that is built with a skeleton.</summary>
[StructLayout( LayoutKind.Sequential, Pack = 1 )]
internal struct SkinVertex
{
	[VertexLayout.Position]
	public Vector3 Position;
	[VertexLayout.Normal]
	public Vector3 Normal;
	[VertexLayout.Tangent]
	public Vector4 Tangent;
	[VertexLayout.TexCoord]
	public Vector2 TexCoord;
	[VertexLayout.BlendIndices]
	public Color32 BlendIndices;
	[VertexLayout.BlendWeight]
	public Color32 BlendWeights;
}
