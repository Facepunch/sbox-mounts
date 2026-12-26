namespace DXDecompiler.Chunks.RTS0
{
	/// <summary>
	/// Root Signature Static Sampler Texture Address Mode
	/// Based on D3D12_TEXTURE_ADDRESS_MODE.
	/// </summary>
	public enum TextureAddressMode
	{
		[DxbcDescription("TEXTURE_ADDRESS_WRAP", ChunkType.Rts0)]
		[DxbcDescription("WRAP")]
		Wrap = 1,
		[DxbcDescription("TEXTURE_ADDRESS_MIRROR", ChunkType.Rts0)]
		[DxbcDescription("MIRROR")]
		Mirror = 2,
		[DxbcDescription("TEXTURE_ADDRESS_CLAMP", ChunkType.Rts0)]
		[DxbcDescription("CLAMP")]
		Clamp = 3,
		[DxbcDescription("TEXTURE_ADDRESS_BORDER", ChunkType.Rts0)]
		[DxbcDescription("BORDER")]
		Border = 4,
		[DxbcDescription("TEXTURE_ADDRESS_MIRROR_ONCE", ChunkType.Rts0)]
		[DxbcDescription("MIRROR_ONCE")]
		MirrorOnce = 5
	}
}
