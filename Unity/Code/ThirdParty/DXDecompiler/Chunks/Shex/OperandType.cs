namespace DXDecompiler.Chunks.Shex
{
	public enum OperandType
	{
		/// <summary>
		/// Temporary Register File
		/// </summary>
		[DxbcDescription("r")]
		Temp = 0,

		/// <summary>
		/// General Input Register File
		/// </summary>
		[DxbcDescription("v")]
		Input = 1,

		/// <summary>
		/// General Output Register File
		/// </summary>
		[DxbcDescription("o")]
		Output = 2,

		/// <summary>
		/// Temporary Register File (indexable)
		/// </summary>
		[DxbcDescription("x")]
		IndexableTemp = 3,

		/// <summary>
		/// 32bit/component immediate value(s)
		/// // If for example, operand token bits
		/// [01:00]==OPERAND_4_COMPONENT,
		/// this means that the operand type:
		/// OPERAND_TYPE_IMMEDIATE32
		/// results in 4 additional 32bit
		/// DWORDS present for the operand.
		/// </summary>
		Immediate32 = 4,

		/// <summary>
		/// // 64bit/comp.imm.val(s)HI:LO
		/// </summary>
		Immediate64 = 5,

		/// <summary>
		/// Reference to sampler state
		/// </summary>
		[DxbcDescription("s")]
		Sampler = 6,

		/// <summary>
		/// Reference to memory resource (e.g. texture)
		/// </summary>
		[DxbcDescription("t")]
		Resource = 7,

		/// <summary>
		/// Reference to constant buffer
		/// </summary>
		[DxbcDescription("cb")]
		ConstantBuffer = 8,

		/// <summary>
		/// Reference to immediate constant buffer
		/// </summary>
		[DxbcDescription("icb")]
		ImmediateConstantBuffer = 9,

		/// <summary>
		/// Label
		/// </summary>
		[DxbcDescription("label")]
		Label = 10,

		/// <summary>
		/// Input primitive ID
		/// </summary>
		[DxbcDescription("vPrim")]
		InputPrimitiveID = 11,

		/// <summary>
		/// Output Depth
		/// </summary>
		[DxbcDescription("oDepth")]
		OutputDepth = 12,

		/// <summary>
		/// Null register, used to discard results of operations
		/// </summary>
		[DxbcDescription("null")]
		Null = 13,

		// Below are operands new in DX 10.1

		/// <summary>
		/// DX10.1 Rasterizer register, used to denote the depth/stencil and render target resources
		/// </summary>
		[DxbcDescription("rasterizer")]
		Rasterizer = 14,

		/// <summary>
		/// DX10.1 PS output MSAA coverage mask (scalar)
		/// </summary>
		[DxbcDescription("oMask")]
		OutputCoverageMask = 15,

		// Below Are operands new in DX 11

		/// <summary>
		/// Reference to GS stream output resource
		/// </summary>
		[DxbcDescription("m")]
		Stream = 16,

		/// <summary>
		/// Reference to a function definition
		/// </summary>
		[DxbcDescription("fb")]
		FunctionBody = 17,

		/// <summary>
		/// Reference to a set of functions used by a class
		/// </summary>
		FunctionTable = 18,

		/// <summary>
		/// Reference to an interface
		/// </summary>
		Interface = 19,

		/// <summary>
		/// Reference to an input parameter to a function
		/// </summary>
		FunctionInput = 20,

		/// <summary>
		/// Reference to an output parameter to a function
		/// </summary>
		FunctionOutput = 21,

		/// <summary>
		/// HS Control Point phase input saying which output control point ID this is
		/// </summary>
		[DxbcDescription("vOutputControlPointID")]
		OutputControlPointID = 22,

		/// <summary>
		/// HS Fork Phase input instance ID
		/// </summary>
		[DxbcDescription("vForkInstanceID")]
		InputForkInstanceID = 23,

		/// <summary>
		/// HS Join Phase input instance ID
		/// </summary>
		InputJoinInstanceID = 24,

		/// <summary>
		/// HS Fork+Join, DS phase input control points (array of them)
		/// </summary>
		[DxbcDescription("vicp")]
		InputControlPoint = 25,

		/// <summary>
		/// HS Fork+Join phase output control points (array of them)
		/// </summary>
		OutputControlPoint = 26,

		/// <summary>
		/// DS+HSJoin Input Patch Constants (array of them)
		/// </summary>
		[DxbcDescription("vpc")]
		InputPatchConstant = 27,

		/// <summary>
		/// DS Input Domain point
		/// </summary>
		[DxbcDescription("vDomain")]
		InputDomainPoint = 28,

		/// <summary>
		/// Reference to an interface this pointer
		/// </summary>
		[DxbcDescription("this")]
		ThisPointer = 29,

		/// <summary>
		/// Reference to UAV u#
		/// </summary>
		[DxbcDescription("u")]
		UnorderedAccessView = 30,

		/// <summary>
		/// Reference to Thread Group Shared Memory g#
		/// </summary>
		[DxbcDescription("g")]
		ThreadGroupSharedMemory = 31,

		/// <summary>
		/// Compute Shader Thread ID
		/// </summary>
		[DxbcDescription("vThreadID")]
		InputThreadID = 32,

		/// <summary>
		/// Compute Shader Thread Group ID
		/// </summary>
		[DxbcDescription("vThreadGroupID")]
		InputThreadGroupID = 33,

		/// <summary>
		/// Compute Shader Thread ID In Thread Group
		/// </summary>
		[DxbcDescription("vThreadIDInGroup")]
		InputThreadIDInGroup = 34,

		/// <summary>
		/// Pixel shader coverage mask input
		/// </summary>
		[DxbcDescription("vCoverage")]
		InputCoverageMask = 35,

		/// <summary>
		/// Compute Shader Thread ID In Group Flattened to a 1D value.
		/// </summary>
		[DxbcDescription("vThreadIDInGroupFlattened")]
		InputThreadIDInGroupFlattened = 36,

		/// <summary>
		/// Input GS instance ID
		/// </summary>
		[DxbcDescription("vGSInstanceID")]
		InputGSInstanceID = 37,

		/// <summary>
		/// Output Depth, forced to be greater than or equal than current depth
		/// </summary>
		[DxbcDescription("oDepthGE")]
		OutputDepthGreaterEqual = 38,

		/// <summary>
		/// Output Depth, forced to be less than or equal to current depth
		/// </summary>
		[DxbcDescription("oDepthLE")]
		OutputDepthLessEqual = 39,

		/// <summary>
		/// Cycle counter
		/// </summary>
		CycleCounter = 40,

		/// <summary>
		/// Stencil Ref
		/// </summary>
		[DxbcDescription("oStencilRef")]
		StencilRef = 41,

		/// <summary>
		/// InnerCoverage
		/// </summary>
		[DxbcDescription("vInnerCoverage")]
		InnerCoverage = 42
	}
}