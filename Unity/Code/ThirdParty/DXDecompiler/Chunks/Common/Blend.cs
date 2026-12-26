namespace DXDecompiler.Chunks.Common
{
	/// <summary>
	/// Based on D3D12_BLEND
	/// </summary>
	public enum Blend
	{
		[DxbcDescription("ZERO")]
		Zero = 1,
		[DxbcDescription("ONE")]
		One = 2,
		[DxbcDescription("SRC_COLOR")]
		SrcColor = 3,
		[DxbcDescription("INV_SRC_COLOR")]
		InvSrcColor = 4,
		[DxbcDescription("SRC_ALPHA")]
		SrcAlpha = 5,
		[DxbcDescription("INV_SRC_ALPHA")]
		InvSrcAlpha = 6,
		[DxbcDescription("DEST_ALPHA")]
		DestAlpha = 7,
		[DxbcDescription("INV_DEST_ALPHA")]
		InvDestAlpha = 8,
		[DxbcDescription("DESC_COLOR")]
		DestColor = 9,
		[DxbcDescription("INV_DEST_COLOR")]
		InvDestColor = 10,
		[DxbcDescription("SRC_ALPHA_SAT")]
		SrcAlphaSat = 11,
		[DxbcDescription("BLEND_FACTOR")]
		BlendFactor = 14,
		[DxbcDescription("INV_BLEND_FACTOR")]
		InvBlendFactor = 15,
		[DxbcDescription("SRC_1_COLOR")]
		Src1Color = 16,
		[DxbcDescription("INV_SRC_1_COLOR")]
		InvSrc1Color = 17,
		[DxbcDescription("SRC_1_ALPHA")]
		Src1Alpha = 18,
		[DxbcDescription("INV_SRC_1_ALPHA")]
		InvSrc1Alpha = 19
	}
}
