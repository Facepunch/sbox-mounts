namespace DXDecompiler.Chunks.Common
{
	/// <summary>
	/// Based on D3D12_STENCIL_OP
	/// </summary>
	public enum StencilOp
	{
		[DxbcDescription("KEEP")]
		Keep = 1,
		[DxbcDescription("ZERO")]
		Zero = 2,
		[DxbcDescription("REPLACE")]
		Replace = 3,
		[DxbcDescription("INCR_STAT")]
		IncrStat = 4,
		[DxbcDescription("DECR_STAT")]
		DecrStat = 5,
		[DxbcDescription("INVERT")]
		Invert = 6,
		[DxbcDescription("INCR")]
		Incr = 7,
		[DxbcDescription("DECR")]
		Decr = 8
	}
}
