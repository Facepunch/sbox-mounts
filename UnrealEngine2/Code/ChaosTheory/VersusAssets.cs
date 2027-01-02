using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnrealEngine2.Formats;
using Link = UnrealEngine2.ChaosTheory.VersusCatalog.Link;

namespace UnrealEngine2.ChaosTheory;

// Keep package data only while constructing one scene. No copies of the
// original files, mesh indices or image data are needed in the mount.
internal sealed class VersusAssets
{
	internal sealed record Image( string Name, int Width, int Height, int Format, byte[] Data, int Offset, int Size, bool Masked );
	internal Dictionary<string, StaticMesh> Models { get; } = new();
	internal Dictionary<string, Image> Images { get; } = new();

	readonly Dictionary<VersusPackage, byte[]> buffers = new();
	readonly Dictionary<string, VersusPackage> sources = new();
	readonly Dictionary<int, VersusPackage> roots;
	readonly Dictionary<int, Link> aliases = new();
	readonly VersusPackage scene;
	readonly VersusCatalog catalog;
	readonly Func<string, Stream> open;

	internal VersusAssets( VersusCatalog catalog, VersusPackage scene, Func<string, Stream> open )
	{
		this.catalog = catalog;
		this.scene = scene;
		this.open = open;
		roots = catalog.ForLevel( scene );
	}

	byte[] Data( VersusPackage library )
	{
		if ( buffers.TryGetValue( library, out var buffer ) ) return buffer;
		using var file = open( library.File );
		return buffers[library] = VersusPackage.Read( file );
	}

	Link Find( VersusPackage library, int id ) =>
		library == scene && aliases.TryGetValue( id, out var other ) ? other : catalog.Resolve( library, id, roots );

	internal void MatchClub( Dictionary<int, int> vertexCounts )
	{
		// The editor layout omits lighting instances. Its mesh references
		// still use the same symbols as the retail layout.
		if ( vertexCounts.Count == 0 )
		{
			using var file = open( $"{VersusCatalog.Folder}/Maps/{Path.GetFileName( scene.File )}" );
			var bytes = VersusPackage.Read( file, true );
			ClubImports.ReadCounts( scene, bytes, vertexCounts );
		}
		ClubImports.Match( scene, catalog.Packages, aliases, vertexCounts, entry => ReadModel( entry, true ).VertexCount );
	}

	internal Stream OpenModel( string key ) => new MemoryStream( Data( sources[key] ), writable: false );

	internal string Model( int id )
	{
		var entry = Find( scene, id );
		if ( entry.Id <= 0 || entry.Package.Kind( entry.Id ) != 146 )
			throw new InvalidDataException( $"Unresolved mesh in {scene.Name}." );
		string key = entry.Key;
		if ( !Models.ContainsKey( key ) )
		{
			Models.Add( key, ReadModel( entry ) );
			sources.Add( key, entry.Package );
		}
		return key;
	}

	StaticMesh ReadModel( Link entry, bool geometryOnly = false )
	{
		var (library, id) = entry;
		using var reader = library.Open( Data( library ), id );
		var stream = reader.BaseStream;
		int Count( int max )
		{
			int n = reader.ReadIndex();
			return n >= 0 && n <= max ? n : throw new InvalidDataException( "Invalid mesh count." );
		}

		var materials = new List<int>();
		foreach ( var tag in library.Properties( reader ) )
		{
			if ( tag.Key != 42 || tag.Type != 9 ) continue;
			int count = Count( 1024 );
			for ( int i = 0; i < count; i++ )
			{
				int material = 0;
				foreach ( var child in library.Properties( reader ) )
					if ( child.Key == 157817 && child.Type == 5 ) material = reader.ReadIndex();
				materials.Add( material );
			}
		}

		stream.Position += 41;
		int total = Count( 1024 );
		var sections = new List<StaticMesh.Section>();
		for ( int i = 0; i < total; i++ )
		{
			int strip = reader.ReadInt32();
			int first = reader.ReadUInt16();
			stream.Position += 6; // Vertex range and visible faces
			int primitives = reader.ReadUInt16();
			if ( strip is not (0 or 1) ) throw new InvalidDataException( "Invalid triangle list." );
			string surface = geometryOnly ? null : Material( library, materials.ElementAtOrDefault( i ) );
			sections.Add( new( surface, strip == 1, first, primitives ) );
		}

		int vertices = Count( 65536 );
		int start = (int)stream.Position;
		stream.Position += vertices * 24 + 4;
		for ( int i = 0; i < 2; i++ )
		{
			int colors = Count( 65536 );
			stream.Position += colors * 4 + 4;
		}
		int channels = Count( 16 ), uv = 0;
		for ( int i = 0; i < channels; i++ )
		{
			int size = Count( 65536 );
			if ( i == 0 && size == vertices ) uv = (int)stream.Position - start;
			stream.Position += size * 8 + 8;
		}
		int indices = Count( 3000000 );
		if ( uv == 0 || total == 0 || vertices < 3 || indices < 3 || indices * 2 > stream.Length - stream.Position ||
			sections.Any( s => s.First + (s.Strip ? s.Primitives + 2 : s.Primitives * 3) > indices ) )
			throw new InvalidDataException( "Incomplete Versus mesh." );
		return new StaticMesh( entry.Key, library[id].Offset + start, vertices, (int)stream.Position - start, indices, sections, uv );
	}

	internal string Material( VersusPackage package, int id )
	{
		var entry = Find( package, id );
		if ( entry.Id == 0 ) return "plain";
		var image = Resolve( entry, 0 );
		return image?.Name ?? "plain";
	}

	readonly Dictionary<Link, Image> resolved = new();

	Image Resolve( Link entry, int depth )
	{
		if ( entry.Id == 0 || depth > 8 ) return null;
		if ( resolved.TryGetValue( entry, out var image ) ) return image;
		var (package, id) = entry;
		using var reader = package.Open( Data( package ), id );
		if ( package.Kind( id ) == 556 )
		{
			image = ReadImage( package, id, reader, entry.Key );
			Images.Add( entry.Key, image );
			return resolved[entry] = image;
		}

		// Follow the diffuse stage before falling back to one of a layered
		// material's other texture inputs.
		var inputs = new List<(int Weight, int Id)>();
		foreach ( var tag in package.Properties( reader ) )
		{
			if ( tag.Type != 5 ) continue;
			int weight = tag.Key switch
			{
				1286796 => 0,
				1286809 => 1,
				157817 => 2,
				1286810 => 3,
				1286799 => 4,
				1286800 => 5,
				1286860 => 6,
				1286859 => 7,
				_ => -1
			};
			if ( weight >= 0 ) inputs.Add( (weight, reader.ReadIndex()) );
		}
		foreach ( var input in inputs.OrderBy( x => x.Weight ) )
		{
			image = Resolve( Find( package, input.Id ), depth + 1 );
			if ( image is not null ) break;
		}
		return resolved[entry] = image;
	}

	Image ReadImage( VersusPackage package, int id, BinaryReader reader, string name )
	{
		int format = 0, palette = 0;
		bool masked = false;
		foreach ( var tag in package.Properties( reader ) )
		{
			if ( tag.Key is 1283445 or 1289587 && tag.Type == 1 ) format = reader.ReadByte();
			if ( tag.Key == 157818 && tag.Type == 5 ) palette = reader.ReadIndex();
			if ( tag.Key is 1286748 or 1286749 && tag.Type == 3 ) masked = tag.Enabled;
		}

		int levels = reader.ReadIndex();
		reader.ReadUInt32();
		int size = reader.ReadIndex();
		var stream = reader.BaseStream;
		if ( levels is < 1 or > 24 || size < 1 || size > stream.Length - stream.Position - 8 )
			throw new InvalidDataException( "Invalid Versus texture range." );
		int offset = package[id].Offset + (int)stream.Position;
		stream.Position += size;
		int width = reader.ReadInt32(), height = reader.ReadInt32();
		if ( width is < 1 or > 8192 || height is < 1 or > 8192 ) throw new InvalidDataException( "Invalid Versus image size." );
		if ( size * 2 == width * height || format == 12 ) format = 3;
		int bytes = format switch
		{
			0 or 7 or 8 => width * height,
			3 => width * height / 2,
			5 => width * height * 4,
			_ => 0
		};
		if ( size != bytes ) throw new InvalidDataException( "Invalid Versus pixel data." );
		var data = Data( package );
		if ( format == 0 )
		{
			using var colors = package.Open( data, palette );
			foreach ( var _ in package.Properties( colors ) ) { }
			int count = colors.ReadIndex();
			if ( count is < 1 or > 256 ) throw new InvalidDataException( "Bad palette size." );
			var values = colors.ReadBytes( count * 4 );
			var pixels = new byte[size * 4];
			for ( int i = 0; i < size; i++ )
			{
				int index = data[offset + i];
				if ( index >= count ) throw new InvalidDataException( "Bad palette index." );
				Array.Copy( values, index * 4, pixels, i * 4, 4 );
			}
			return new( name, width, height, 5, pixels, 0, pixels.Length, masked );
		}
		return new( name, width, height, format, data, offset, size, masked );
	}
}
