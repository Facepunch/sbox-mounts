namespace DXDecompiler.Chunks.RTS0
{
	/// <summary>
	/// Sampler filter type
	/// Based on D3D12_FILTER.
	/// </summary>
	public enum Filter
	{
		[DxbcDescription("FILTER_MIN_MAG_MIP_POINT", ChunkType.Rts0)]
		[DxbcDescription("MIN_MAG_MIP_POINT")]
		MinMagMipPoint = 0,
		[DxbcDescription("FILTER_MIN_MAG_POINT_MIP_LINEAR", ChunkType.Rts0)]
		[DxbcDescription("MIN_MAG_POINT_MIP_LINEAR")]
		MinMagPointMipLinear = 0x1,
		[DxbcDescription("FILTER_MIN_POINT_MAG_LINEAR_MIP_POINT", ChunkType.Rts0)]
		[DxbcDescription("MIN_POINT_MAG_LINEAR_MIP_POINT")]
		MinPointMagLinearMipPoint = 0x4,
		[DxbcDescription("FILTER_MIN_POINT_MAG_MIP_LINEAR", ChunkType.Rts0)]
		[DxbcDescription("MIN_POINT_MAG_MIP_LINEAR")]
		MinPointMagMipLinear = 0x5,
		[DxbcDescription("FILTER_MIN_LINEAR_MAG_MIP_POINT", ChunkType.Rts0)]
		[DxbcDescription("MIN_LINEAR_MAG_MIP_POINT")]
		MinLinearMagMipPoint = 0x10,
		[DxbcDescription("FILTER_MIN_LINEAR_MAG_POINT_MIP_LINEAR", ChunkType.Rts0)]
		[DxbcDescription("MIN_LINEAR_MAG_POINT_MIP_LINEAR")]
		MinLinearMagPointMipLinear = 0x11,
		[DxbcDescription("FILTER_MIN_MAG_LINEAR_MIP_POINT", ChunkType.Rts0)]
		[DxbcDescription("MIN_MAG_LINEAR_MIP_POINT")]
		MinMagLinearMipPoint = 0x14,
		[DxbcDescription("FILTER_MIN_MAG_MIP_LINEAR", ChunkType.Rts0)]
		[DxbcDescription("MIN_MAG_MIP_LINEAR")]
		MinMagMipLinear = 0x15,
		[DxbcDescription("FILTER_ANISOTROPIC", ChunkType.Rts0)]
		[DxbcDescription("ANISOTROPIC")]
		Anisotropic = 0x55,
		[DxbcDescription("FILTER_COMPARISON_MIN_MAG_MIP_POINT", ChunkType.Rts0)]
		[DxbcDescription("COMPARISON_MIN_MAG_MIP_POINT")]
		ComparisonMinMagMipPoint = 0x80,
		[DxbcDescription("FILTER_COMPARISON_MIN_MAG_POINT_MIP_LINEAR", ChunkType.Rts0)]
		[DxbcDescription("COMPARISON_MIN_MAG_POINT_MIP_LINEAR")]
		ComparisonMinMagPointMipLinear = 0x81,
		[DxbcDescription("FILTER_COMPARISON_MIN_POINT_MAG_LINEAR_MIP_POINT", ChunkType.Rts0)]
		[DxbcDescription("COMPARISON_MIN_POINT_MAG_LINEAR_MIP_POINT")]
		ComparisonMinPointMagLinearMipPoint = 0x84,
		[DxbcDescription("FILTER_COMPARISON_MIN_POINT_MAG_MIP_LINEAR", ChunkType.Rts0)]
		[DxbcDescription("COMPARISON_MIN_POINT_MAG_MIP_LINEAR")]
		ComparisonMinPointMagMipLinear = 0x85,
		[DxbcDescription("FILTER_COMPARISON_MIN_LINEAR_MAG_MIP_POINT", ChunkType.Rts0)]
		[DxbcDescription("COMPARISON_MIN_LINEAR_MAG_MIP_POINT")]
		ComparisonMinLinearMagMipPoint = 0x90,
		[DxbcDescription("FILTER_COMPARISON_MIN_LINEAR_MAG_POINT_MIP_LINEAR", ChunkType.Rts0)]
		[DxbcDescription("COMPARISON_MIN_LINEAR_MAG_POINT_MIP_LINEAR")]
		ComparisonMinLinearMagPointMipLinear = 0x91,
		[DxbcDescription("FILTER_COMPARISON_MIN_MAG_LINEAR_MIP_POINT", ChunkType.Rts0)]
		[DxbcDescription("COMPARISON_MIN_MAG_LINEAR_MIP_POINT")]
		ComparisonMinMagLinearMipPoint = 0x94,
		[DxbcDescription("FILTER_COMPARISON_MIN_MAG_MIP_LINEAR", ChunkType.Rts0)]
		[DxbcDescription("COMPARISON_MIN_MAG_MIP_LINEAR")]
		ComparisonMinMagMipLinear = 0x95,
		[DxbcDescription("FILTER_COMPARISON_ANISOTROPIC", ChunkType.Rts0)]
		[DxbcDescription("COMPARISON_ANISOTROPIC")]
		ComparisonAnisotropic = 0xd5,
		[DxbcDescription("FILTER_MINIMUM_MIN_MAG_MIP_POINT", ChunkType.Rts0)]
		[DxbcDescription("MINIMUM_MIN_MAG_MIP_POINT")]
		MinimumMinMagMipPoint = 0x100,
		[DxbcDescription("FILTER_MINIMUM_MIN_MAG_POINT_MIP_LINEAR", ChunkType.Rts0)]
		[DxbcDescription("MINIMUM_MIN_MAG_POINT_MIP_LINEAR")]
		MinimumMinMagPointMipLinear = 0x101,
		[DxbcDescription("FILTER_MINIMUM_MIN_POINT_MAG_LINEAR_MIP_POINT", ChunkType.Rts0)]
		[DxbcDescription("MINIMUM_MIN_POINT_MAG_LINEAR_MIP_POINT")]
		MinimumMinPointMagLinearMipPoint = 0x104,
		[DxbcDescription("FILTER_MINIMUM_MIN_POINT_MAG_MIP_LINEAR", ChunkType.Rts0)]
		[DxbcDescription("MINIMUM_MIN_POINT_MAG_MIP_LINEAR")]
		MinimumMinPointMagMipLinear = 0x105,
		[DxbcDescription("FILTER_MINIMUM_MIN_LINEAR_MAG_MIP_POINT", ChunkType.Rts0)]
		[DxbcDescription("MINIMUM_MIN_LINEAR_MAG_MIP_POINT")]
		MinimumMinLinearMagMipPoint = 0x110,
		[DxbcDescription("FILTER_MINIMUM_MIN_LINEAR_MAG_POINT_MIP_LINEAR", ChunkType.Rts0)]
		[DxbcDescription("MINIMUM_MIN_LINEAR_MAG_POINT_MIP_LINEAR")]
		MinimumMinLinearMagPointMipLinear = 0x111,
		[DxbcDescription("FILTER_MINIMUM_MIN_MAG_LINEAR_MIP_POINT", ChunkType.Rts0)]
		[DxbcDescription("MINIMUM_MIN_MAG_LINEAR_MIP_POINT")]
		MinimumMinMagLinearMipPoint = 0x114,
		[DxbcDescription("FILTER_MINIMUM_MIN_MAG_MIP_LINEAR", ChunkType.Rts0)]
		[DxbcDescription("MINIMUM_MIN_MAG_MIP_LINEAR")]
		MinimumMinMagMipLinear = 0x115,
		[DxbcDescription("FILTER_MINIMUM_ANISOTROPIC", ChunkType.Rts0)]
		[DxbcDescription("MINIMUM_ANISOTROPIC")]
		MinimumAnisotropic = 0x155,
		[DxbcDescription("FILTER_MAXIMUM_MIN_MAG_MIP_POINT", ChunkType.Rts0)]
		[DxbcDescription("MAXIMUM_MIN_MAG_MIP_POINT")]
		MaximumMinMagMipPoint = 0x180,
		[DxbcDescription("FILTER_MAXIMUM_MIN_MAG_POINT_MIP_LINEAR", ChunkType.Rts0)]
		[DxbcDescription("MAXIMUM_MIN_MAG_POINT_MIP_LINEAR")]
		MaximumMinMagPointMipLinear = 0x181,
		[DxbcDescription("FILTER_MAXIMUM_MIN_POINT_MAG_LINEAR_MIP_POINT", ChunkType.Rts0)]
		[DxbcDescription("MAXIMUM_MIN_POINT_MAG_LINEAR_MIP_POINT")]
		MaximumMinPointMagLinearMipPoint = 0x184,
		[DxbcDescription("FILTER_MAXIMUM_MIN_POINT_MAG_MIP_LINEAR", ChunkType.Rts0)]
		[DxbcDescription("MAXIMUM_MIN_POINT_MAG_MIP_LINEAR")]
		MaximumMinPointMagMipLinear = 0x185,
		[DxbcDescription("FILTER_MAXIMUM_MIN_LINEAR_MAG_MIP_POINT", ChunkType.Rts0)]
		[DxbcDescription("MAXIMUM_MIN_LINEAR_MAG_MIP_POINT")]
		MaximumMinLinearMagMipPoint = 0x190,
		[DxbcDescription("FILTER_MAXIMUM_MIN_LINEAR_MAG_POINT_MIP_LINEAR", ChunkType.Rts0)]
		[DxbcDescription("MAXIMUM_MIN_LINEAR_MAG_POINT_MIP_LINEAR")]
		MaximumMinLinearMagPointMipLinear = 0x191,
		[DxbcDescription("FILTER_MAXIMUM_MIN_MAG_LINEAR_MIP_POINT", ChunkType.Rts0)]
		[DxbcDescription("MAXIMUM_MIN_MAG_LINEAR_MIP_POINT")]
		MaximumMinMagLinearMipPoint = 0x194,
		[DxbcDescription("FILTER_MAXIMUM_MIN_MAG_MIP_LINEAR", ChunkType.Rts0)]
		[DxbcDescription("MAXIMUM_MIN_MAG_MIP_LINEAR")]
		MaximumMinMagMipLinear = 0x195,
		[DxbcDescription("FILTER_MAXIMUM_ANISOTROPIC", ChunkType.Rts0)]
		[DxbcDescription("MAXIMUM_ANISOTROPIC")]
		MaximumAnisotropic = 0x1d5
	}
}
