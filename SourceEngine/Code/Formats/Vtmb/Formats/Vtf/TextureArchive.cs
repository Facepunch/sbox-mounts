using System;
using System.Collections.Generic;
using System.IO;

namespace Source1.Vtmb;

/// <summary>
/// Presents each indexed <c>.tth</c>/<c>.ttz</c> pair as the <c>.vtf</c> it encodes, so materials,
/// decals and texture loaders resolve Bloodlines textures like any other Source texture.
/// </summary>
internal sealed class TextureArchive( IReadOnlyDictionary<string, SourceGameMount.SourceFile> files ) : Source1.IContentArchive
{
	public static string HeaderPath( string vtfPath ) => Path.ChangeExtension( vtfPath, ".tth" );

	public IEnumerable<string> GetFilePaths() => [];

	/// <summary>The texture's VTF header and low-resolution data, read without inflating the payload.</summary>
	public Stream OpenFileHeader( string path, int length ) => OpenHeader( path );

	public Stream OpenHeader( string path )
	{
		var header = HeaderPath( path );
		if ( !files.TryGetValue( header, out var tth ) )
			throw new FileNotFoundException( $"Texture header '{header}' was not found.", header );
		using var stream = tth.Open();
		return TthFile.OpenVtfHeader( stream, header );
	}

	public Stream OpenFile( string path )
	{
		var header = HeaderPath( path );
		if ( !files.TryGetValue( header, out var tth ) )
			throw new FileNotFoundException( $"Texture header '{header}' was not found.", header );

		byte[] headerBytes;
		using ( var stream = tth.Open() )
		{
			if ( stream.Length > 64 * 1024 * 1024 )
				throw new InvalidDataException( $"{header}: texture header is too large." );
			headerBytes = new byte[stream.Length];
			stream.ReadExactly( headerBytes );
		}

		using var payload = files.TryGetValue( Path.ChangeExtension( path, ".ttz" ), out var ttz ) ? ttz.Open() : null;
		return new MemoryStream( TthFile.ToVtf( headerBytes, payload, header ), writable: false );
	}

	public void Dispose()
	{
	}
}
