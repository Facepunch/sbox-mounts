namespace DXDecompiler.Chunks.Common
{
	/// <summary>
	/// Based on D3D12_BLEND_OP
	/// </summary>
	public enum BlendOp
	{
		[DxbcDescription("ADD")]
		Add = 1,
		[DxbcDescription("SUBTRACT")]
		Subtract = 2,
		[DxbcDescription("REV_SUBTRACT")]
		RevSubtract = 3,
		[DxbcDescription("MIN")]
		Min = 4,
		[DxbcDescription("MAX")]
		Max = 5
	}
}
