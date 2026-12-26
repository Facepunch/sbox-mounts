namespace DXDecompiler.Chunks.Shex
{
	public enum UnorderedAccessViewCoherency
	{
		LocallyCoherent = 0,
		[DxbcDescription("glc")]
		GloballyCoherent = 1
	}
}