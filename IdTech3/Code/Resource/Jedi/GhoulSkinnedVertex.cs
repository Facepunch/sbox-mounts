
using System.Runtime.InteropServices;

namespace IdTech3.jedi;

[StructLayout( LayoutKind.Sequential )]
internal struct GhoulSkinnedVertex
{
	public Vector3 Position, Normal;
	public Vector4 Tangent;
	public Vector2 UV;
	public Color32 Color, BoneIndices, BoneWeights;
	public static readonly VertexAttribute[] Layout = [new( VertexAttributeType.Position, VertexAttributeFormat.Float32, 3 ), new( VertexAttributeType.Normal, VertexAttributeFormat.Float32, 3 ), new( VertexAttributeType.Tangent, VertexAttributeFormat.Float32, 4 ), new( VertexAttributeType.TexCoord, VertexAttributeFormat.Float32, 2 ), new( VertexAttributeType.Color, VertexAttributeFormat.UInt8, 4 ), new( VertexAttributeType.BlendIndices, VertexAttributeFormat.UInt8, 4 ), new( VertexAttributeType.BlendWeights, VertexAttributeFormat.UInt8, 4 )];
}
