using System;
using System.Buffers;
using System.Text;

namespace Source1;

internal partial class BspFile
{
	public List<MapEntity> Entities { get; private set; } = [];

	internal static List<MapEntity> ReadMapEntities( Stream bsp, BspHeader header, Stream patch )
		=> ReadEntities( ReadEntityLump( bsp, header, patch ).Decode() );

	internal readonly record struct EntityLump( byte[] Data, int UncompressedSize )
	{
		public byte[] Decode() => UncompressedSize == 0 ? Data : DecodeLump( Data, UncompressedSize );
	}

	internal static EntityLump ReadEntityLump( Stream bsp, BspHeader header, Stream patch )
	{
		if ( patch is not null )
		{
			using var reader = new BinaryReader( patch, Encoding.UTF8, leaveOpen: true );
			var offset = reader.ReadInt32();
			var id = reader.ReadInt32();
			var version = reader.ReadInt32();
			var length = reader.ReadInt32();
			if ( id == 0 )
			{
				if ( offset < 20 || length < 0 || (long)offset + length > patch.Length )
					throw new InvalidDataException( "Invalid BSP entity patch bounds." );
				return new( ReadStoredLump( patch, 0, (offset, length, version, 0) ), 0 );
			}
		}
		return new( ReadStoredLump( bsp, header.Start, header.Lumps[0] ), header.Lumps[0].uncompressedSize );
	}

	internal static string[] ReadDecalTextures( EntityLump lump )
	{
		var bytes = lump.Decode();
		var buffer = ArrayPool<char>.Shared.Rent( Encoding.UTF8.GetMaxCharCount( bytes.Length ) );
		try
		{
			var length = Encoding.UTF8.GetChars( bytes, buffer );
			var reader = new EntityReader( buffer.AsSpan( 0, length ).TrimEnd( '\0' ) );
			var textures = new HashSet<string>( StringComparer.Ordinal );
			while ( reader.BeginEntity() )
			{
				bool decal = false;
				ReadOnlySpan<char> texture = default;
				while ( reader.ReadPair( out var key, out var value ) )
				{
					if ( key.Equals( "classname", StringComparison.OrdinalIgnoreCase ) )
						decal = value is "infodecal" or "info_projecteddecal";
					else if ( key.Equals( "texture", StringComparison.OrdinalIgnoreCase ) )
						texture = value;
				}
				if ( decal && !texture.IsWhiteSpace() )
					textures.Add( texture.ToString() );
			}
			return textures.ToArray();
		}
		finally
		{
			ArrayPool<char>.Shared.Return( buffer );
		}
	}

	internal static List<MapEntity> ReadEntities( byte[] data )
	{
		var reader = new EntityReader( Encoding.UTF8.GetString( data ).AsSpan().TrimEnd( '\0' ) );
		var result = new List<MapEntity>();
		while ( reader.BeginEntity() )
		{
			var values = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			var entries = new List<KeyValuePair<string, string>>();
			while ( reader.ReadPair( out var key, out var value ) )
			{
				var entry = new KeyValuePair<string, string>( key.ToString(), value.ToString() );
				values[entry.Key] = entry.Value;
				entries.Add( entry );
			}
			result.Add( new MapEntity( values, entries ) );
		}

		return result;
	}
}

internal ref struct EntityReader( ReadOnlySpan<char> input )
{
	private readonly ReadOnlySpan<char> text = input;
	private int position;

	public bool BeginEntity()
	{
		if ( !TryRead( out var token, out var structural ) ) return false;
		if ( !structural || token is not "{" )
			throw new InvalidDataException( "BSP entity must start with '{'." );
		return true;
	}

	public bool ReadPair( out ReadOnlySpan<char> key, out ReadOnlySpan<char> value )
	{
		value = default;
		if ( !TryRead( out key, out var structural ) )
			throw new InvalidDataException( "Unterminated BSP entity." );
		if ( structural && key is "}" ) return false;
		if ( structural || !TryRead( out value, out structural ) || structural )
			throw new InvalidDataException( "BSP entity must contain key/value pairs." );
		return true;
	}

	private bool TryRead( out ReadOnlySpan<char> token, out bool structural )
	{
		token = default;
		structural = false;
		while ( position < text.Length )
		{
			if ( char.IsWhiteSpace( text[position] ) )
			{
				position++;
				continue;
			}

			if ( text[position] == '/' && position + 1 < text.Length && text[position + 1] == '/' )
			{
				while ( position < text.Length && text[position] != '\n' )
				{
					if ( text[position++] == '\0' )
						throw new InvalidDataException( "Unexpected null in a BSP entity comment." );
				}

				continue;
			}

			break;
		}

		if ( position == text.Length )
			return false;
		var first = text[position++];
		if ( first == '\0' )
			throw new InvalidDataException( "Unexpected null in a BSP entity token." );
		if ( first is '{' or '}' )
		{
			token = text.Slice( position - 1, 1 );
			structural = true;
			return true;
		}

		if ( first != '"' )
		{
			var start = position - 1;
			while ( position < text.Length && !char.IsWhiteSpace( text[position] ) && text[position] is not '{' and not '}' )
			{
				if ( text[position++] == '\0' )
					throw new InvalidDataException( "Unexpected null in a BSP entity token." );
			}

			token = text[start..position];
			return true;
		}

		var segmentStart = position;
		while ( position < text.Length )
		{
			var c = text[position++];
			if ( c == '"' )
			{
				token = text[segmentStart..(position - 1)];
				return true;
			}

			if ( c == '\0' )
				throw new InvalidDataException( "Unexpected null in a BSP entity value." );
		}

		throw new InvalidDataException( "Unterminated quoted BSP entity value." );
	}
}
