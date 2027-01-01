namespace Source1.Vtmb;

internal struct BspPlane
{
	public Vector3 Normal;
	public float Dist;
	public int Type;
}

internal struct BspEdge
{
	public ushort V0, V1;
}

/// <summary>
/// Bloodlines' 104-byte <c>dface_t</c>. It carries eight light styles where later Source has four,
/// plus two dead 8-byte arrays (<c>day</c>/<c>night</c>) that no map writes and no engine code reads.
/// </summary>
internal struct BspFace
{
	// m_AvgLightColor[8]: one ColorRGBExp32 per style, the face's average luxel (engine!0x200b76be copies them from dface+0).
	public ulong AvgLight01;
	public ulong AvgLight23;
	public ulong AvgLight45;
	public ulong AvgLight67;
	public ushort PlaneNum;
	public byte Side;
	public byte OnNode;
	public int FirstEdge;
	public short NumEdges;
	public short TexInfo;
	public short DispInfo;
	public short SurfaceFogVolumeID;
	public ulong Styles;
	public int LightOffset;
	public float Area;
	public int LightmapMinsS;
	public int LightmapMinsT;
	public int LightmapSizeS;
	public int LightmapSizeT;
	public int OrigFace;
	public ushort NumPrims;
	public ushort FirstPrimID;

	public const int MaxStyles = 8;
	public readonly byte Style( int index ) => (byte)(Styles >> (index * 8));

	/// <summary>Style <paramref name="index"/>'s average light as linear RGB, where 1.0 is a stored value of 255.</summary>
	public readonly Vector3 AverageLight( int index )
	{
		var pair = (index >> 1) switch { 0 => AvgLight01, 1 => AvgLight23, 2 => AvgLight45, _ => AvgLight67 };
		var packed = (uint)(pair >> ((index & 1) * 32));
		System.Span<byte> bytes = stackalloc byte[4];
		System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian( bytes, packed );
		return LightmapCodec.Decode( bytes );
	}

	/// <summary>The number of leading styles in use; 255 ends the list.</summary>
	public readonly int StyleCount
	{
		get
		{
			var count = 0;
			while ( count < MaxStyles && Style( count ) != 255 )
				count++;
			return count;
		}
	}
}

internal struct BspTexInfo
{
	public Vector4 TextureVecsS, TextureVecsT;
	public Vector4 LightmapVecsS, LightmapVecsT;
	public int Flags, TexData;
}

internal struct BspTexData
{
	public Vector3 Reflectivity;
	public int NameStringTableID;
	public int Width, Height;
	public int ViewWidth, ViewHeight;
}

internal struct BspModel
{
	public Vector3 Mins, Maxs, Origin;
	public int HeadNode;
	public int FirstFace, FaceCount;
}

internal struct BspDispInfo
{
	public Vector3 StartPosition;
	public int DispVertStart;
	public int DispTriStart;
	public int Power;
	public int Contents;
}

internal struct BspDispVert
{
	public Vector3 Vector;
	public float Dist;
	public float Alpha;
}

internal static class BspContents
{
	public const int Solid = 0x1;
	public const int Window = 0x2;
	public const int Grate = 0x8;
	public const int Slime = 0x10;
	public const int Water = 0x20;
	public const int PlayerClip = 0x10000;
	public const int MonsterClip = 0x20000;
	public const int Ladder = 0x20000000;
}

internal static class BspSurfaceFlags
{
	public const int Light = 0x1;
	public const int Sky2D = 0x2;
	public const int Sky = 0x4;
	public const int Warp = 0x8;
	public const int Trans = 0x10;
	public const int Trigger = 0x40;
	public const int NoDraw = 0x80;
	public const int Hint = 0x100;
	public const int Skip = 0x200;
	public const int NoLight = 0x400;
	public const int BumpLight = 0x800;
	public const int NoDecals = 0x2000;
}
