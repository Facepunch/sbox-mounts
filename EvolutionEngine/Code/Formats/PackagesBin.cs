using System;
using System.Text;
using EvolutionEngine.Compression;

namespace EvolutionEngine.Formats;

/// <summary>The type tree in /Packages.bin. It holds the parent and properties of every asset, including materials.</summary>
internal sealed class PackagesBin
{
	readonly record struct Entity( string Parent, int Start, int Size, bool Compressed );

	readonly Dictionary<string, Entity> _entities;
	readonly byte[] _texts;
	readonly ZstdDecoder _decoder;

	public PackagesBin( ReadOnlySpan<byte> data )
	{
		var reader = new AssetReader( data );
		reader.Skip( 20 );
		int version = reader.Int32();
		if ( version < 46 ) throw new InvalidDataException( $"Unsupported Packages.bin version {version}" );
		reader.Skip( 4 );

		// Sections are separated by filler whose length comes from a seeded generator.
		ulong seed = (uint)reader.Int32();
		reader.Skip( NextFiller( ref seed, 0xFF ) );
		for ( int i = reader.Count( 6 ); i > 0; i-- )
		{
			reader.String();
			reader.Skip( 2 );
		}
		int folderCount = reader.Count( 9 );
		reader.Skip( NextFiller( ref seed, 0x3FF ) );
		var flags = reader.Bytes( reader.Int32() );
		reader.Skip( NextFiller( ref seed, 0x3FF ) );
		var sizes = reader.Bytes( reader.Int32() );
		reader.Skip( NextFiller( ref seed, 0x3FF ) );
		_texts = reader.Bytes( reader.Int32() ).ToArray();
		int entityCount = reader.Count( 11 );
		reader.Skip( NextFiller( ref seed, 0xF ) );

		int textStart = BitConverter.ToInt32( sizes );
		sizes = sizes[4..];
		_decoder = new ZstdDecoder( _texts.AsSpan( 0, textStart ) );
		_entities = new( entityCount, StringComparer.Ordinal );
		int flag = 0;
		for ( ; folderCount > 0; folderCount-- )
		{
			var folder = reader.String();
			reader.Skip( 1 );
			for ( int i = reader.Count( 11 ); i > 0; i-- )
			{
				var path = folder + reader.String();
				reader.Skip( 3 );
				var parent = reader.String();
				if ( parent.Length > 0 ) parent = ResolvePath( folder, parent );
				int size = 0;
				bool compressed = false;
				if ( NextFlag( flags, ref flag ) )
				{
					size = ReadVarInt( ref sizes );
					compressed = NextFlag( flags, ref flag );
				}
				_entities[path] = new( parent, textStart, size, compressed );
				textStart += size;
			}
		}
		if ( reader.Left != 0 || textStart != _texts.Length ) throw new InvalidDataException( "Packages.bin not fully used" );
	}

	/// <summary>Resolves a name relative to a folder, unless it is absolute.</summary>
	public static string ResolvePath( string folder, string name ) => name.StartsWith( '/' ) ? name : folder + name;

	public static string FolderOf( string path ) => path[..(path.LastIndexOf( '/' ) + 1)];

	public bool Contains( string path ) => _entities.ContainsKey( path );

	/// <summary>The path followed by everything it inherits from, nearest first.</summary>
	public List<string> Lineage( string path )
	{
		var chain = new List<string>();
		for ( ; path.Length > 0 && !chain.Contains( path ) && _entities.TryGetValue( path, out var entity ); path = entity.Parent ) chain.Add( path );
		return chain;
	}

	/// <summary>The properties an asset sets itself, one Key=Value per line.</summary>
	public string ReadText( string path )
	{
		var entity = _entities[path];
		ReadOnlySpan<byte> text = _texts.AsSpan( entity.Start, entity.Size );
		if ( !entity.Compressed ) return Encoding.UTF8.GetString( text );
		int size = ReadVarInt( ref text );
		if ( size > 64 << 20 ) throw new InvalidDataException( $"Implausible property size of {path}" );
		var output = new byte[size];
		_decoder.Decode( text, output );
		return Encoding.UTF8.GetString( output );
	}

	static int NextFiller( ref ulong state, uint mask )
	{
		state = state * 6364136223846793005 + 1442695040888963407;
		return (int)((uint)(state >> 32) & mask);
	}

	static bool NextFlag( ReadOnlySpan<byte> flags, ref int index )
	{
		bool set = (flags[index >> 3] >> (index & 7) & 1) != 0;
		index++;
		return set;
	}

	internal static int ReadVarInt( ref ReadOnlySpan<byte> data )
	{
		int value = 0;
		for ( int shift = 0; shift < 35; shift += 7 )
		{
			byte part = data[0];
			data = data[1..];
			value |= (part & 0x7F) << shift;
			if ( part < 0x80 && value >= 0 ) return value;
		}
		throw new InvalidDataException( "Number too large" );
	}
}
