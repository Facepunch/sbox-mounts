namespace DXDecompiler.Chunks.Common
{
	/// <summary>
	/// Based on D3D12_DEPTH_WRITE_MASK
	/// </summary>
	public enum DepthWriteMask
	{
		[DxbcDescription("ZERO")]
		Zero = 0,
		[DxbcDescription("ALL")]
		All = 1
	}
}
