using System;

namespace DXDecompiler.Chunks.RTS0
{
	/// <summary>
	/// Flags for the main root signature
	/// Based on D3D12_ROOT_SIGNATURE_FLAGS.
	/// </summary>
	[Flags]
	public enum RootSignatureFlags
	{
		[DxbcDescription("NONE")]
		None = 0,
		[DxbcDescription("ALLOW_INPUT_ASSEMBLER_INPUT_LAYOUT")]
		AllowInputAssemblerInputLayout = 0x1,
		[DxbcDescription("DENY_VERTEX_SHADER_ROOT_ACCESS")]
		DenyVertexShaderRootAccess = 0x2,
		[DxbcDescription("DENY_HULL_SHADER_ROOT_ACCESS")]
		DenyHUllShaderRootAccess = 0x4,
		[DxbcDescription("DENY_DOMAIN_SHADER_ROOT_ACCESS")]
		DenyDomainShaderRootAccess = 0x8,
		[DxbcDescription("DENY_GEOMETRY_SHADER_ROOT_ACCESS")]
		DenyGeometryShaderRootAccess = 0x10,
		[DxbcDescription("DENY_PIXEL_SHADER_ROOT_ACCESS")]
		DenyPixelShaderRootAccess = 0x20,
		[DxbcDescription("ALLOW_STREAM_OUTPUT")]
		AllowStreamOutput = 0x40,
		[DxbcDescription("LOCAL_ROOT_SIGNATURE")]
		LocalRootSignature = 0x80
	}
}
