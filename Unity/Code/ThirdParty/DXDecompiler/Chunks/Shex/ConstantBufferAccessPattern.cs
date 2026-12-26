namespace DXDecompiler.Chunks.Shex
{
	public enum ConstantBufferAccessPattern
	{
		[DxbcDescription("immediateIndexed")]
		ImmediateIndexed = 0,

		[DxbcDescription("dynamicIndexed")]
		DynamicIndexed = 1
	}
}