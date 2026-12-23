namespace Marathon.Formats;

/// <summary>
/// A gear/dynamic model tag (class 0x8080881C): one mesh with up to four vertex streams, an
/// index buffer and a list of parts (index ranges with a material each).
///
/// Layout, found by inspection:
///   0x10  u64 mesh count, 0x18 u64 relative offset -> table (u64 count, u32 class 0x808087CB, pad)
///   0xA0  float3 position scale (applied to snorm16 positions), 0xB0 float3 position offset
///   0xC0  float2 texcoord scale, 0xC8 float2 texcoord offset
///   0xE0 / 0xF0  float3 bounds min / max
/// Mesh (0x80 bytes): vb0..vb3 tag hashes, index buffer hash, ..., +0x20 parts table,
///   +0x30 u16 first part of each render stage (25: 24 stages and the end).
/// Part (0x28 bytes, class 0x808087D1): material, u16 variant, u16 primitive (3 list, 5 strip),
///   index start, index count, ..., +0x21 LOD mask (bit 0 = highest detail).
/// </summary>
public sealed class GearModel
{
	public const uint ClassHash = 0x8080881C;

	public Vector3f PositionScale, PositionOffset, BoundsMin, BoundsMax;
	/// <summary>Bones the model is skinned to (0 for rigid gear).</summary>
	public int BoneCount;
	public float UvScaleX, UvScaleY, UvOffsetX, UvOffsetY;
	public readonly List<Mesh> Meshes = new();

	public sealed class Mesh
	{
		public uint[] VertexBuffers = new uint[4];
		public uint IndexBuffer;
		/// <summary>Skin weight stream (t32.4, 4-byte entries {bone0, bone1, weight0, weight1}), or 0xFFFFFFFF.</summary>
		public uint SkinBuffer = 0xFFFFFFFF;
		public readonly List<Part> Parts = new();
	}

	/// <param name="Material">0xFFFFFFFF when the object that owns the model chooses it, by <paramref name="Variant"/>.</param>
	/// <param name="Group">What it is shown with; see <see cref="PartGroups"/>.</param>
	/// <param name="Stage">Render stage the part is drawn in: 0 solid geometry, 2 decals, 4 shadows, 8 glass, 13 depth; -1 other.</param>
	public readonly record struct Part( uint Material, int Primitive, int IndexStart, int IndexCount, int LodMask, int Stage, int Variant, int Group = 0 )
	{
		/// <summary>
		/// Whether to draw the part: solid geometry at the highest detail. Every other stage lists
		/// the same triangles again for its own pass, or holds glass and effects.
		/// </summary>
		public bool IsDrawn => Stage == 0 && HighestDetail;

		/// <summary>Markings (stage 2) and glass (stage 8), laid over the solid parts.</summary>
		public bool IsOverlay => Stage is 2 or 8 && HighestDetail;

		bool HighestDetail => LodMask == 0 || (LodMask & 1) != 0;
	}

	public static GearModel Read( byte[] d )
	{
		var m = new GearModel
		{
			PositionScale = Vec3( d, 0xA0 ),
			PositionOffset = Vec3( d, 0xB0 ),
			UvScaleX = F( d, 0xC0 ),
			UvScaleY = F( d, 0xC4 ),
			UvOffsetX = F( d, 0xC8 ),
			UvOffsetY = F( d, 0xCC ),
			BoundsMin = Vec3( d, 0xE0 ),
			BoundsMax = Vec3( d, 0xF0 ),
			BoneCount = (int)U32( d, 0x98 ),
		};

		var (meshCount, meshData) = Table( d, 0x10 );
		for ( int i = 0; i < meshCount; i++ )
		{
			int o = meshData + i * 0x80;
			var mesh = new Mesh();
			for ( int v = 0; v < 4; v++ ) mesh.VertexBuffers[v] = U32( d, o + v * 4 );
			mesh.IndexBuffer = U32( d, o + 0x10 );
			mesh.SkinBuffer = U32( d, o + 0x18 );

			var (partCount, partData) = Table( d, o + 0x20 );
			for ( int p = 0; p < partCount; p++ )
			{
				int stage = -1;
				for ( int k = 0; k < 24 && stage < 0; k++ )
					if ( p >= BitConverter.ToUInt16( d, o + 0x30 + k * 2 ) && p < BitConverter.ToUInt16( d, o + 0x32 + k * 2 ) ) stage = k;
				int q = partData + p * 0x28;
				mesh.Parts.Add( new Part(
					U32( d, q ),
					BitConverter.ToUInt16( d, q + 6 ),
					(int)U32( d, q + 8 ),
					(int)U32( d, q + 0xC ),
					d[q + 0x21], stage, BitConverter.ToUInt16( d, q + 4 ), BitConverter.ToUInt16( d, q + 0x14 ) ) );
			}
			m.Meshes.Add( mesh );
		}
		return m;
	}

	/// <summary>A Tiger table field: u64 count, u64 offset relative to the offset field itself.</summary>
	static (int Count, int Data) Table( byte[] d, int field )
	{
		long count = BitConverter.ToInt64( d, field );
		long target = field + 8 + BitConverter.ToInt64( d, field + 8 );
		if ( count < 0 || count > 100000 || target < 0 || target + 16 > d.Length )
			throw new InvalidOperationException( $"bad table at 0x{field:X}" );
		return ((int)count, (int)target + 16);
	}

	static uint U32( byte[] d, int o ) => BitConverter.ToUInt32( d, o );
	static float F( byte[] d, int o ) => BitConverter.ToSingle( d, o );
	static Vector3f Vec3( byte[] d, int o ) => new( F( d, o ), F( d, o + 4 ), F( d, o + 8 ) );
}

/// <summary>Engine-independent float3 so the Tiger format code also runs in tools.</summary>
public readonly record struct Vector3f( float X, float Y, float Z );

/// <summary>Vertex/index buffer header (entry type 32, subtypes 4 and 6); its data is the entry the header's Reference names.</summary>
public static class BufferHeader
{
	/// <summary>Vertex header: u32 data size, u16 stride, u16 type, 0xDEADBEEF.</summary>
	public static int VertexStride( byte[] header ) => BitConverter.ToUInt16( header, 4 );

	/// <summary>Index header: u8, bool 32-bit, ..., u64 data size at 8.</summary>
	public static bool Is32Bit( byte[] header ) => header[1] != 0;
}
