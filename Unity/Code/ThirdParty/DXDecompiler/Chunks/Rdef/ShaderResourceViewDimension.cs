namespace DXDecompiler.Chunks.Rdef
{
	/// <summary>
	/// Very similar to Shader.ResourceDimension, but this one is used within the RDEF (Resource Definition) chunk.
	/// The multi-sampled values are different from ResourceDimension.
	/// Based on D3D_SRV_DIMENSION
	/// </summary>
	public enum ShaderResourceViewDimension
	{
		/// <summary>
		/// The type is unknown.
		/// </summary>
		[DxbcDescription("NA")]
		Unknown = 0,

		/// <summary>
		/// The resource is a buffer.
		/// </summary>
		[DxbcDescription("buf")]
		Buffer = 1,

		/// <summary>
		/// The resource is a 1D texture.
		/// </summary>
		[DxbcDescription("1d")]
		Texture1D = 2,

		/// <summary>
		/// The resource is an array of 1D textures.
		/// </summary>
		[DxbcDescription("1darray")]
		Texture1DArray = 3,

		/// <summary>
		/// The resource is a 2D texture.
		/// </summary>
		[DxbcDescription("2d")]
		Texture2D = 4,

		/// <summary>
		/// The resource is an array of 2D textures.
		/// </summary>
		[DxbcDescription("2darray")]
		Texture2DArray = 5,

		/// <summary>
		/// The resource is a multisampling 2D texture.
		/// </summary>
		[DxbcDescription("2dMS")]
		Texture2DMultiSampled = 6,

		/// <summary>
		/// The resource is an array of multisampling 2D textures.
		/// </summary>
		[DxbcDescription("2darrayMS")]
		Texture2DMultiSampledArray = 7,

		/// <summary>
		/// The resource is a 3D texture.
		/// </summary>
		[DxbcDescription("3d")]
		Texture3D = 8,

		/// <summary>
		/// The resource is a cube texture.
		/// </summary>
		[DxbcDescription("cube")]
		TextureCube = 9,

		/// <summary>
		/// The resource is an array of cube textures.
		/// </summary>
		[DxbcDescription("cubearray")]
		TextureCubeArray = 10,

		/// <summary>
		/// The resource is a raw buffer.
		/// </summary>
		ExtendedBuffer = 11
	}
}