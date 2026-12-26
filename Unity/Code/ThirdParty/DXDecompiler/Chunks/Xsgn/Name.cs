using DXDecompiler.Chunks.Shex;

namespace DXDecompiler.Chunks.Xsgn
{
	/// <summary>
	/// Values that identify shader parameters that use system-value semantics.
	/// Based on D3D_NAME. This is similar to, but different from, <see cref="SystemValueName"/>
	/// </summary>
	public enum Name
	{
		[DxbcDescription("NONE")]
		Undefined = 0,

		[DxbcDescription("POS")]
		Position = 1,

		[DxbcDescription("CLIPDST")]
		ClipDistance = 2,

		[DxbcDescription("CULLDST")]
		CullDistance = 3,

		[DxbcDescription("RTINDEX")]
		RenderTargetArrayIndex = 4,

		[DxbcDescription("VPINDEX")]
		ViewportArrayIndex = 5,

		[DxbcDescription("VERTID")]
		VertexID = 6,

		[DxbcDescription("PRIMID")]
		PrimitiveID = 7,

		[DxbcDescription("INSTID")]
		InstanceID = 8,

		[DxbcDescription("FFACE")]
		IsFrontFace = 9,

		[DxbcDescription("SAMPLE")]
		SampleIndex = 10,

		[DxbcDescription("QUADEDGE")]
		FinalQuadEdgeTessFactor = 11,

		[DxbcDescription("QUADINT")]
		FinalQuadInsideTessFactor = 12,

		[DxbcDescription("TRIEDGE")]
		FinalTriEdgeTessFactor = 13,

		[DxbcDescription("TRIINT")]
		FinalTriInsideTessFactor = 14,

		[DxbcDescription("LINEDET")]
		FinalLineDetailTessFactor = 15,

		[DxbcDescription("LINEDEN")]
		FinalLineDensityTessFactor = 16,

		[DxbcDescription("BARYCEN")]
		Barycentrics = 23,

		[DxbcDescription("SHDINGRATE")]
		ShadingRate = 24,

		[DxbcDescription("CULLPRIM")]
		CullPrimitive = 25,

		[DxbcDescription("TARGET")]
		Target = 64,

		[DxbcDescription("DEPTH")]
		Depth = 65,

		[DxbcDescription("COVERAGE")]
		Coverage = 66,

		[DxbcDescription("DEPTHGE")]
		DepthGreaterEqual = 67,

		[DxbcDescription("DEPTHLE")]
		DepthLessEqual = 68,

		[DxbcDescription("STENCILREF")]
		StencilRef = 69,

		[DxbcDescription("INNERCOVERAGE")]
		InnerCoverage = 70,

	}
}