using System;

namespace DXDecompiler.Chunks.Shex
{
	[Flags]
	public enum GlobalFlags
	{
		/// <summary>
		/// Refactoring allowed if bit set.
		/// </summary>
		[DxbcDescription("refactoringAllowed")]
		RefactoringAllowed = 1,

		/// <summary>
		/// Enable double precision float ops.
		/// </summary>
		[DxbcDescription("enableDoublePrecisionFloatOps")]
		EnableDoublePrecisionFloatOps = 2,

		/// <summary>
		/// Force early depth-stencil test.
		/// </summary>
		[DxbcDescription("forceEarlyDepthStencil")]
		ForceEarlyDepthStencilTest = 4,

		/// <summary>
		/// Enable RAW and structured buffers in non-CS 4.x shaders.
		/// </summary>
		[DxbcDescription("enableRawAndStructuredBuffers")]
		EnableRawAndStructuredBuffersInNonCsShaders = 8,

		/// <summary>
		/// Skip optimizations of shader IL when translating to native code
		/// </summary>
		[DxbcDescription("skipOptimization")]
		SkipOptimizationsOfShaderIl = 16,

		/// <summary>
		/// Enable minimum-precision data types
		/// </summary>
		[DxbcDescription("enableMinimumPrecision")]
		EnableMinimumPrecisionDataTypes = 32,

		/// <summary>
		/// Enable 11.1 double-precision floating-point instruction extensions
		/// </summary>
		[DxbcDescription("enable11_1DoubleExtensions")]
		Enable11_1DoublePrecisionInstructionExtensions = 64,

		/// <summary>
		/// Enable 11.1 non-double instruction extensions
		/// </summary>
		[DxbcDescription("enable11_1ShaderExtensions")]
		Enable11_1NonDoubleInstructionExtensions = 128,
	}
}