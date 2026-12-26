namespace DXDecompiler.Chunks.Common
{
	public enum TessellatorOutputPrimitive
	{
		Undefined = 0,

		[DxbcDescription("output_point", ChunkType.Shex)]
		Point = 1,

		[DxbcDescription("output_line", ChunkType.Shex)]
		Line = 2,

		[DxbcDescription("output_triangle_cw", ChunkType.Shex)]
		[DxbcDescription("Clockwise Triangles", ChunkType.Stat)]
		TriangleCw = 3,

		[DxbcDescription("output_triangle_ccw", ChunkType.Shex)]
		[DxbcDescription("Counter-Clockwise Triangles", ChunkType.Stat)]
		TriangleCcw = 4
	}
}