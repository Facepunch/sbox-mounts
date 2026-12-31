using System;
using System.Buffers.Binary;
using System.Text;
using EvolutionEngine.Compression;

namespace EvolutionEngine.Formats;

/// <summary>The texts of one language in /Languages.bin, grouped by folder.</summary>
internal sealed class LanguageBin
{
	const int CompressedFlag = 0x200;

	readonly byte[] _data;
	readonly ZstdDecoder _decoder;
	readonly int _foldersStart;

	public LanguageBin( byte[] data )
	{
		_data = data;
		var reader = new AssetReader( data );
		reader.Skip( 20 );
		int version = reader.Int32();
		if ( version != 44 ) throw new InvalidDataException( $"Unsupported Languages.bin version {version}" );
		reader.Skip( 4 );
		for ( int i = reader.Count( 4 ); i > 0; i-- ) reader.String(); // language suffixes
		_decoder = new ZstdDecoder( reader.Bytes( reader.Int32() ) );
		_foldersStart = data.Length - reader.Left;
	}

	/// <summary>Finds the text for a tag such as /Lotus/Language/Items/BratonName, or null. This walks the file, which beats indexing it for a few names.</summary>
	public string Find( string tag )
	{
		var folder = PackagesBin.FolderOf( tag );
		var name = tag[folder.Length..];
		var reader = new AssetReader( _data.AsSpan( _foldersStart ) );
		for ( int folders = reader.Count( 12 ); folders > 0; folders-- )
		{
			bool isFolder = reader.String() == folder;
			var texts = reader.Bytes( reader.Int32() );
			for ( int i = reader.Count( 12 ); i > 0; i-- )
			{
				var label = reader.Bytes( reader.Int32() );
				int start = reader.Int32();
				int size = reader.UInt16();
				int flags = reader.UInt16();
				if ( isFolder && Encoding.UTF8.GetString( label ) == name ) return ReadText( texts.Slice( start, size ), (flags & CompressedFlag) != 0 );
			}
		}
		return null;
	}

	string ReadText( ReadOnlySpan<byte> text, bool compressed )
	{
		if ( !compressed ) return Encoding.UTF8.GetString( text );
		var output = new byte[PackagesBin.ReadVarInt( ref text )];
		_decoder.Decode( text, output );
		return Encoding.UTF8.GetString( output );
	}
}
