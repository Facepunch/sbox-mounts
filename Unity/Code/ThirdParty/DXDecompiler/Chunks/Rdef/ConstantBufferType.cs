namespace DXDecompiler.Chunks.Rdef
{
	/// <summary>
	/// Indicates a constant buffer's type.
	/// Based on D3D_CBUFFER_TYPE.
	/// </summary>
	public enum ConstantBufferType
	{
		/// <summary>
		/// A buffer containing scalar constants.
		/// </summary>
		[DxbcDescription("cbuffer")]
		ConstantBuffer,

		/// <summary>
		/// A buffer containing texture data.
		/// </summary>
		[DxbcDescription("tbuffer")]
		TextureBuffer,

		/// <summary>
		/// A buffer containing interface pointers.
		/// </summary>
		[DxbcDescription("interfaces")]
		InterfacePointers,

		/// <summary>
		/// A buffer containing binding information.
		/// </summary>
		[DxbcDescription("Resource bind info for")]
		ResourceBindInformation
	}
}