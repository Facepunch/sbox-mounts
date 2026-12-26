using System;
using System.IO;
using System.Runtime.CompilerServices;

namespace Source1.Vtmb;

/// <summary>
/// A Bloodlines map: VBSP version 17, an early Source 2003 dialect. Lumps are never LZMA-compressed,
/// faces are 104 bytes and carry eight light styles, and static props are version 4.
/// </summary>
internal partial class BspFile
{
	public Vector3[] Vertices;
	public BspPlane[] Planes;
	public BspEdge[] Edges;
	public int[] SurfEdges;
	public BspFace[] Faces;
	public BspTexInfo[] TexInfos;
	public BspTexData[] TexDatas;
	public BspModel[] Models;
	public byte[] LightingData;
	public int[] TexDataStringTable;
	public byte[] TexDataStringData;
	public BspDispInfo[] DispInfos;
	public BspDispVert[] DispVerts;
	public ushort[] DispTriTags;
	public byte[] PhysCollideData;
	public Vector3[] VertNormals;
	public ushort[] VertNormalIndices;
	public int[] FaceVertexNormalOffsets;

	/// <summary>The raw entity lump alone, without parsing the rest of the map.</summary>
	internal static byte[] ReadEntityLump( Stream stream )
	{
		var header = new BspHeader( stream );
		return ReadRaw( stream, header.Start, header.Lumps[0] );
	}

	public BspFile( Stream stream )
	{
		var header = new BspHeader( stream );
		var fileStart = header.Start;
		var lumps = header.Lumps;

		Vertices = ReadLump<Vector3>( stream, fileStart, lumps[3] );
		Planes = ReadLump<BspPlane>( stream, fileStart, lumps[1] );
		Edges = ReadLump<BspEdge>( stream, fileStart, lumps[12] );
		SurfEdges = ReadLump<int>( stream, fileStart, lumps[13] );
		TexInfos = ReadLump<BspTexInfo>( stream, fileStart, lumps[6] );
		TexDatas = ReadLump<BspTexData>( stream, fileStart, lumps[2] );
		Models = ReadLump<BspModel>( stream, fileStart, lumps[14] );
		TexDataStringTable = ReadLump<int>( stream, fileStart, lumps[44] );
		TexDataStringData = ReadRaw( stream, fileStart, lumps[43] );
		Faces = ReadFaces( ReadRaw( stream, fileStart, lumps[7] ) );
		LightingData = ReadRaw( stream, fileStart, lumps[8] );
		DispInfos = ReadDispInfos( stream, fileStart, lumps[26] );
		DispVerts = ReadLump<BspDispVert>( stream, fileStart, lumps[33] );
		DispTriTags = ReadLump<ushort>( stream, fileStart, lumps[48] );
		PhysCollideData = ReadRaw( stream, fileStart, lumps[29] );
		VertNormals = ReadLump<Vector3>( stream, fileStart, lumps[30] );
		VertNormalIndices = ReadLump<ushort>( stream, fileStart, lumps[31] );
		ValidateGeometry();
		Entities = ReadEntities( ReadRaw( stream, fileStart, lumps[0] ) );
		ReadSpatialData( stream, fileStart, lumps );
		ReadWater( stream, fileStart, lumps[36] );
		ReadSkyboxAreas();
		ReadRegions( stream, fileStart, lumps );
		ReadGameLumps( stream, fileStart, lumps[35] );
		ReadWorldLights( stream, fileStart, lumps[15] );
		Visibility = ReadRaw( stream, fileStart, lumps[4] );
		CubemapSamples = ReadCubemapSamples( ReadRaw( stream, fileStart, lumps[42] ) );
	}

	public string GetTexDataString( int texDataIndex )
	{
		ValidateRange( texDataIndex, 1, TexDatas.Length, "Texture data index" );
		int tableIdx = TexDatas[texDataIndex].NameStringTableID;
		ValidateRange( tableIdx, 1, TexDataStringTable.Length, "Texture string table index" );
		int offset = TexDataStringTable[tableIdx];
		ValidateRange( offset, 1, TexDataStringData.Length, "Texture string offset" );
		int end = Array.IndexOf( TexDataStringData, (byte)0, offset );
		if ( end < 0 )
			throw new InvalidDataException( "Unterminated BSP texture name." );
		return System.Text.Encoding.ASCII.GetString( TexDataStringData, offset, end - offset );
	}

	/// <summary>The corner of a face's surfedge loop at <paramref name="edge"/>.</summary>
	public Vector3 FaceVertex( in BspFace face, int edge )
	{
		var surfEdge = SurfEdges[face.FirstEdge + edge];
		return Vertices[surfEdge >= 0 ? Edges[surfEdge].V0 : Edges[-surfEdge].V1];
	}

	internal static void ValidateRange( long offset, long length, long total, string name )
	{
		if ( offset < 0 || length < 0 || offset > total || length > total - offset )
			throw new InvalidDataException( $"{name} is outside its data range." );
	}

	internal static T[] ReadLump<T>( Stream stream, long fileStart, (int offset, int length, int version) l )
		where T : unmanaged
	{
		if ( l.length == 0 )
			return [];
		int size = Unsafe.SizeOf<T>();
		if ( l.length % size != 0 )
			throw new InvalidDataException( $"BSP {typeof( T ).Name} lump contains a partial record." );
		stream.Position = fileStart + l.offset;
		return LumpReader<T>.ReadLumpFromStream( stream, l.length / size );
	}

	private static BspFace[] ReadFaces( byte[] data )
	{
		const int stride = 104;
		if ( data.Length % stride != 0 )
			throw new InvalidDataException( "BSP face lump contains a partial record." );
		var faces = new BspFace[data.Length / stride];
		using var reader = ByteStream.CreateReader( data );
		for ( var i = 0; i < faces.Length; i++ )
		{
			var face = new BspFace
			{
				AvgLight01 = reader.Read<ulong>(),
				AvgLight23 = reader.Read<ulong>(),
				AvgLight45 = reader.Read<ulong>(),
				AvgLight67 = reader.Read<ulong>(),
				PlaneNum = reader.Read<ushort>(),
				Side = reader.Read<byte>(),
				OnNode = reader.Read<byte>(),
				FirstEdge = reader.Read<int>(),
				NumEdges = reader.Read<short>(),
				TexInfo = reader.Read<short>(),
				DispInfo = reader.Read<short>(),
				SurfaceFogVolumeID = reader.Read<short>(),
				Styles = reader.Read<ulong>()
			};
			// The day and night style arrays occupy 16 bytes.
			reader.Read<ulong>();
			reader.Read<ulong>();
			face.LightOffset = reader.Read<int>();
			face.Area = reader.Read<float>();
			face.LightmapMinsS = reader.Read<int>();
			face.LightmapMinsT = reader.Read<int>();
			face.LightmapSizeS = reader.Read<int>();
			face.LightmapSizeT = reader.Read<int>();
			face.OrigFace = reader.Read<int>();
			face.NumPrims = reader.Read<ushort>();
			face.FirstPrimID = reader.Read<ushort>();
			faces[i] = face;
		}
		return faces;
	}

	internal static byte[] ReadRaw( Stream stream, long fileStart, (int offset, int length, int version) l )
	{
		if ( l.length == 0 )
			return [];
		var result = new byte[l.length];
		stream.Position = fileStart + l.offset;
		stream.ReadExactly( result );
		return result;
	}

	/// <summary>Bloodlines uses the standard 176-byte <c>ddispinfo_t</c>, not the 172-byte HL2 beta layout.</summary>
	internal static BspDispInfo[] ReadDispInfos( Stream stream, long fileStart, (int offset, int length, int version) l )
	{
		if ( l.length == 0 )
			return [];
		const int STRUCT_SIZE = 176;
		if ( l.length % STRUCT_SIZE != 0 )
			throw new InvalidDataException( "BSP displacement info lump contains a partial record." );
		var data = ReadRaw( stream, fileStart, l );
		var result = new BspDispInfo[data.Length / STRUCT_SIZE];
		for ( int i = 0; i < result.Length; i++ )
		{
			int off = i * STRUCT_SIZE;
			result[i].StartPosition = new Vector3( BitConverter.ToSingle( data, off ), BitConverter.ToSingle( data, off + 4 ), BitConverter.ToSingle( data, off + 8 ) );
			result[i].DispVertStart = BitConverter.ToInt32( data, off + 12 );
			result[i].DispTriStart = BitConverter.ToInt32( data, off + 16 );
			result[i].Power = BitConverter.ToInt32( data, off + 20 );
			result[i].Contents = BitConverter.ToInt32( data, off + 32 );
		}

		return result;
	}

	internal void ValidateGeometry()
	{
		if ( Models.Length == 0 )
			throw new InvalidDataException( "BSP has no world model." );
		foreach ( var model in Models )
			ValidateRange( model.FirstFace, model.FaceCount, Faces.Length, "Model faces" );
		foreach ( var vertex in Vertices )
			if ( !IsFinite( vertex ) )
				throw new InvalidDataException( "BSP contains a non-finite vertex." );
		foreach ( var plane in Planes )
			if ( !IsFinite( plane.Normal ) || !float.IsFinite( plane.Dist ) )
				throw new InvalidDataException( "BSP contains a non-finite plane." );
		foreach ( var edge in Edges )
		{
			ValidateRange( edge.V0, 1, Vertices.Length, "Edge vertex" );
			ValidateRange( edge.V1, 1, Vertices.Length, "Edge vertex" );
		}

		foreach ( var edge in SurfEdges )
			ValidateRange( Math.Abs( (long)edge ), 1, Edges.Length, "Surface edge" );
		long normalCount = 0;
		FaceVertexNormalOffsets = new int[Faces.Length];
		for ( int i = 0; i < Faces.Length; i++ )
		{
			ref var face = ref Faces[i];
			FaceVertexNormalOffsets[i] = (int)normalCount;
			if ( face.NumEdges < 3 )
				throw new InvalidDataException( "BSP face has fewer than three edges." );
			if ( face.Side > 1 || face.LightOffset < -1 )
				throw new InvalidDataException( "BSP face has an invalid side or light offset." );
			ValidateRange( face.FirstEdge, face.NumEdges, SurfEdges.Length, "Face surface edges" );
			ValidateRange( face.PlaneNum, 1, Planes.Length, "Face plane" );
			if ( face.TexInfo != -1 )
				ValidateRange( face.TexInfo, 1, TexInfos.Length, "Face texture info" );
			if ( face.DispInfo != -1 )
			{
				ValidateRange( face.DispInfo, 1, DispInfos.Length, "Face displacement" );
				if ( face.NumEdges != 4 )
					throw new InvalidDataException( "Displacement face must be a quad." );
			}

			normalCount += face.NumEdges;
		}

		foreach ( var info in TexInfos )
		{
			if ( info.TexData != -1 )
				ValidateRange( info.TexData, 1, TexDatas.Length, "Texture info data" );
			if ( !IsFinite( info.TextureVecsS ) || !IsFinite( info.TextureVecsT ) || !IsFinite( info.LightmapVecsS ) || !IsFinite( info.LightmapVecsT ) )
				throw new InvalidDataException( "BSP contains non-finite texture vectors." );
		}

		foreach ( var disp in DispInfos )
		{
			if ( disp.Power < 2 || disp.Power > 4 )
				throw new NotSupportedException( $"Unsupported displacement power {disp.Power} (expected 2-4)." );
			int size = (1 << disp.Power) + 1;
			ValidateRange( disp.DispVertStart, size * size, DispVerts.Length, "Displacement vertices" );
			if ( DispTriTags.Length > 0 )
				ValidateRange( disp.DispTriStart, (size - 1) * (size - 1) * 2, DispTriTags.Length, "Displacement triangles" );
			if ( !IsFinite( disp.StartPosition ) )
				throw new InvalidDataException( "BSP contains a non-finite displacement start position." );
		}

		foreach ( var vertex in DispVerts )
			if ( !IsFinite( vertex.Vector ) || !float.IsFinite( vertex.Dist ) || !float.IsFinite( vertex.Alpha ) )
				throw new InvalidDataException( "BSP contains a non-finite displacement vertex." );
		// Vertex normals are optional smoothing data; a mismatched table falls back to face normals.
		if ( VertNormalIndices.Length != normalCount || VertNormalIndices.Any( index => index >= VertNormals.Length )
			|| VertNormals.Any( normal => !IsFinite( normal ) ) )
		{
			VertNormalIndices = [];
			VertNormals = [];
		}
	}

	internal static bool IsFinite( Vector3 value ) => float.IsFinite( value.x ) && float.IsFinite( value.y ) && float.IsFinite( value.z );
	internal static bool IsFinite( Vector4 value ) => float.IsFinite( value.x ) && float.IsFinite( value.y ) && float.IsFinite( value.z ) && float.IsFinite( value.w );
}
