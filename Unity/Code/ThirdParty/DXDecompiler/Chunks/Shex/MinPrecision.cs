namespace DXDecompiler.Chunks.Shex
{
	public enum OperandMinPrecision
	{
		[DxbcDescription("")]
		Default = 0,
		[DxbcDescription("{min16f}")]
		Float16 = 1,
		[DxbcDescription("{min2_8f}")]
		Float12 = 2,
		[DxbcDescription("{min16i}")]
		SInt16 = 4,
		[DxbcDescription("{min16u}")]
		Uint16 = 5,
	}
}