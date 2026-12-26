namespace DXDecompiler.Chunks.Shex
{
	public enum SystemValueName
	{
		[DxbcDescription("NONE")]
		Undefined = 0,

		[DxbcDescription("position")]
		Position = 1,

		[DxbcDescription("clip_distance")]
		ClipDistance = 2,

		[DxbcDescription("cull_distance")]
		CullDistance = 3,

		[DxbcDescription("rendertarget_array_index")]
		RenderTargetArrayIndex = 4,

		[DxbcDescription("viewport_array_index")]
		ViewportArrayIndex = 5,

		[DxbcDescription("vertex_id")]
		VertexID = 6,

		[DxbcDescription("primitive_id")]
		PrimitiveID = 7,

		[DxbcDescription("instance_id")]
		InstanceID = 8,

		[DxbcDescription("is_front_face")]
		IsFrontFace = 9,

		[DxbcDescription("sampleIndex")]
		SampleIndex = 10,

		// The following are added for D3D11

		[DxbcDescription("finalQuadUeq0EdgeTessFactor")]
		FinalQuadUEq0EdgeTessFactor = 11,

		[DxbcDescription("finalQuadVeq0EdgeTessFactor")]
		FinalQuadVEq0EdgeTessFactor = 12,

		[DxbcDescription("finalQuadUeq1EdgeTessFactor")]
		FinalQuadUEq1EdgeTessFactor = 13,

		[DxbcDescription("finalQuadVeq1EdgeTessFactor")]
		FinalQuadVEq1EdgeTessFactor = 14,

		[DxbcDescription("finalQuadUInsideTessFactor")]
		FinalQuadUInsideTessFactor = 15,

		[DxbcDescription("finalQuadVInsideTessFactor")]
		FinalQuadVInsideTessFactor = 16,

		[DxbcDescription("finalTriUeq0EdgeTessFactor")]
		FinalTriUEq0EdgeTessFactor = 17,

		[DxbcDescription("finalTriVeq0EdgeTessFactor")]
		FinalTriVEq0EdgeTessFactor = 18,

		[DxbcDescription("finalTriWeq0EdgeTessFactor")]
		FinalTriWEq0EdgeTessFactor = 19,

		[DxbcDescription("finalTriInsideTessFactor")]
		FinalTriInsideTessFactor = 20,

		[DxbcDescription("finalLineDetailTessFactor")]
		FinalLineDetailTessFactor = 21,

		[DxbcDescription("finalLineDensityTessFactor")]
		FinalLineDensityTessFactor = 22,

		// The following are added for D3D12

		[DxbcDescription("barycentrics")]
		Barycentrics = 23,

		[DxbcDescription("shadingrate")]
		Shadingrate = 24,
	}
}