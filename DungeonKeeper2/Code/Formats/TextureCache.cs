using System.Buffers.Binary;

namespace DungeonKeeper2;

/// <summary>
/// The engine texture cache: a directory of names (EngineTextures.dir) into a file of compressed images
/// (EngineTextures.dat). Every mip level is an entry of its own, named after the texture with an
/// "MM" and the level appended. Only the largest is used here, the engine makes its own mips.
/// </summary>
sealed class TextureCache : IDisposable
{
	public readonly record struct Image( int Width, int Height, bool HasAlpha, byte[] Rgba );

	const int EntryHeaderSize = 20;

	readonly Stream _data;
	readonly Dictionary<string, (int Offset, int Level)> _entries = new( StringComparer.OrdinalIgnoreCase );

	public IReadOnlyCollection<string> Names => _entries.Keys;

	public TextureCache( byte[] directory, Stream data )
	{
		_data = data;

		var reader = new ByteReader( directory );
		if ( reader.ReadFixedString( 4 ) != "TCHC" )
			throw new InvalidDataException( "Not a texture cache directory" );

		reader.Position = 12;
		int count = reader.ReadInt32();

		for ( int i = 0; i < count; i++ )
		{
			var name = reader.ReadCString();
			int offset = reader.ReadInt32();
			int level = 0;

			int suffix = name.LastIndexOf( "MM", StringComparison.Ordinal );
			if ( suffix > 0 && int.TryParse( name.AsSpan( suffix + 2 ), out var parsed ) )
			{
				level = parsed;
				name = name[..suffix];
			}

			if ( !_entries.TryGetValue( name, out var existing ) || level < existing.Level )
				_entries[name] = (offset, level);
		}
	}

	public bool Contains( string name ) => _entries.ContainsKey( name );

	/// <summary>Decode a texture, or return null when the cache has no texture of that name.</summary>
	public Image? Decode( string name )
	{
		if ( !_entries.TryGetValue( name, out var entry ) )
			return null;

		var header = Read( entry.Offset, EntryHeaderSize );
		int width = BinaryPrimitives.ReadInt32LittleEndian( header );
		int height = BinaryPrimitives.ReadInt32LittleEndian( header.AsSpan( 4 ) );

		// The size counts from just after itself, so it includes the rest of this header
		int size = BinaryPrimitives.ReadInt32LittleEndian( header.AsSpan( 8 ) ) - 8;
		bool hasAlpha = (BinaryPrimitives.ReadUInt32LittleEndian( header.AsSpan( 16 ) ) >> 7) != 0;

		if ( size <= 0 )
			throw new InvalidDataException( $"Texture '{name}' has no data" );

		var pixels = TextureDecoder.Decode( Read( entry.Offset + EntryHeaderSize, size ), width, height, hasAlpha );
		return new Image( width, height, hasAlpha, pixels );
	}

	byte[] Read( int offset, int size )
	{
		var buffer = new byte[size];

		lock ( _data )
		{
			_data.Seek( offset, SeekOrigin.Begin );
			_data.ReadExactly( buffer );
		}

		return buffer;
	}

	public void Dispose() => _data.Dispose();
}
