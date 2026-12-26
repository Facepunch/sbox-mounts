namespace DXDecompiler.Chunks.Xsgn
{
	public enum RegisterComponentType
	{
		Unknown = 0,

		[DxbcDescription("uint")]
		UInt32 = 1,

		[DxbcDescription("int")]
		SInt32 = 2,

		[DxbcDescription("float")]
		Float32 = 3,

		[DxbcDescription("uint16")]
		UInt16 = 4,

		[DxbcDescription("int16")]
		SInt16 = 5,

		[DxbcDescription("fp16")]
		Float16 = 6,

		[DxbcDescription("uint64")]
		UInt64 = 7,

		[DxbcDescription("int64")]
		SInt64 = 8,

		[DxbcDescription("double")]
		Float64 = 9,
	}
}