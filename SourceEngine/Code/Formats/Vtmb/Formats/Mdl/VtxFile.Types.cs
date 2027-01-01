namespace Source1.Vtmb;

internal sealed partial class VtxFile
{
	/// <summary>Bloodlines writes its optimized model files as version 107.</summary>
	private const int Version = 107;

	private const int HeaderSize = 36;
	private const int BodyPartStride = 8;
	private const int ModelStride = 8;
	private const int ModelLodStride = 12;
	private const int MeshStride = 8;
	private const int StripGroupStride = 20;
	private const int StripStride = 16;
	private const int MaterialReplacementListStride = 8;
	private const int MaterialReplacementStride = 6;

	/// <summary>Strip group flag selecting 12-byte bone records with the mesh vertex id at +10.</summary>
	private const byte StripGroupBonedVertices = 0x08;
	/// <summary>Strip group flag selecting a bare array of 16-bit mesh vertex ids.</summary>
	private const byte StripGroupPlainVertices = 0x10;

	private const byte StripIsTriList = 0x01;
	private const byte StripIsTriStrip = 0x02;

	private struct MeshData
	{
		public int IndexOffset;
		public int IndexCount;
		public int VertexOffset;
		public int VertexCount;
	}
}
