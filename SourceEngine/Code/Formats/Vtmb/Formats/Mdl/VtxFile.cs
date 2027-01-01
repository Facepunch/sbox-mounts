using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace Source1.Vtmb;

/// <summary>
/// A Bloodlines optimized model (<c>.dx80.vtx</c> or <c>.dx7_2bone.vtx</c>, version 107). It holds the
/// triangle topology for each LOD; the vertices it indexes live in the MDL.
/// </summary>
internal sealed partial class VtxFile
{
	public int NumLods { get; }

	private readonly MdlFile _mdl;
	private readonly MeshData[] _meshes;
	private readonly int _meshCount;
	private readonly int[] _indices;
	private readonly float[] _lodSwitchPoints;
	private readonly Dictionary<int, string>[] _materialReplacements;

	/// <summary>Triangles dropped because they referenced vertices the MDL does not contain.</summary>
	public int DroppedTriangles { get; }

	public bool HasTangents => true;

	public int RenderLodCount => NumLods - (NumLods > 1 && _lodSwitchPoints[^1] < 0 ? 1 : 0);

	public float GetLodSwitchPoint( int lod ) => _lodSwitchPoints[lod];

	public string GetMaterialReplacement( int lod, int material ) => _materialReplacements[lod]?.GetValueOrDefault( material );

	private readonly struct Image( byte[] data )
	{
		public void Validate( long offset, long count, int stride, string what )
		{
			if ( count < 0 || offset < 0 || offset > data.Length || count * stride > data.Length - offset )
				throw new InvalidDataException( $"VTX {what} range is outside the file." );
		}

		public byte Byte( long offset )
		{
			Validate( offset, 1, 1, "field" );
			return data[offset];
		}

		public ushort UShort( long offset )
		{
			Validate( offset, 1, 2, "field" );
			return BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( (int)offset ) );
		}

		public short Short( long offset ) => (short)UShort( offset );

		public int Int( long offset )
		{
			Validate( offset, 1, 4, "field" );
			return BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( (int)offset ) );
		}

		public float Float( long offset ) => BitConverter.Int32BitsToSingle( Int( offset ) );

		public string String( long offset )
		{
			Validate( offset, 1, 1, "string" );
			var span = data.AsSpan( (int)offset );
			var end = span.IndexOf( (byte)0 );
			if ( end <= 0 )
				throw new InvalidDataException( "Invalid VTX string." );
			return Encoding.Latin1.GetString( span[..end] );
		}
	}

	public VtxFile( Stream stream, MdlFile mdl, string sourceName, int maxLods = 8 )
	{
		if ( !stream.CanSeek )
			throw new InvalidDataException( "VTX parsing requires a seekable stream." );
		if ( maxLods < 1 || maxLods > 8 )
			throw new ArgumentOutOfRangeException( nameof( maxLods ) );
		var size = stream.Length - stream.Position;
		if ( size < HeaderSize || size > 256 * 1024 * 1024 )
			throw new InvalidDataException( "Invalid VTX file size." );
		var data = new byte[(int)size];
		stream.ReadExactly( data );
		var image = new Image( data );

		var version = image.Int( 0 );
		if ( version != Version )
			throw new InvalidDataException( $"Unsupported VTX version {version}; Bloodlines models use version {Version}." );
		if ( image.Int( 16 ) != mdl.Checksum )
			Log.Trace( $"{sourceName}: VTX checksum {image.Int( 16 ):X8} does not match MDL {mdl.Checksum:X8}; the topology is used anyway." );

		var fileLodCount = image.Int( 20 );
		if ( fileLodCount < 1 || fileLodCount > 8 )
			throw new InvalidDataException( "Invalid VTX LOD count." );
		NumLods = Math.Min( fileLodCount, maxLods );
		var bodyPartCount = image.Int( 28 );
		var bodyPartBase = (long)image.Int( 32 );
		if ( bodyPartCount != mdl.BodyPartCount )
			throw new InvalidDataException( "MDL and VTX body part counts do not match." );
		image.Validate( bodyPartBase, bodyPartCount, BodyPartStride, "body part" );

		_mdl = mdl;
		_meshCount = 0;
		for ( var part = 0; part < mdl.BodyPartCount; part++ )
			for ( var model = 0; model < mdl.GetBodyPart( part ).NumModels; model++ )
				_meshCount += mdl.GetModel( part, model ).NumMeshes;
		_meshes = new MeshData[_meshCount * NumLods];
		_lodSwitchPoints = new float[NumLods];
		var haveSwitchPoints = false;
		var indices = new List<int>();
		var dropped = 0;

		for ( var part = 0; part < bodyPartCount; part++ )
		{
			var partRecord = bodyPartBase + (long)part * BodyPartStride;
			var modelCount = image.Int( partRecord );
			if ( modelCount != mdl.GetBodyPart( part ).NumModels )
				throw new InvalidDataException( "MDL and VTX model counts do not match." );
			var modelBase = partRecord + image.Int( partRecord + 4 );
			image.Validate( modelBase, modelCount, ModelStride, "model" );
			for ( var model = 0; model < modelCount; model++ )
			{
				var modelRecord = modelBase + (long)model * ModelStride;
				var lodCount = image.Int( modelRecord );
				var lodBase = modelRecord + image.Int( modelRecord + 4 );
				if ( lodCount < 0 || lodCount > fileLodCount )
					throw new InvalidDataException( "Invalid VTX model LOD count." );
				image.Validate( lodBase, lodCount, ModelLodStride, "LOD" );
				var mdlModel = mdl.GetModel( part, model );
				for ( var lod = 0; lod < Math.Min( lodCount, NumLods ); lod++ )
				{
					var lodRecord = lodBase + (long)lod * ModelLodStride;
					var meshCount = image.Int( lodRecord );
					var meshBase = lodRecord + image.Int( lodRecord + 4 );
					var switchPoint = image.Float( lodRecord + 8 );
					if ( !float.IsFinite( switchPoint ) )
						throw new InvalidDataException( "Invalid VTX LOD switch point." );
					if ( !haveSwitchPoints )
						_lodSwitchPoints[lod] = switchPoint;
					if ( meshCount != mdlModel.NumMeshes )
						throw new InvalidDataException( "MDL and VTX mesh counts do not match." );
					image.Validate( meshBase, meshCount, MeshStride, "mesh" );
					for ( var mesh = 0; mesh < meshCount; mesh++ )
					{
						var meshRecord = meshBase + (long)mesh * MeshStride;
						var mdlMesh = mdl.GetMesh( part, model, mesh );
						var meshData = new MeshData
						{
							IndexOffset = indices.Count,
							VertexOffset = mdl.GetMeshVertexStart( part, model, mesh ),
							VertexCount = mdlMesh.NumVertices,
						};
						var stripGroupCount = image.UShort( meshRecord );
						var stripGroupBase = meshRecord + image.Int( meshRecord + 4 );
						image.Validate( stripGroupBase, stripGroupCount, StripGroupStride, "strip group" );
						for ( var group = 0; group < stripGroupCount; group++ )
							dropped += ReadStripGroup( image, stripGroupBase + (long)group * StripGroupStride, mdlMesh.NumVertices, indices );
						meshData.IndexCount = indices.Count - meshData.IndexOffset;
						_meshes[lod * _meshCount + mdlModel.MeshIndex + mesh] = meshData;
					}
				}
				if ( mdlModel.NumVertices > 0 && lodCount >= NumLods )
					haveSwitchPoints = true;
			}
		}

		for ( var lod = 2; lod < RenderLodCount; ++lod )
			_lodSwitchPoints[lod] = Math.Max( _lodSwitchPoints[lod - 1], _lodSwitchPoints[lod] );

		_indices = indices.ToArray();
		DroppedTriangles = dropped;
		_materialReplacements = ReadMaterialReplacements( image, image.Int( 24 ), fileLodCount, mdl.MaterialCount );
	}

	/// <summary>
	/// Append a strip group's triangles as mesh-local vertex indices, returning how many triangles
	/// were dropped for referencing vertices outside the MDL mesh.
	/// </summary>
	private static int ReadStripGroup( Image image, long record, int meshVertexCount, List<int> output )
	{
		var vertexCount = image.UShort( record );
		var indexCount = image.UShort( record + 2 );
		var stripCount = image.UShort( record + 4 );
		var flags = image.Byte( record + 6 );
		var vertexBase = record + image.Int( record + 8 );
		var indexBase = record + image.Int( record + 12 );
		var stripBase = record + image.Int( record + 16 );

		var (stride, idOffset) = (flags & StripGroupBonedVertices) != 0 ? (12, 10)
			: (flags & StripGroupPlainVertices) != 0 ? (2, 0)
			: throw new InvalidDataException( $"VTX strip group flags 0x{flags:X2} name no vertex table form." );
		image.Validate( vertexBase, vertexCount, stride, "vertex table" );
		image.Validate( indexBase, indexCount, 2, "index table" );
		image.Validate( stripBase, stripCount, StripStride, "strip" );

		var meshVertices = new int[vertexCount];
		for ( var i = 0; i < vertexCount; i++ )
			meshVertices[i] = image.UShort( vertexBase + (long)i * stride + idOffset );

		int Vertex( int index )
		{
			var local = image.UShort( indexBase + (long)index * 2 );
			if ( local >= vertexCount )
				throw new InvalidDataException( "VTX index is outside its strip group." );
			return meshVertices[local];
		}

		var dropped = 0;
		void Add( int a, int b, int c )
		{
			if ( a >= meshVertexCount || b >= meshVertexCount || c >= meshVertexCount )
			{
				dropped++;
				return;
			}
			output.Add( a );
			output.Add( b );
			output.Add( c );
		}

		for ( var strip = 0; strip < stripCount; strip++ )
		{
			var stripRecord = stripBase + (long)strip * StripStride;
			var count = image.UShort( stripRecord );
			var first = image.UShort( stripRecord + 2 );
			var stripFlags = image.Byte( stripRecord + 9 );
			if ( first + count > indexCount )
				throw new InvalidDataException( "VTX strip range is outside its strip group." );
			if ( (stripFlags & StripIsTriList) != 0 )
			{
				if ( count % 3 != 0 )
					throw new InvalidDataException( "VTX triangle list has an incomplete triangle." );
				for ( var i = 0; i < count; i += 3 )
					Add( Vertex( first + i ), Vertex( first + i + 1 ), Vertex( first + i + 2 ) );
			}
			else if ( (stripFlags & StripIsTriStrip) != 0 )
			{
				for ( var i = 2; i < count; i++ )
				{
					var a = Vertex( first + i - 2 );
					var b = Vertex( first + i - 1 );
					var c = Vertex( first + i );
					if ( a == b || b == c || a == c )
						continue;
					if ( (i & 1) == 0 )
						Add( a, b, c );
					else
						Add( b, a, c );
				}
			}
			else
				throw new InvalidDataException( "Unsupported VTX strip topology." );
		}
		return dropped;
	}

	private Dictionary<int, string>[] ReadMaterialReplacements( Image image, int offset, int fileLodCount, int materialCount )
	{
		var replacements = new Dictionary<int, string>[NumLods];
		if ( offset <= 0 )
			return replacements;
		image.Validate( offset, fileLodCount, MaterialReplacementListStride, "material replacement list" );
		for ( var lod = 0; lod < NumLods; lod++ )
		{
			var list = offset + (long)lod * MaterialReplacementListStride;
			var count = image.Int( list );
			if ( count < 0 || count > materialCount )
				throw new InvalidDataException( "Invalid VTX material replacement count." );
			if ( count == 0 )
				continue;
			var replacementBase = list + image.Int( list + 4 );
			image.Validate( replacementBase, count, MaterialReplacementStride, "material replacement" );
			var materials = replacements[lod] = new Dictionary<int, string>( count );
			for ( var i = 0; i < count; i++ )
			{
				var replacement = replacementBase + (long)i * MaterialReplacementStride;
				var material = image.Short( replacement );
				if ( material < 0 || material >= materialCount )
					throw new InvalidDataException( "VTX material replacement references an invalid material." );
				var name = image.String( replacement + image.Int( replacement + 2 ) ).Replace( '\\', '/' );
				if ( !name.EndsWith( ".vmt", StringComparison.OrdinalIgnoreCase ) )
					name += ".vmt";
				if ( !materials.TryAdd( material, name ) )
					throw new InvalidDataException( "Duplicate VTX material replacement." );
			}
		}
		return replacements;
	}

	public int GetIndexCount( int bodyPart, int model, int lod, int mesh ) => GetMeshData( bodyPart, model, lod, mesh ).IndexCount;

	public int GetIndices( int bodyPart, int model, int lod, int mesh, int[] destArray, int offset = 0 )
	{
		var meshData = GetMeshData( bodyPart, model, lod, mesh );
		if ( destArray != null )
			Array.Copy( _indices, meshData.IndexOffset, destArray, offset, meshData.IndexCount );
		return meshData.IndexCount;
	}

	/// <summary>The mesh's MDL vertices; every LOD indexes the same mesh-local vertex list.</summary>
	public VertexData<StudioVertex> GetVertices( int bodyPart, int model, int lod, int mesh )
	{
		var data = GetMeshData( bodyPart, model, lod, mesh );
		return new( _mdl.Vertices.Span.Slice( data.VertexOffset, data.VertexCount ) );
	}

	public VertexData<Vector4> GetTangents( int bodyPart, int model, int lod, int mesh )
	{
		var data = GetMeshData( bodyPart, model, lod, mesh );
		return new( _mdl.Tangents.Span.Slice( data.VertexOffset, data.VertexCount ) );
	}

	private MeshData GetMeshData( int bodyPart, int model, int lod, int mesh )
	{
		if ( (uint)lod >= NumLods )
			throw new ArgumentOutOfRangeException( nameof( lod ) );
		var mdlModel = _mdl.GetModel( bodyPart, model );
		if ( (uint)mesh >= mdlModel.NumMeshes )
			throw new ArgumentOutOfRangeException( nameof( mesh ) );
		var data = _meshes[lod * _meshCount + mdlModel.MeshIndex + mesh];
		// A model without this LOD keeps its vertex range but draws nothing.
		if ( data.VertexCount == 0 && data.IndexCount == 0 )
		{
			data.VertexOffset = _mdl.GetMeshVertexStart( bodyPart, model, mesh );
			data.VertexCount = _mdl.GetMesh( bodyPart, model, mesh ).NumVertices;
		}
		return data;
	}

	public readonly ref struct VertexData<T>( ReadOnlySpan<T> values ) where T : unmanaged
	{
		private readonly ReadOnlySpan<T> _values = values;

		public int Length => _values.Length;
		public bool IsEmpty => _values.IsEmpty;
		public ref readonly T this[int index] => ref _values[index];

		public void CopyTo( Span<T> destination ) => _values.CopyTo( destination );
	}
}
