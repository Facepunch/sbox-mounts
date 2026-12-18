using System;

namespace Source1.Vtmb;

/// <summary>
/// The two unit-vector tables Bloodlines' StudioRender indexes for packed vertex normals and
/// compressed flex directions. Both are latitude-ring tessellations of the sphere, south pole
/// first, each ring running azimuth-ascending from +X, so they are generated from their ring
/// populations rather than read out of <c>StudioRender.dll</c>. Generated entries match the
/// shipped tables to within one float ulp.
/// </summary>
internal sealed class StudioRenderTables
{
	/// <summary>Ring populations of the 5314-entry table addressed by byte offset (stride 12).</summary>
	private static readonly int[] PackedRings =
	[
		1, 8, 16, 20, 28, 32, 40, 44, 52, 56, 60, 68, 72, 76, 84, 88, 92, 96, 100, 104,
		108, 112, 116, 116, 120, 124, 124, 124, 128, 128, 128, 128, 128, 128, 128, 128,
		128, 124, 124, 124, 120, 116, 116, 112, 108, 104, 100, 96, 92, 88, 84, 76, 72, 68,
		60, 56, 52, 44, 40, 32, 28, 20, 16, 8, 1
	];

	/// <summary>Ring populations of the 202-entry table addressed by index.</summary>
	private static readonly int[] CompressedRings = [1, 8, 12, 20, 24, 24, 24, 24, 24, 20, 12, 8, 1];

	public static StudioRenderTables Instance { get; } = new();

	private readonly Vector3[] packedNormals = Generate( PackedRings );
	private readonly Vector3[] compressedNormals = Generate( CompressedRings );

	private StudioRenderTables()
	{
	}

	/// <summary>
	/// A normal addressed by byte offset, as used by unskinned vertices and flex directions.
	/// </summary>
	public bool TryGetPackedNormal( int byteOffset, out Vector3 normal )
	{
		normal = default;
		if ( byteOffset < 0 || byteOffset % 12 != 0 || byteOffset / 12 >= packedNormals.Length )
			return false;
		normal = packedNormals[byteOffset / 12];
		return true;
	}

	/// <summary>
	/// A normal addressed by index, as used by compressed vertices.
	/// </summary>
	public bool TryGetCompressedNormal( int index, out Vector3 normal )
	{
		normal = default;
		if ( (uint)index >= compressedNormals.Length )
			return false;
		normal = compressedNormals[index];
		return true;
	}

	private static Vector3[] Generate( int[] rings )
	{
		var vectors = new Vector3[rings.Sum()];
		var index = 0;
		for ( var ring = 0; ring < rings.Length; ring++ )
		{
			var z = -Math.Cos( Math.PI * ring / (rings.Length - 1) );
			var radius = Math.Sqrt( Math.Max( 0, 1 - z * z ) );
			for ( var step = 0; step < rings[ring]; step++ )
			{
				var angle = 2 * Math.PI * step / rings[ring];
				vectors[index++] = new Vector3( (float)(radius * Math.Cos( angle )), (float)(radius * Math.Sin( angle )), (float)z );
			}
		}
		return vectors;
	}
}
