using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace UnrealEngine4.Formats;

public sealed class UeSkeletalSection
{
	public int MaterialIndex;
	public uint BaseIndex;
	public int NumTriangles;
	public bool RecomputeTangent;
	public bool CastShadow;
	public uint BaseVertexIndex;
	public ushort[] BoneMap = [];
	public int NumVertices;
	public int MaxBoneInfluences;
	public bool Disabled;
	public int[] Indices = [];
}

public sealed class UeSkeletalMeshData
{
	public string SkeletonPackage = string.Empty;
	public string PhysicsAssetPackage = string.Empty;
	public List<UeBone> Bones = [];
	public string?[] MaterialPackages = [];
	public List<UeSkeletalSection> Sections = [];
	public int NumVertices;
	public int NumUvChannels;
	public UeVector3[] Positions = [];
	public UeVector3[] Normals = [];
	public UeVector2[] Uvs = [];
	public bool ExtraBoneInfluences;
	public int InfluencesPerVertex;
	public byte[] SkinWeightBytes = [];
	public UeVector3 BoundsMin;
	public UeVector3 BoundsMax;
	public bool HasVertexColors;
	public int LodCount;

	/// <summary>The bind pose as ordinary static geometry.</summary>
	public UeMeshGeometry ToStaticGeometry()
	{
		var geometry = new UeMeshGeometry
		{
			Positions = Positions,
			Normals = Normals,
			Uvs = Uvs,
			UvChannels = [Uvs],
			NumUvChannels = 1,
			MaterialPackages = MaterialPackages,
			BoundsMin = BoundsMin,
			BoundsMax = BoundsMax
		};
		var indices = new List<uint>();
		foreach ( var section in Sections )
		{
			if ( section.Disabled || section.Indices.Length < 3 ) continue;
			geometry.Sections.Add( new UeMeshSection
			{
				MaterialIndex = section.MaterialIndex,
				FirstIndex = indices.Count,
				NumTriangles = section.Indices.Length / 3,
				MaxVertexIndex = NumVertices - 1,
				EnableCollision = true,
				CastShadow = section.CastShadow
			} );
			foreach ( var index in section.Indices ) indices.Add( (uint)index );
		}
		geometry.Indices = indices.ToArray();
		return geometry;
	}
}

public static class UeSkeletalMesh
{
	public static UeSkeletalMeshData Parse( Ue4Package package )
	{
		var export = package.FindExportByClass( "SkeletalMesh" );
		if ( export == null )
		{
			foreach ( var candidate in package.Exports )
			{
				if ( candidate.ClassName.Contains( "SkeletalMesh", StringComparison.OrdinalIgnoreCase ) )
				{
					export = candidate;
					break;
				}
			}
		}
		if ( export == null ) throw new InvalidDataException( $"No SkeletalMesh export in {package.PackagePath}" );

		var props = package.GetProperties( export );
		var data = package.GetExportDataWithProperties( export, out var tagEnd );
		var reader = new UeReader( data, package.Names, package.PackagePath, tagEnd );
		var mesh = new UeSkeletalMeshData
		{
			HasVertexColors = props.GetBool( "bHasVertexColors" )
		};
		var skeletonRef = props.GetObjectRef( "Skeleton" );
		if ( skeletonRef != 0 ) mesh.SkeletonPackage = package.ResolveObjectPackagePath( skeletonRef );
		var physicsRef = props.GetObjectRef( "PhysicsAsset" );
		if ( physicsRef != 0 ) mesh.PhysicsAssetPackage = package.ResolveObjectPackagePath( physicsRef );

		reader.SkipObjectGuid();
		var globalStrip = reader.ReadByte( "mesh strip flags" );
		reader.ReadByte( "mesh class strip flags" );
		if ( ( globalStrip & 1 ) == 0 )
			throw new InvalidDataException( $"SkeletalMesh editor data is not stripped in {package.PackagePath}" );

		// FBoxSphereBounds ImportedBounds
		var origin = reader.ReadVector( "imported bounds origin" );
		var extent = reader.ReadVector( "imported bounds extent" );
		reader.ReadSingle( "imported bounds sphere radius" );
		mesh.BoundsMin = origin - extent;
		mesh.BoundsMax = origin + extent;

		var materialCount = reader.ReadCount( "material count", 10000 );
		var materialPackages = new List<string?>( materialCount );
		for ( var i = 0; i < materialCount; i++ )
		{
			var materialRef = reader.ReadInt( "material interface" );
			reader.ReadFName( "material slot name" );
			var hasImportedSlotName = reader.ReadBool( "serialize imported material slot name" );
			if ( hasImportedSlotName ) reader.ReadFName( "imported material slot name" );
			reader.ReadBool( "uv channel initialized" );
			reader.ReadBool( "uv channel override densities" );
			reader.Skip( 16, "uv channel densities" );
			materialPackages.Add( materialRef != 0 ? package.ResolveObjectPackagePath( materialRef ) : null );
		}
		mesh.MaterialPackages = materialPackages.ToArray();

		var skeleton = new UeSkeletonData();
		UeSkeleton.ReadReferenceSkeleton( ref reader, skeleton );
		mesh.Bones = skeleton.Bones;

		var cooked = reader.ReadBool( "bCooked" );
		if ( !cooked ) throw new InvalidDataException( $"SkeletalMesh is not cooked in {package.PackagePath}" );

		mesh.LodCount = reader.ReadCount( "LOD count", 1000 );
		if ( mesh.LodCount <= 0 ) throw new InvalidDataException( $"SkeletalMesh has no LODs in {package.PackagePath}" );

		ParseLod0( ref reader, package, mesh );
		return mesh;
	}

	static void ParseLod0( ref UeReader reader, Ue4Package package, UeSkeletalMeshData mesh )
	{
		var lodGlobalStrip = reader.ReadByte( "LOD strip flags" );
		var lodClassStrip = reader.ReadByte( "LOD class strip flags" );
		if ( ( lodGlobalStrip & 2 ) != 0 )
			throw new InvalidDataException( $"SkeletalMesh LOD0 is server-stripped in {package.PackagePath}" );

		var sectionCount = reader.ReadCount( "render section count", 100000 );
		var sections = new List<UeSkeletalSection>( sectionCount );
		var anyCloth = false;
		for ( var i = 0; i < sectionCount; i++ )
		{
			reader.ReadByte( "section strip flag" );
			reader.ReadByte( "section class strip flag" );
			var section = new UeSkeletalSection
			{
				MaterialIndex = reader.ReadUInt16( "section material index" ),
				BaseIndex = reader.ReadUInt32( "section base index" ),
				NumTriangles = checked( (int)reader.ReadUInt32( "section triangle count" ) ),
				RecomputeTangent = reader.ReadBool( "section recompute tangent" ),
				CastShadow = reader.ReadBool( "section cast shadow" ),
				BaseVertexIndex = reader.ReadUInt32( "section base vertex index" )
			};
			var clothMappingCount = reader.ReadCount( "cloth mapping count", 1_000_000 );
			if ( clothMappingCount > 0 )
			{
				anyCloth = true;
				reader.Skip( checked( clothMappingCount * 64 ), "cloth mapping data" );
			}
			var boneMapCount = reader.ReadCount( "section bone map count", 100000 );
			section.BoneMap = new ushort[boneMapCount];
			for ( var b = 0; b < boneMapCount; b++ ) section.BoneMap[b] = reader.ReadUInt16( "section bone map entry" );
			section.NumVertices = checked( (int)reader.ReadUInt32( "section vertex count" ) );
			section.MaxBoneInfluences = reader.ReadInt( "section max bone influences" );
			reader.ReadInt16( "section corresponding cloth asset index" );
			reader.Skip( 20, "section clothing data" );
			// FDuplicatedVerticesBuffer serializes both TSkeletalMeshVertexData members through TArray's
			// archive operator: int32 count followed by raw elements (no bulk element-size prefix).
			var dupVertCount = reader.ReadCount( "duplicated vertices count", 10_000_000 );
			reader.Skip( checked( dupVertCount * 4 ), "duplicated vertices" );
			var dupIndexCount = reader.ReadCount( "duplicated vertex index count", 10_000_000 );
			reader.Skip( checked( dupIndexCount * 8 ), "duplicated vertex indices" );
			section.Disabled = reader.ReadBool( "section disabled" );
			sections.Add( section );
		}
		mesh.Sections = sections;

		var indexDataSize = reader.ReadByte( "index data type size" );
		if ( indexDataSize != 2 && indexDataSize != 4 )
			throw new InvalidDataException( $"Unsupported index data type size {indexDataSize} in {package.PackagePath}" );
		var indexBulk = reader.ReadBulk( "index buffer" );
		if ( indexBulk.ElementSize != indexDataSize )
			throw new InvalidDataException( $"Index bulk element size {indexBulk.ElementSize} does not match data type size {indexDataSize} in {package.PackagePath}" );
		var indexData = reader.Data.Slice( indexBulk.DataStart, indexBulk.ElementCount * indexDataSize );
		var indices = new int[indexBulk.ElementCount];
		for ( var i = 0; i < indices.Length; i++ )
			indices[i] = indexDataSize == 4
				? checked( (int)BinaryPrimitives.ReadUInt32LittleEndian( indexData.Slice( i * 4 ) ) )
				: BinaryPrimitives.ReadUInt16LittleEndian( indexData.Slice( i * 2 ) );

		var activeBoneCount = reader.ReadCount( "active bone count", 100000 );
		reader.Skip( checked( activeBoneCount * 2 ), "active bones" );
		var requiredBoneCount = reader.ReadCount( "required bone count", 100000 );
		reader.Skip( checked( requiredBoneCount * 2 ), "required bones" );

		// FPositionVertexBuffer
		var positionStride = reader.ReadInt( "position stride" );
		var vertexCount = reader.ReadCount( "position count", 10_000_000 );
		var positionsBulk = reader.ReadBulk( "positions" );
		if ( positionStride < 12 || positionsBulk.ElementSize != positionStride || positionsBulk.ElementCount != vertexCount )
			throw new InvalidDataException( $"Unexpected position buffer layout in {package.PackagePath}: stride={positionStride} count={vertexCount} bulk={positionsBulk.ElementSize}x{positionsBulk.ElementCount}" );
		mesh.NumVertices = vertexCount;
		mesh.Positions = new UeVector3[vertexCount];
		var positionBytes = reader.Data.Slice( positionsBulk.DataStart, vertexCount * positionStride );
		for ( var i = 0; i < vertexCount; i++ )
		{
			var p = positionBytes.Slice( i * positionStride );
			mesh.Positions[i] = new UeVector3(
				BinaryPrimitives.ReadSingleLittleEndian( p ),
				BinaryPrimitives.ReadSingleLittleEndian( p[4..] ),
				BinaryPrimitives.ReadSingleLittleEndian( p[8..] ) );
		}

		// FStaticMeshVertexBuffer
		reader.ReadByte( "vertex buffer strip flag" );
		reader.ReadByte( "vertex buffer class strip flag" );
		var numTexCoords = reader.ReadInt( "tex coord count" );
		var staticVertexCount = reader.ReadCount( "vertex buffer count", 10_000_000 );
		var fullPrecisionUvs = reader.ReadBool( "full precision uvs" );
		var highPrecisionTangents = reader.ReadBool( "high precision tangents" );
		if ( numTexCoords <= 0 || staticVertexCount != vertexCount )
			throw new InvalidDataException( $"Unexpected vertex buffer metadata in {package.PackagePath}: texCoords={numTexCoords} vertices={staticVertexCount}" );
		mesh.NumUvChannels = numTexCoords;

		var tangentBulk = reader.ReadBulk( "tangents" );
		var expectedTangentSize = highPrecisionTangents ? 16 : 8;
		if ( tangentBulk.ElementSize != expectedTangentSize || tangentBulk.ElementCount != vertexCount )
			throw new InvalidDataException( $"Unexpected tangent buffer layout in {package.PackagePath}: {tangentBulk.ElementSize}x{tangentBulk.ElementCount}" );
		mesh.Normals = new UeVector3[vertexCount];
		var tangentBytes = reader.Data.Slice( tangentBulk.DataStart, tangentBulk.ElementCount * tangentBulk.ElementSize );
		for ( var i = 0; i < vertexCount; i++ )
		{
			var offset = i * tangentBulk.ElementSize + ( highPrecisionTangents ? 8 : 4 );
			mesh.Normals[i] = highPrecisionTangents
				? DecodePackedNormal16( tangentBytes.Slice( offset, 8 ) )
				: DecodePackedNormal( BinaryPrimitives.ReadUInt32LittleEndian( tangentBytes.Slice( offset ) ) );
		}

		var uvBulk = reader.ReadBulk( "uvs" );
		var uvStride = fullPrecisionUvs ? 8 : 4;
		if ( uvBulk.ElementSize != uvStride || uvBulk.ElementCount < vertexCount * numTexCoords )
			throw new InvalidDataException( $"Unexpected UV buffer layout in {package.PackagePath}: elemSize={uvBulk.ElementSize} count={uvBulk.ElementCount} stride={uvStride}" );
		mesh.Uvs = new UeVector2[vertexCount];
		var uvBytes = reader.Data.Slice( uvBulk.DataStart, uvBulk.ElementCount * uvStride );
		for ( var i = 0; i < vertexCount; i++ )
		{
			var offset = i * numTexCoords * uvStride;
			if ( fullPrecisionUvs )
			{
				mesh.Uvs[i] = new UeVector2(
					BinaryPrimitives.ReadSingleLittleEndian( uvBytes.Slice( offset ) ),
					BinaryPrimitives.ReadSingleLittleEndian( uvBytes.Slice( offset + 4 ) ) );
			}
			else
			{
				var u = BinaryPrimitives.ReadUInt16LittleEndian( uvBytes.Slice( offset ) );
				var v = BinaryPrimitives.ReadUInt16LittleEndian( uvBytes.Slice( offset + 2 ) );
				mesh.Uvs[i] = new UeVector2( (float)BitConverter.UInt16BitsToHalf( u ), (float)BitConverter.UInt16BitsToHalf( v ) );
			}
		}

		// FSkinWeightVertexBuffer
		reader.ReadByte( "skin weight strip flag" );
		reader.ReadByte( "skin weight class strip flag" );
		mesh.ExtraBoneInfluences = reader.ReadBool( "extra bone influences" );
		var skinVertexCount = reader.ReadCount( "skin weight vertex count", 10_000_000 );
		if ( skinVertexCount != vertexCount )
			throw new InvalidDataException( $"Skin weight count {skinVertexCount} does not match vertex count {vertexCount} in {package.PackagePath}" );
		mesh.InfluencesPerVertex = mesh.ExtraBoneInfluences ? 8 : 4;
		var skinBulk = reader.ReadBulk( "skin weights" );
		var skinStride = mesh.InfluencesPerVertex * 2;
		if ( skinBulk.ElementSize != skinStride || skinBulk.ElementCount != vertexCount )
			throw new InvalidDataException( $"Unexpected skin weight buffer layout in {package.PackagePath}: {skinBulk.ElementSize}x{skinBulk.ElementCount} stride={skinStride}" );
		mesh.SkinWeightBytes = reader.Data.Slice( skinBulk.DataStart, skinBulk.ElementCount * skinBulk.ElementSize ).ToArray();

		// FColorVertexBuffer
		if ( mesh.HasVertexColors )
		{
			reader.ReadByte( "color strip flag" );
			reader.ReadByte( "color class strip flag" );
			reader.ReadInt( "color stride" );
			reader.ReadInt( "color count" );
			reader.ReadBulk( "vertex colors" );
		}

		// AdjacencyMultiSizeIndexContainer
		if ( ( lodClassStrip & 1 ) == 0 )
		{
			reader.ReadByte( "adjacency index data type size" );
			reader.ReadBulk( "adjacency indices" );
		}

		if ( anyCloth )
		{
			// Cloth vertex buffer follows, but it is not needed for static skinning; stop here.
			return;
		}

		// Keep section index ranges and validate against the LOD index buffer.
		foreach ( var section in mesh.Sections )
		{
			var first = checked( (int)section.BaseIndex );
			var count = checked( section.NumTriangles * 3 );
			if ( first < 0 || count < 0 || first + count > indices.Length )
				throw new InvalidDataException( $"Section index range {first}+{count} exceeds {indices.Length} in {package.PackagePath}" );
			section.Indices = indices.AsSpan( first, count ).ToArray();
			foreach ( var bone in section.BoneMap )
				if ( bone >= mesh.Bones.Count )
					throw new InvalidDataException( $"Section bone map entry {bone} exceeds bone count {mesh.Bones.Count} in {package.PackagePath}" );
		}
	}

	static UeVector3 DecodePackedNormal( uint raw )
	{
		var value = raw ^ 0x80808080u;
		var x = ( ( value & 0xFF ) / 127.5f ) - 1f;
		var y = ( ( ( value >> 8 ) & 0xFF ) / 127.5f ) - 1f;
		var z = ( ( ( value >> 16 ) & 0xFF ) / 127.5f ) - 1f;
		return new UeVector3( x, y, z ).Normalize();
	}

	static UeVector3 DecodePackedNormal16( ReadOnlySpan<byte> bytes )
	{
		var x = (ushort)( BinaryPrimitives.ReadUInt16LittleEndian( bytes ) ^ 0x8000 );
		var y = (ushort)( BinaryPrimitives.ReadUInt16LittleEndian( bytes[2..] ) ^ 0x8000 );
		var z = (ushort)( BinaryPrimitives.ReadUInt16LittleEndian( bytes[4..] ) ^ 0x8000 );
		return new UeVector3(
			( x - 32767.5f ) / 32767.5f,
			( y - 32767.5f ) / 32767.5f,
			( z - 32767.5f ) / 32767.5f ).Normalize();
	}
}
