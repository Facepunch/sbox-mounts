using System;
using System.IO;
using static System.Buffers.Binary.BinaryPrimitives;

namespace UnrealEngine2.Formats;

internal sealed record UnrealStaticMesh( Section[] Sections, int[] Materials, MeshVertex[] Vertices, Color32[] Colors,
	MeshUvChannel[] Uvs, ushort[] Indices, int[] CollisionIndices, bool UseVertexColor )
{
	public static UnrealStaticMesh Read( Stream stream, UnrealPackage package, UnrealPackage.Export export )
	{
		using var reader = new ExportReader( stream, package, export );
		int[] materials = [];
		bool vertexColor = false;
		while ( reader.ReadTag( out var tag ) )
		{
			if ( tag.Name == "Materials" ) materials = reader.ReadArray( tag, ReadSlot );
			if ( tag.Name == "UseVertexColor" ) vertexColor = tag.BoolValue;
			stream.Position = tag.End;
		}

		reader.Skip( 41 ); // Primitive bounding box and sphere.
		var sections = reader.ReadArray( 14, () => new Section( reader.ReadInt32(), reader.ReadUInt16(), reader.ReadUInt16(),
			reader.ReadUInt16(), reader.ReadUInt16(), reader.ReadUInt16() ) );
		reader.Skip( 25 ); // Render bounds.
		var vertices = reader.ReadPackedArray( 24, b => new MeshVertex( Vector( b ), Vector( b[12..] ) ) );
		reader.ReadInt32(); // Each render stream ends with a revision.
		// The second stream preserves material alpha when vertex RGB lighting is disabled.
		if ( !vertexColor )
		{
			reader.SkipArray( 4 );
			reader.ReadInt32();
		}
		var colors = reader.ReadColors();
		reader.ReadInt32();
		if ( vertexColor )
		{
			reader.SkipArray( 4 );
			reader.ReadInt32();
		}
		var uvs = reader.ReadArray( 9, ReadUvs );
		var indices = reader.ReadPackedArray( 2, ReadUInt16LittleEndian );
		reader.ReadInt32();
		reader.SkipArray( 2 ); // Wireframe edge indices.
		reader.ReadInt32();
		if ( stream.Position > reader.End ) throw new InvalidDataException( "Incomplete static mesh." );
		if ( sections.Length != materials.Length ) throw new InvalidDataException( "Invalid section material count." );
		foreach ( var channel in uvs )
			if ( channel.Coordinates.Length != vertices.Length ) throw new InvalidDataException( "Incomplete UV channel." );
		foreach ( var section in sections )
		{
			if ( section.PrimitiveCount == 0 ) continue;
			int count = section.IsStrip == 0 ? section.PrimitiveCount * 3 : section.PrimitiveCount + 2;
			if ( section.MaxVertex >= vertices.Length || section.FirstIndex + count > indices.Length )
				throw new InvalidDataException( "Section exceeds its render buffers." );
			foreach ( int index in indices.AsSpan( section.FirstIndex, count ) )
				if ( index < section.MinVertex || index > section.MaxVertex ) throw new InvalidDataException( "Invalid section vertex index." );
		}
		reader.ReadIndex(); // Optional simple collision model. Detailed triangles follow either way.
		// From version 126 (UT2004 and Killing Floor) collision is a kDOP tree over render vertices.
		var collision = package.Version >= 126 ? ReadKdopIndices() : ReadCollisionIndices();
		return new( sections, materials, vertices, colors, uvs, indices, collision, vertexColor );

		int[] ReadCollisionIndices()
		{
			int count = reader.ReadIndex();
			if ( count < 0 || (long)count * 68 > reader.End - stream.Position )
				throw new InvalidDataException( "Invalid collision triangle count." );
			var triangles = new int[checked(count * 3)];
			for ( int i = 0; i < triangles.Length; i += 3 )
			{
				reader.Skip( 64 ); // Triangle plane and three edge planes.
				for ( int j = i; j < i + 3; j++ )
				{
					int index = reader.ReadIndex();
					if ( (uint)index >= (uint)vertices.Length ) throw new InvalidDataException( "Invalid collision vertex index." );
					triangles[j] = index;
				}
				reader.ReadIndex(); // Material slot.
			}
			if ( stream.Position > reader.End ) throw new InvalidDataException( "Collision triangles exceed the export." );
			return triangles;
		}

		int[] ReadKdopIndices()
		{
			reader.SkipArray( 32 ); // kDOP nodes: 6-float bounds, leaf flag and two child or triangle indices.
			int count = reader.ReadIndex();
			if ( count < 0 || (long)count * 8 > reader.End - stream.Position )
				throw new InvalidDataException( "Invalid collision triangle count." );
			var triangles = new int[checked(count * 3)];
			for ( int i = 0; i < triangles.Length; i += 3 )
			{
				for ( int j = i; j < i + 3; j++ )
				{
					int index = reader.ReadUInt16();
					if ( index >= vertices.Length ) throw new InvalidDataException( "Invalid collision vertex index." );
					triangles[j] = index;
				}
				reader.ReadUInt16(); // Material slot.
			}
			return triangles;
		}

		static Vector3 Vector( ReadOnlySpan<byte> b ) => new( ReadSingleLittleEndian( b ), ReadSingleLittleEndian( b[4..] ), ReadSingleLittleEndian( b[8..] ) );

		int ReadSlot()
		{
			int material = 0;
			while ( reader.ReadTag( out var field ) )
			{
				if ( field.Name == "Material" ) material = reader.ReadIndex();
				stream.Position = field.End;
			}
			return material;
		}

		MeshUvChannel ReadUvs()
		{
			var values = reader.ReadPackedArray( 8, b => new Vector2( ReadSingleLittleEndian( b ), ReadSingleLittleEndian( b[4..] ) ) );
			int channel = reader.ReadInt32();
			reader.ReadInt32();
			return new( channel, values );
		}
	}
}

internal readonly record struct Section( int IsStrip, ushort FirstIndex, ushort MinVertex, ushort MaxVertex, ushort TriangleCount, ushort PrimitiveCount );
internal readonly record struct MeshVertex( Vector3 Position, Vector3 Normal );
internal readonly record struct MeshUvChannel( int Channel, Vector2[] Coordinates );
