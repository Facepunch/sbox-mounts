using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace BlueCastle;

// The city streams tiny previews with the models. The corresponding
// higher mips live in .hrt groups, which have separate BIG directories.
internal sealed class CityTextures( Func<string, Stream> open )
{
	readonly record struct Source( string File, Entry Block, Entry Image );
	readonly Dictionary<string, Source> images = new( StringComparer.OrdinalIgnoreCase );
	string lastFile;
	Entry lastBlock;
	byte[] lastData;

	internal void Index()
	{
		const string folder = "data/models/environment/san_paulino/textures/";
		using var headers = open( folder + "texture_headers.hrt" );
		if ( headers is null ) return;
		foreach ( var file in BigArchive.Open( headers ).Keys )
		{
			if ( !file.StartsWith( "textures_" ) || !file.EndsWith( ".hrt" ) || file.IndexOfAny( ['/', '\\', ':'] ) >= 0 ) continue;
			using var stream = open( folder + file );
			if ( stream is null ) continue;
			foreach ( var block in BigArchive.Open( stream ).Values )
			{
				var records = ReadDirectory( stream, block );
				foreach ( var (name, entry) in records )
				{
					if ( !name.EndsWith( ".bct", StringComparison.OrdinalIgnoreCase ) || entry.Compressed || entry.Length < 24 ) continue;
					string key = name[..^4];
					if ( !images.TryGetValue( key, out var old ) || old.Image.Length < entry.Length )
						images[key] = new( folder + file, block, entry );
				}
			}
		}
	}

	// Read only the two leading directories, never the payloads of the
	// thousands of groups that are out of view.
	static Dictionary<string, Entry> ReadDirectory( Stream stream, Entry block )
	{
		if ( !block.Compressed || block.Size < 10 ) throw new InvalidDataException( "Invalid texture group." );
		stream.Position = block.Offset + 6;
		using var inflater = new DeflateStream( stream, CompressionMode.Decompress, leaveOpen: true );
		var files = BigArchive.Open( inflater, block.Length, 0, out int header );
		foreach ( var (name, texture) in files )
		{
			if ( !name.EndsWith( ".tex" ) ) continue;
			if ( texture.Compressed || texture.Offset - header > 16 ) throw new InvalidDataException( "Invalid texture bank." );
			Span<byte> alignment = stackalloc byte[16];
			inflater.ReadExactly( alignment[..(texture.Offset - header)] );
			return BigArchive.Open( inflater, texture.Length, texture.Offset, out _ );
		}
		return new();
	}

	internal MapTextures.Image? Read( string key )
	{
		if ( !images.TryGetValue( key, out var source ) ) return null;
		if ( lastFile != source.File || lastBlock != source.Block )
		{
			using var stream = open( source.File );
			lastData = source.Block.Read( stream );
			lastFile = source.File;
			lastBlock = source.Block;
		}

		var texture = ItemTexture.Read( lastData, source.Image );
		return texture?.Extract( lastData, 512 );
	}
}
