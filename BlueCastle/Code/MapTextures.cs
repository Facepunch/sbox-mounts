using System;
using System.Collections.Generic;
using System.IO;

namespace BlueCastle;

// A .tex is itself a BIG. DR2 compresses the individual BCT images,
// whereas DR3 compresses the whole streaming group containing the .tex.
internal sealed class MapTextures
{
	internal readonly record struct Image( byte[] Data, ItemTexture Header );
	readonly Dictionary<string, (byte[] File, Entry Record)> records = new( StringComparer.OrdinalIgnoreCase );

	internal void Add( byte[] bytes )
	{
		if ( bytes.Length < 24 ) return;
		var entries = BigArchive.Open( bytes );
		foreach ( var (name, record) in entries )
		{
			if ( record.Length < 24 ) continue;
			var key = name.EndsWith( ".bct", StringComparison.OrdinalIgnoreCase ) ? name[..^4] : name;
			if ( !records.TryGetValue( key, out var old ) || old.Record.Length < record.Length ) records[key] = (bytes, record);
		}
	}

	internal void AddEmbedded( byte[] package, int depth = 0 )
	{
		if ( depth > 4 ) throw new InvalidDataException( "Too many texture containers." );
		var entries = BigArchive.Open( package );
		if ( entries.ContainsKey( "SceneHeader" ) ) return;
		using var stream = new MemoryStream( package, writable: false );
		foreach ( var (file, record) in entries )
		{
			if ( record.Length < 24 ) continue;
			if ( file.EndsWith( ".tex", StringComparison.OrdinalIgnoreCase ) ) Add( record.Read( stream ) );
			else if ( file.EndsWith( ".big", StringComparison.OrdinalIgnoreCase ) ) AddEmbedded( record.Read( stream ), depth + 1 );
		}
	}

	internal Image? ReadProp( string name )
	{
		if ( Read( name ) is not { } image ) return null;
		return Math.Max( image.Header.Width, image.Header.Height ) > 512 ? image.Header.Extract( image.Data, 512 ) : image;
	}

	internal Image? Read( string name )
	{
		if ( !records.TryGetValue( name, out var source ) ) return null;
		using var stream = new MemoryStream( source.File, writable: false );
		var bytes = source.Record.Read( stream );
		var header = ItemTexture.Read( bytes, new Entry( 0, bytes.Length, bytes.Length, false ) );
		return header is null ? null : new Image( bytes, header );
	}
}
