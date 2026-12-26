namespace DXDecompiler.Chunks.Common
{
	public enum ResourceReturnType
	{
		[DxbcDescription("NA")]
		NotApplicable = 0,

		/// <summary>
		/// Return type is an unsigned integer value normalized to a value between 0 and 1.
		/// </summary>
		[DxbcDescription("unorm")]
		UNorm = 1,

		/// <summary>
		/// Return type is a signed integer value normalized to a value between -1 and 1.
		/// </summary>
		[DxbcDescription("snorm")]
		SNorm = 2,

		/// <summary>
		/// Return type is a signed integer.
		/// </summary>
		[DxbcDescription("sint")]
		SInt = 3,

		/// <summary>
		/// Return type is an unsigned integer.
		/// </summary>
		[DxbcDescription("uint")]
		UInt = 4,

		[DxbcDescription("float")]
		Float = 5,

		/// <summary>
		/// Return type is unknown.
		/// </summary>
		[DxbcDescription("mixed")]
		Mixed = 6,

		/// <summary>
		/// Return type is a double-precision value.
		/// </summary>
		[DxbcDescription("double")]
		Double = 7,

		/// <summary>
		/// Return type is a multiple-dword type, such as a double or uint64, and the component is continued from the 
		/// previous component that was declared. The first component represents the lower bits.
		/// </summary>
		[DxbcDescription("<continued>")]
		Continued = 8,
		[DxbcDescription("<unused>")]
		Unused
	}
}