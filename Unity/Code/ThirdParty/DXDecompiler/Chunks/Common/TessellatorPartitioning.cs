namespace DXDecompiler.Chunks.Common
{
	public enum TessellatorPartitioning
	{
		Undefined = 0,

		[DxbcDescription("partitioning_integer", ChunkType.Shex)]
		Integer = 1,

		[DxbcDescription("partitioning_pow2", ChunkType.Shex)]
		[DxbcDescription("Integer Power of 2", ChunkType.Stat)]
		Pow2 = 2,

		[DxbcDescription("partitioning_fractional_odd", ChunkType.Shex)]
		[DxbcDescription("Odd Fractional", ChunkType.Stat)]
		FractionalOdd = 3,

		[DxbcDescription("partitioning_fractional_even", ChunkType.Shex)]
		[DxbcDescription("Even Fractional", ChunkType.Stat)]
		FractionalEven = 4
	}
}