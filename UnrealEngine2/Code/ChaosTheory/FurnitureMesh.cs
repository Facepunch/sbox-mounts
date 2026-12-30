using System;
using System.Collections.Generic;
using System.IO;
using UnrealEngine2.Formats;

namespace UnrealEngine2.ChaosTheory;

// This branch of UE2 uses a single packed vertex stream and embeds a
// material reference in every section instead of indexing a skin array.
internal sealed record FurnitureMesh( string Name, int Offset, int VertexCount, int IndexOffset, int IndexCount, List<FurnitureMesh.Section> Sections )
{
	internal const int Stride = 28;

	internal readonly record struct Section( string Surface, bool Strip, int First, int Primitives )
	{
		internal IEnumerable<(int A, int B, int C)> Triangles( byte[] data, int indexOffset )
		{
			int Index( int i ) => BitConverter.ToUInt16( data, indexOffset + 2 * i );
			for ( int i = 0; i < Primitives; i++ )
			{
				int at = First + (Strip ? i : i * 3);
				int a = Index( at ), b = Index( at + 1 ), c = Index( at + 2 );
				if ( a == b || a == c || b == c ) continue;
				if ( Strip && (i & 1) != 0 ) (a, b) = (b, a);
				yield return (a, b, c);
			}
		}
	}

	internal byte[] Read( Stream file )
	{
		file.Position = Offset;
		var bytes = new byte[IndexOffset + IndexCount * 2];
		file.ReadExactly( bytes );
		return bytes;
	}

	internal static FurnitureMesh Parse( MemoryStream stream, UmdArchive.Entry entry, UnrealPackage package, UnrealPackage.Export export )
	{
		string name = package.ObjectPath( export.Object, entry.Name ).ToLowerInvariant();
		string group = name.Split( '/' )[1];
		if ( group is not ("furniture" or "furnitures") || name.EndsWith( "_col" ) ||
			!FurnitureCatalog.ValidPath( name ) ) return null;

		using var reader = new ExportReader( stream, package, export );
		while ( reader.ReadTag( out var tag ) ) stream.Position = tag.End;
		reader.Skip( 41 ); // Primitive bounds

		int vertexCount = reader.ReadIndex();
		if ( vertexCount is < 4 or > 65536 ) return null;
		int vertices = (int)stream.Position;
		reader.Skip( vertexCount * Stride + 4 );

		int indexCount = reader.ReadIndex();
		if ( indexCount is < 3 or > 3000000 ) return null;
		int indices = (int)stream.Position;
		reader.Skip( indexCount * 2 + 4 );
		reader.SkipArray( 2 ); // Wireframe indices
		reader.Skip( 8 );
		if ( reader.ReadInt32() != 0 )
		{
			reader.SkipArray( 4 );
			reader.Skip( 4 );
		}

		int count = reader.ReadIndex();
		if ( count is < 1 or > 256 ) return null;
		var sections = new List<Section>( count );
		for ( int i = 0; i < count; i++ )
		{
			reader.Skip( 4 );
			int strip = reader.ReadInt32();
			int first = reader.ReadUInt16();
			int low = reader.ReadUInt16(), high = reader.ReadUInt16();
			reader.Skip( 2 ); // Faces excluding degenerate strip triangles
			int primitives = reader.ReadUInt16();
			reader.Skip( 4 );
			int material = reader.ReadIndex();
			int used = strip == 1 ? primitives + 2 : primitives * 3;
			if ( stream.Position > reader.End || strip is not (0 or 1) || low > high || high >= vertexCount ||
				primitives == 0 || first + used > indexCount || material == 0 ) return null;

			string surface = package.ObjectPath( material, entry.Name ).ToLowerInvariant();
			sections.Add( new Section( surface, strip == 1, first, primitives ) );
		}

		return new FurnitureMesh( name, entry.Offset + vertices, vertexCount, indices - vertices, indexCount, sections );
	}
}
