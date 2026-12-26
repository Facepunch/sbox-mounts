namespace DXDecompiler.Chunks.Shex
{
	public enum SamplerMode
	{
		[DxbcDescription("mode_default")]
		Default = 0,

		[DxbcDescription("mode_comparison")]
		Comparison = 1,

		[DxbcDescription("mode_mono")]
		Mono = 2
	}
}