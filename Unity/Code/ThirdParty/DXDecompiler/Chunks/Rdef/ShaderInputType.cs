namespace DXDecompiler.Chunks.Rdef
{
	/// <summary>
	/// Based on _D3D_SHADER_INPUT_TYPE
	/// </summary>
	public enum ShaderInputType
	{
		[DxbcDescription("cbuffer")]
		CBuffer = 0,

		[DxbcDescription("tbuffer")]
		TBuffer = 1,

		[DxbcDescription("texture")]
		Texture = 2,

		[DxbcDescription("sampler")]
		Sampler = 3,

		[DxbcDescription("UAV")]
		UavRwTyped = 4,

		[DxbcDescription("texture")]
		Structured = 5,

		[DxbcDescription("UAV")]
		UavRwStructured = 6,

		[DxbcDescription("texture")]
		ByteAddress = 7,

		[DxbcDescription("UAV")]
		UavRwByteAddress = 8,

		[DxbcDescription("UAV")]
		UavAppendStructured = 9,

		[DxbcDescription("UAV")]
		UavConsumeStructured = 10,

		[DxbcDescription("UAV")]
		UavRwStructuredWithCounter = 11
	}
}