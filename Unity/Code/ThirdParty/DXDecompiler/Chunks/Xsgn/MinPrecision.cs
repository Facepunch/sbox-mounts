namespace DXDecompiler.Chunks.Xsgn
{
	public enum MinPrecision
	{
		None = 0,
		[DxbcDescription("min16f")]
		Min16f = 1,
		[DxbcDescription("min2_8f")]
		Min10f = 2,
		[DxbcDescription("min12i")]
		Min12i = 3,
		[DxbcDescription("min16i")]
		Min16i = 4,
		[DxbcDescription("min16u")]
		Min16u = 5

	}
}
