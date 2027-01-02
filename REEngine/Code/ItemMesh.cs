using System;
using System.Collections.Generic;
using System.IO;

namespace REEngine;

/// <summary>Item and scenery geometry for MESH 240424828.</summary>
internal sealed class ItemMesh
{
	internal readonly record struct Section( string Material, int Index, int Count, int Vertex );
	internal readonly List<Section> Sections = new();
	internal readonly int Positions, Normals, TexCoords;
	internal readonly int VertexCount;
	internal readonly bool Rigid;

	internal ItemMesh( AssetData file, bool scenery = false, int level = 0 )
	{
		if ( file.I32( 0 ) != 0x4853454d || file.I32( 4 ) != 240423829 || file.I32( 8 ) != file.Length )
			throw new InvalidDataException( "Unsupported MESH header" );

		int main = file.Address( 32, 64 );
		int buffer = file.Address( 72, 40 );
		int materialCount = file.Byte( main + 1 );
		int materialIds = file.Address( 112, materialCount * 2 );
		int nameCount = file.U16( 20 );
		int names = file.Address( 136, nameCount * 8 );
		if ( file.Byte( main ) == 0 || file.Byte( main + 6 ) != 0 )
			throw new InvalidDataException( "Expected a mesh with 16-bit indices" );

		// The element offsets are relative to the vertex buffer. Normals and
		// tangents share a stream, with signed byte components for each.
		int vertices = file.Address( buffer + 8 );
		int indexOffset = file.I32( buffer + 28 );
		int indices = file.Range( (long)vertices + indexOffset, 0 );
		int elements = file.U16( buffer + 32 );
		int table = file.Address( buffer, elements * 8 );
		int Stream( int kind, int stride )
		{
			for ( int i = 0; i < elements; i++ )
			{
				int field = table + 8 * i;
				if ( file.U16( field ) != kind || file.U16( field + 2 ) != stride ) continue;
				int start = file.I32( field + 4 );
				if ( start >= 0 && start < indexOffset ) return vertices + start;
			}

			throw new InvalidDataException( $"Missing vertex stream {kind}" );
		}

		Positions = Stream( 0, 12 );
		Normals = Stream( 1, 8 );
		TexCoords = Stream( 2, 4 );
		VertexCount = (Normals - Positions) / 12;
		if ( VertexCount <= 0 || VertexCount > (scenery ? 4500000 : 500000) || (Normals - Positions) % 12 != 0 ||
			Normals + VertexCount * 8 > TexCoords || TexCoords + VertexCount * 4 > indices )
			throw new InvalidDataException( "Invalid item vertex buffers" );

		int weights = scenery ? 0 : Stream( 4, 16 );
		if ( !scenery && (weights < TexCoords + VertexCount * 4 || weights + VertexCount * 16L > indices) )
			throw new InvalidDataException( "Invalid item weights" );

		Rigid = true;
		if ( scenery )
		{
			// Only unskinned level geometry is eligible for a standalone prop.
			for ( int i = 0; i < elements; i++ )
				if ( file.U16( table + 8 * i ) == 4 ) Rigid = false;
		}
		int levels = file.Byte( main );
		if ( level < 0 || level >= levels ) throw new InvalidDataException( "Invalid detail level" );
		int lod = file.Address( file.Address( main + 56, levels * 8 ) + 8 * level, 16 );
		int groups = file.Byte( lod );
		int list = file.Address( lod + 8, groups * 8 );
		int total = 0;
		for ( int i = 0; i < groups; i++ )
		{
			int group = file.Address( list + 8 * i, 16 );
			int parts = file.Byte( group + 1 );
			file.Range( group + 16, 32 * parts );
			for ( int j = 0; j < parts; j++ )
			{
				int part = group + 16 + 32 * j;
				int material = file.Byte( part );
				int count = file.I32( part + 8 );
				int start = file.I32( part + 12 );
				int vertex = file.I32( part + 16 );
				if ( count == 0 ) continue;
				if ( material >= materialCount || start < 0 || vertex < 0 || vertex >= VertexCount ||
					count < 0 || count % 3 != 0 || count > (scenery ? 6000000 : 1500000) - total )
					throw new InvalidDataException( "Invalid item section" );

				total += count;
				int id = file.U16( materialIds + 2 * material );
				if ( id >= nameCount ) throw new InvalidDataException( "Invalid mesh material" );
				var name = file.Name( names + id * 8 );
				int first = file.Range( indices + 2L * start, 2L * count );
				// Articulated items can contain several disconnected parts
				// or an extended bind pose. Only publish rigid root meshes.
				for ( int k = 0; k < count; k++ )
				{
					int v = vertex + file.U16( first + 2 * k );
					if ( v >= VertexCount ) throw new InvalidDataException( "Invalid vertex index" );
					if ( scenery ) continue;
					int skin = weights + v * 16;
					if ( file.Byte( skin ) != 0 || file.Byte( skin + 8 ) != 255 ) Rigid = false;
				}

				Sections.Add( new Section( name, first, count, vertex ) );
			}
		}

		if ( Sections.Count == 0 ) throw new InvalidDataException( "No drawable sections" );
	}
}
