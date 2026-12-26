namespace DXDecompiler.Chunks.Shex
{
	public enum InterpolationMode
	{
		Undefined = 0,

		[DxbcDescription("constant")]
		Constant = 1,

		[DxbcDescription("linear")]
		Linear = 2,

		[DxbcDescription("linear centroid")]
		LinearCentroid = 3,

		[DxbcDescription("linear noperspective")]
		LinearNoPerspective = 4,

		[DxbcDescription("linear noperspective centroid")]
		LinearNoPerspectiveCentroid = 5,

		// Following are new in DX10.1

		[DxbcDescription("linear sample")]
		LinearSample = 6,
		[DxbcDescription("linear noperspective sample")]
		LinearNoPerspectiveSample = 7
	}
}