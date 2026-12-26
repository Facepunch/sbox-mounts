using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace UnrealEngine4.Formats;

public sealed class UeMeshSection
{
	public int MaterialIndex;
	public int FirstIndex;
	public int NumTriangles;
	public int MinVertexIndex;
	public int MaxVertexIndex;
	public bool EnableCollision;
	public bool CastShadow;
}

public sealed class UeMeshGeometry
{
	public UeVector3[] Positions = [];
	public UeVector3[] Normals = [];
	public UeVector2[] Uvs = [];
	public UeVector2[][] UvChannels = [];
	public int NumUvChannels;
	public uint[] Indices = [];
	public List<UeMeshSection> Sections = [];
	public string?[] MaterialPackages = [];
	public UeVector3 BoundsMin;
	public UeVector3 BoundsMax;
}

public static class UeStaticMesh
{
	public static UeMeshGeometry Parse( Ue4Package package )
	{
		var export = package.FindExportByClass( "StaticMesh" );
		if ( export == null )
		{
			foreach ( var candidate in package.Exports )
			{
				if ( candidate.ClassName.Contains( "StaticMesh", StringComparison.OrdinalIgnoreCase ) )
				{
					export = candidate;
					break;
				}
			}
		}
		if ( export == null ) throw new InvalidDataException( $"No StaticMesh export in {package.PackagePath}" );

		var props = package.GetProperties( export );
		var data = package.GetExportDataWithProperties( export, out var cursor );
		var end = data.Length;
		Ue4Package.SkipObjectGuid( data, ref cursor, end );

		if ( cursor + 2 > end ) throw new InvalidDataException( $"Truncated StaticMesh flags in {package.PackagePath}" );
		var globalStrip = data[cursor++];
		var classStrip = data[cursor++];
		if ( ( globalStrip & 1 ) == 0 ) throw new InvalidDataException( $"StaticMesh editor data is not stripped in {package.PackagePath}" );
		var cooked = Ue4Package.ReadInt( data, ref cursor ) != 0;
		if ( !cooked ) throw new InvalidDataException( $"StaticMesh is not cooked in {package.PackagePath}" );

		cursor += 4; // BodySetup
		cursor += 4; // NavCollision
		cursor += 16; // LightingGuid
		var socketCount = Ue4Package.ReadInt( data, ref cursor );
		if ( socketCount < 0 || socketCount > 100000 ) throw new InvalidDataException( $"Invalid socket count in {package.PackagePath}" );
		cursor += socketCount * 4;

		// FStaticMeshRenderData.LODs
		var lodCount = Ue4Package.ReadInt( data, ref cursor );
		if ( lodCount <= 0 ) throw new InvalidDataException( $"StaticMesh has no LODs in {package.PackagePath}" );

		// LOD 0
		if ( cursor + 2 > end ) throw new InvalidDataException( $"Truncated LOD strip flags in {package.PackagePath}" );
		cursor += 2; // LOD strip data flags
		var sectionCount = Ue4Package.ReadInt( data, ref cursor );
		if ( sectionCount < 0 || sectionCount > 100000 ) throw new InvalidDataException( $"Invalid section count in {package.PackagePath}" );

		var geometry = new UeMeshGeometry();
		for ( var i = 0; i < sectionCount; i++ )
		{
			var section = new UeMeshSection
			{
				MaterialIndex = Ue4Package.ReadInt( data, ref cursor ),
				FirstIndex = Ue4Package.ReadInt( data, ref cursor ),
				NumTriangles = Ue4Package.ReadInt( data, ref cursor ),
				MinVertexIndex = Ue4Package.ReadInt( data, ref cursor ),
				MaxVertexIndex = Ue4Package.ReadInt( data, ref cursor ),
				EnableCollision = Ue4Package.ReadInt( data, ref cursor ) != 0,
				CastShadow = Ue4Package.ReadInt( data, ref cursor ) != 0
			};
			geometry.Sections.Add( section );
		}

		Ue4Package.ReadSingle( data, ref cursor ); // MaxDeviation

		// FPositionVertexBuffer
		var positionStride = Ue4Package.ReadInt( data, ref cursor );
		var positionCount = Ue4Package.ReadInt( data, ref cursor );
		ReadBulkArrayBounds( data, ref cursor, end, package.PackagePath, "positions", out var positionElemSize, out var positionElemCount, out var positionData );
		if ( positionCount <= 0 || positionStride < 12 || positionElemSize != positionStride || positionElemCount != positionCount )
			throw new InvalidDataException( $"Unexpected position buffer layout in {package.PackagePath}: stride={positionStride} count={positionCount} elementSize={positionElemSize} elementCount={positionElemCount}" );

		geometry.Positions = new UeVector3[positionCount];
		for ( var i = 0; i < positionCount; i++ )
		{
			var p = positionData + i * positionStride;
			geometry.Positions[i] = new UeVector3(
				BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( p ) ),
				BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( p + 4 ) ),
				BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( p + 8 ) ) );
		}

		// FStaticMeshVertexBuffer
		if ( cursor + 2 > end ) throw new InvalidDataException( $"Truncated vertex buffer flags in {package.PackagePath}" );
		var vertexGlobalStrip = data[cursor++];
		var vertexClassStrip = data[cursor++];
		var numTexCoords = Ue4Package.ReadInt( data, ref cursor );
		var vertexCount = Ue4Package.ReadInt( data, ref cursor );
		var useFullPrecisionUVs = Ue4Package.ReadInt( data, ref cursor ) != 0;
		var useHighPrecisionTangents = Ue4Package.ReadInt( data, ref cursor ) != 0;
		if ( numTexCoords <= 0 || vertexCount != positionCount )
			throw new InvalidDataException( $"Unexpected vertex buffer metadata in {package.PackagePath}: texCoords={numTexCoords} vertices={vertexCount}" );
		geometry.NumUvChannels = numTexCoords;

		ReadBulkArrayBounds( data, ref cursor, end, package.PackagePath, "tangents", out var tangentElemSize, out var tangentElemCount, out var tangentData );
		var expectedTangentSize = useHighPrecisionTangents ? 16 : 8;
		if ( tangentElemSize != expectedTangentSize || tangentElemCount != vertexCount )
			throw new InvalidDataException( $"Unexpected tangent buffer layout in {package.PackagePath}: size={tangentElemSize} count={tangentElemCount} highPrecision={useHighPrecisionTangents}" );

		geometry.Normals = new UeVector3[vertexCount];
		for ( var i = 0; i < vertexCount; i++ )
		{
			var offset = tangentData + i * tangentElemSize + ( useHighPrecisionTangents ? 8 : 4 );
			geometry.Normals[i] = useHighPrecisionTangents
				? DecodePackedNormal16( data.AsSpan( offset, 8 ) )
				: DecodePackedNormal( BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( offset ) ) );
		}

		ReadBulkArrayBounds( data, ref cursor, end, package.PackagePath, "uvs", out var uvElemSize, out var uvElemCount, out var uvData );
		var uvStride = useFullPrecisionUVs ? 8 : 4;
		if ( uvElemSize != uvStride )
			throw new InvalidDataException( $"Unexpected UV element size {uvElemSize} in {package.PackagePath}" );
		var texCoordVertices = uvElemCount / numTexCoords;
		if ( texCoordVertices < vertexCount )
			throw new InvalidDataException( $"UV count {uvElemCount} too small for {vertexCount} vertices in {package.PackagePath}" );

		geometry.UvChannels = new UeVector2[numTexCoords][];
		for ( var ch = 0; ch < numTexCoords; ch++ ) geometry.UvChannels[ch] = new UeVector2[vertexCount];
		for ( var i = 0; i < vertexCount; i++ )
		{
			for ( var ch = 0; ch < numTexCoords; ch++ )
			{
				var offset = uvData + ( i * numTexCoords + ch ) * uvStride;
				UeVector2 uv;
				if ( useFullPrecisionUVs )
				{
					uv = new UeVector2(
						BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( offset ) ),
						BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( offset + 4 ) ) );
				}
				else
				{
					var u = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( offset ) );
					var v = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( offset + 2 ) );
					uv = new UeVector2( (float)BitConverter.UInt16BitsToHalf( u ), (float)BitConverter.UInt16BitsToHalf( v ) );
				}
				geometry.UvChannels[ch][i] = uv;
			}
		}
		geometry.Uvs = geometry.UvChannels[0];

		// FColorVertexBuffer
		if ( cursor + 2 > end ) throw new InvalidDataException( $"Truncated color buffer flags in {package.PackagePath}" );
		var colorGlobalStrip = data[cursor++];
		var colorClassStrip = data[cursor++];
		Ue4Package.ReadInt( data, ref cursor ); // Stride
		var colorCount = Ue4Package.ReadInt( data, ref cursor );
		if ( ( colorGlobalStrip & 2 ) == 0 && colorCount > 0 )
			SkipBulkArray( data, ref cursor, end, package.PackagePath, "vertex colors" );

		// FRawStaticIndexBuffer
		var is32Bit = Ue4Package.ReadInt( data, ref cursor ) != 0;
		ReadBulkArrayBounds( data, ref cursor, end, package.PackagePath, "indices", out var indexElemSize, out var indexByteCount, out var indexData );
		if ( indexElemSize != 1 || indexByteCount <= 0 )
			throw new InvalidDataException( $"Unexpected index buffer layout in {package.PackagePath}: size={indexElemSize} bytes={indexByteCount}" );

		if ( is32Bit )
		{
			if ( indexByteCount % 4 != 0 ) throw new InvalidDataException( $"32-bit index buffer is not a multiple of 4 in {package.PackagePath}" );
			var count = indexByteCount / 4;
			geometry.Indices = new uint[count];
			for ( var i = 0; i < count; i++ )
				geometry.Indices[i] = BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( indexData + i * 4 ) );
		}
		else
		{
			if ( indexByteCount % 2 != 0 ) throw new InvalidDataException( $"16-bit index buffer is not a multiple of 2 in {package.PackagePath}" );
			var count = indexByteCount / 2;
			geometry.Indices = new uint[count];
			for ( var i = 0; i < count; i++ )
				geometry.Indices[i] = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( indexData + i * 2 ) );
		}

		// Validate sections and compute bounds.
		foreach ( var section in geometry.Sections )
		{
			if ( section.FirstIndex < 0 || section.NumTriangles < 0 || (long)section.FirstIndex + section.NumTriangles * 3L > geometry.Indices.Length )
				throw new InvalidDataException( $"Section index range {section.FirstIndex}+{section.NumTriangles * 3} exceeds {geometry.Indices.Length} indices in {package.PackagePath}" );
			var endIndex = section.FirstIndex + section.NumTriangles * 3;
			for ( var i = section.FirstIndex; i < endIndex; i++ )
				if ( geometry.Indices[i] >= geometry.Positions.Length )
					throw new InvalidDataException( $"Index {geometry.Indices[i]} out of range in {package.PackagePath}" );
		}

		var min = new UeVector3( float.MaxValue, float.MaxValue, float.MaxValue );
		var max = new UeVector3( float.MinValue, float.MinValue, float.MinValue );
		foreach ( var p in geometry.Positions )
		{
			min.X = MathF.Min( min.X, p.X ); min.Y = MathF.Min( min.Y, p.Y ); min.Z = MathF.Min( min.Z, p.Z );
			max.X = MathF.Max( max.X, p.X ); max.Y = MathF.Max( max.Y, p.Y ); max.Z = MathF.Max( max.Z, p.Z );
		}
		geometry.BoundsMin = min;
		geometry.BoundsMax = max;

		geometry.MaterialPackages = ReadMaterialPackages( package, props, geometry.Sections );
		return geometry;
	}

	static string?[] ReadMaterialPackages( Ue4Package package, UeStruct props, List<UeMeshSection> sections )
	{
		var slots = new List<string?>();
		var staticMaterials = props.Find( "StaticMaterials" );
		if ( staticMaterials is { Kind: UePropertyKind.Array, Elements: not null } )
		{
			foreach ( var element in staticMaterials.Elements )
			{
				string? material = null;
				if ( element.Struct != null && element.Struct.TryGet( "MaterialInterface", out var mat ) && mat.ObjectRef != 0 )
					material = package.ResolveObjectPackagePath( mat.ObjectRef );
				slots.Add( material );
			}
		}
		else
		{
			var materials = props.Find( "Materials" );
			if ( materials is { Kind: UePropertyKind.Array, Elements: not null } )
			{
				foreach ( var element in materials.Elements )
					slots.Add( element.ObjectRef != 0 ? package.ResolveObjectPackagePath( element.ObjectRef ) : null );
			}
		}

		// Indexed by material slot; sections reference these through MaterialIndex.
		return slots.ToArray();
	}

	static void ReadBulkArrayBounds( byte[] data, ref int cursor, int end, string package, string what, out int elementSize, out int elementCount, out int dataStart )
	{
		if ( cursor + 8 > end ) throw new InvalidDataException( $"Truncated {what} bulk array in {package}" );
		elementSize = Ue4Package.ReadInt( data, ref cursor );
		elementCount = Ue4Package.ReadInt( data, ref cursor );
		if ( elementSize < 0 || elementCount < 0 )
			throw new InvalidDataException( $"Negative {what} bulk array size in {package}" );
		var bytes = checked( (long)elementSize * elementCount );
		if ( bytes > int.MaxValue || cursor + bytes > data.Length - 8 )
			throw new InvalidDataException( $"{what} bulk array exceeds export in {package}" );
		dataStart = cursor;
		cursor = checked( cursor + (int)bytes );
	}

	static void SkipBulkArray( byte[] data, ref int cursor, int end, string package, string what )
	{
		ReadBulkArrayBounds( data, ref cursor, end, package, what, out _, out _, out _ );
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
