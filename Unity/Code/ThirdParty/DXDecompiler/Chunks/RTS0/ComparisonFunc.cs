namespace DXDecompiler.Chunks.RTS0
{
	/// <summary>
	/// The comparison function used by a root descriptor sampler.
	/// Based on D3D12_COMPARISON_FUNC.
	/// </summary>
	public enum ComparisonFunc
	{
		[DxbcDescription("COMPARISON_NEVER", ChunkType.Rts0)]
		[DxbcDescription("NEVER")]
		Never = 1,
		[DxbcDescription("COMPARISON_LESS", ChunkType.Rts0)]
		[DxbcDescription("LESS")]
		Less = 2,
		[DxbcDescription("COMPARISON_EQUAL", ChunkType.Rts0)]
		[DxbcDescription("EQUAL")]
		Equal = 3,
		[DxbcDescription("COMPARISON_LESS_EQUAL", ChunkType.Rts0)]
		[DxbcDescription("LESS_EQUAL")]
		LessEqual = 4,
		[DxbcDescription("COMPARISON_GREATER", ChunkType.Rts0)]
		[DxbcDescription("GREATER")]
		Greater = 5,
		[DxbcDescription("COMPARISON_NOT_EQUAL", ChunkType.Rts0)]
		[DxbcDescription("NOT_EQUAL")]
		NotEqual = 6,
		[DxbcDescription("COMPARISON_GREATER_EQUAL", ChunkType.Rts0)]
		[DxbcDescription("GREATER_EQUAL")]
		GreaterEqual = 7,
		[DxbcDescription("COMPARISON_ALWAYS", ChunkType.Rts0)]
		[DxbcDescription("ALWAYS")]
		Always = 8
	}
}
