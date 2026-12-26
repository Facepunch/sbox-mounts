namespace DXDecompiler.Chunks.RTS0
{
	/// <summary>
	/// Describes the type of Root Parameter
	/// Based on D3D12_ROOT_PARAMETER_TYPE.
	/// </summary>
	public enum RootParameterType
	{
		[DxbcDescription("DescriptorTable")]
		DescriptorTable,
		[DxbcDescription("RootConstants")]
		_32BitConstants,
		[DxbcDescription("CBV")]
		Cbv,
		[DxbcDescription("SRV")]
		Srv,
		[DxbcDescription("UAV")]
		Uav
	}
}
