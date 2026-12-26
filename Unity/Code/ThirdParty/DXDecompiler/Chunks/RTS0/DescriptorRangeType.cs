namespace DXDecompiler.Chunks.RTS0
{
	/// <summary>
	/// Describes the type of root descritor range
	/// Based on D3D12_DESCRIPTOR_RANGE_TYPE.
	/// </summary>
	public enum DescriptorRangeType
	{
		[DxbcDescription("SRV")]
		Srv,
		[DxbcDescription("UAV")]
		Uav,
		[DxbcDescription("CBV")]
		Cbv,
		[DxbcDescription("Sampler")]
		Sampler
	}
}