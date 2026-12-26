namespace DXDecompiler.Chunks.Common
{
	public enum PrimitiveTopology
	{
		Undefined = 0,

		[DxbcDescription("pointlist", ChunkType.Shex)]
		PointList = 1,

		[DxbcDescription("linelist", ChunkType.Shex)]
		LineList = 2,

		[DxbcDescription("linestrip", ChunkType.Shex)]
		LineStrip = 3,

		[DxbcDescription("trianglelist", ChunkType.Shex)]
		TriangleList = 4,

		[DxbcDescription("trianglestrip", ChunkType.Shex)]
		TriangleStrip = 5,

		// 6 is reserved for legacy triangle fans
		// Adjacency values should be equal to (0x8 & non-adjacency):

		LineListAdj = 10,
		LineStripAdj = 11,
		TriangleListAdj = 12,
		TriangleStripAdj = 13,
	}
}