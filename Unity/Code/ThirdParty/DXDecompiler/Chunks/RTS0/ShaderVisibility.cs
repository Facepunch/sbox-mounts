namespace DXDecompiler.Chunks.RTS0
{
	/// <summary>
	/// Root Signature parameter visibility to shader types.
	/// Based on D3D12_SHADER_VISIBILITY.
	/// </summary>
	public enum ShaderVisibility
	{
		[DxbcDescription("SHADER_VISIBILITY_ALL")]
		All = 0,
		[DxbcDescription("SHADER_VISIBILITY_VERTEX")]
		Vertex = 1,
		[DxbcDescription("SHADER_VISIBILITY_HULL")]
		Hull = 2,
		[DxbcDescription("SHADER_VISIBILITY_DOMAIN")]
		Domain = 3,
		[DxbcDescription("SHADER_VISIBILITY_GEOMETRY")]
		Geometry = 4,
		[DxbcDescription("SHADER_VISIBILITY_PIXEL")]
		Pixel = 5
	}
}