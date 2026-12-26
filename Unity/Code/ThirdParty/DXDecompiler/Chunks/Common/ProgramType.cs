namespace DXDecompiler.Chunks.Common
{
	public enum ProgramType : ushort
	{
		[DxbcDescription("ps")]
		PixelShader = 0,

		[DxbcDescription("vs")]
		VertexShader = 1,

		[DxbcDescription("gs")]
		GeometryShader = 2,

		// Below are shaders new in DX 11

		[DxbcDescription("hs")]
		HullShader = 3,

		[DxbcDescription("ds")]
		DomainShader = 4,

		[DxbcDescription("cs")]
		ComputeShader = 5,

		[DxbcDescription("lib")]
		LibraryShader = 6,

		RayGeneration = 7,
		Intersection = 8,
		AnyHit = 9,
		ClosestHit = 10,
		Miss = 11,
		Callable = 12,
		Mesh = 13,
		Amplification = 14,
		Invalid = 15,

		[DxbcDescription("fx")]
		EffectsShader = 16
	}
}