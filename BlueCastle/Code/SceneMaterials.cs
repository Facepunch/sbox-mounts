using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace BlueCastle;

internal static class SceneMaterials
{
	// DR2 material slots contain a name. DR3 instead looks the name up
	// in the scene's string table by its lowercase SDBM hash.
	internal static Dictionary<int, string> Read( byte[] data, Dictionary<string, Entry> scene, bool dr3 )
	{
		var names = new Dictionary<uint, string>();
		if ( dr3 && scene.TryGetValue( "TextureNames", out var strings ) )
		{
			var list = strings.View( data );
			if ( list.Length < 4 ) return null;

			int count = BitConverter.ToInt32( list );
			if ( count <= 0 || count > (list.Length - 2) / 2 ) return null;
			int cursor = 2 + count * 2;
			for ( int i = 0; i < count && cursor < list.Length; ++i )
			{
				string name = Text( list[cursor..] ).ToLowerInvariant();
				uint hash = 0;
				foreach ( char c in name ) hash = unchecked(hash * 65599 + c);
				names[hash] = name;
				cursor += name.Length + 1;
			}
		}

		if ( !scene.TryGetValue( "MatArray", out var materials ) ||
			!scene.TryGetValue( "MatTextureInfoArray", out var textureInfo ) ) return null;

		var result = new Dictionary<int, string>();
		int size = dr3 ? 80 : 36;
		int stride = dr3 ? 16 : 100;
		var rows = materials.View( data );
		var inputs = textureInfo.View( data );
		for ( int i = 0; i <= rows.Length - size; i += size )
		{
			int id = BitConverter.ToInt32( rows[i..] );
			int field = i + (dr3 ? 12 : 8);
			int count = BitConverter.ToInt32( rows[field..] );
			int start = BitConverter.ToInt32( rows[(field + 4)..] );
			if ( count is < 1 or > 128 || start < 0 || start > inputs.Length - count * stride ) continue;

			for ( int j = 0; j < count; ++j )
			{
				int slot = start + stride * j;
				string name;
				if ( dr3 )
				{
					if ( !names.TryGetValue( BitConverter.ToUInt32( inputs[(slot + 8)..] ), out name ) ) continue;
				}
				else
				{
					name = Text( inputs.Slice( slot + 4, 48 ) ).ToLowerInvariant();
				}

				if ( !IsBaseColor( name ) ) continue;
				result[id] = name;
				break;
			}
		}

		return result;
	}

	static string Text( ReadOnlySpan<byte> bytes )
	{
		int end = bytes.IndexOf( (byte)0 );
		if ( end is < 0 or > 256 ) throw new InvalidDataException( "Invalid texture name" );
		return Encoding.ASCII.GetString( bytes[..end] );
	}

	static bool IsBaseColor( string name )
	{
		if ( name == "blank_cm" || name.Contains( "blood" ) || name.Contains( "mask" ) ) return false;
		int end = name.Length;
		while ( end > 0 && char.IsAsciiDigit( name[end - 1] ) ) --end;
		var key = name[..end].TrimEnd( '_' );
		return key.EndsWith( "_cm" ) || key.EndsWith( "_color" ) || key.EndsWith( "_albedo" ) || key.EndsWith( "_d" );
	}
}
