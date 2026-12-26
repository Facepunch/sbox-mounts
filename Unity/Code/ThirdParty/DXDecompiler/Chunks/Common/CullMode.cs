namespace DXDecompiler.Chunks.Common
{
	public enum CullMode
	{
		[DxbcDescription("NONE")]
		None = 1,
		[DxbcDescription("FRONT")]
		Front = 2,
		[DxbcDescription("BACK")]
		Back = 3
	}
}
