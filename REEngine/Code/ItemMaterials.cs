using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace REEngine;

internal static class ItemMaterials
{
	// MDF2 version 40 stores two string pointers in each texture binding,
	// one for the shader input and one for the path relative to natives/stm.
	internal static Dictionary<string, string> Read( AssetData data )
	{
		var result = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		if ( data.I32( 0 ) != 0x46444d || data.U16( 4 ) != 1 )
			throw new InvalidDataException( "Unsupported MDF header" );

		int count = data.U16( 6 );
		const int stride = 100;
		data.Range( 16, count * stride );
		for ( int i = 0; i < count; i++ )
		{
			int material = 16 + i * stride;
			string name = data.Name( material, true );
			if ( !name.EndsWith( "_Default", StringComparison.OrdinalIgnoreCase ) ) continue;

			int textures = data.I32( material + 20 );
			if ( textures is < 1 or > 128 ) continue;

			int table = data.Address( material + 60, textures * 32 );
			for ( int j = 0; j < textures; j++ )
			{
				int binding = table + j * 32;
				if ( data.Name( binding, true ) is not ("BaseDielectricMap" or "BaseMap") ) continue;

				var path = data.Name( binding + 16, true ).Replace( '\\', '/' ).ToLowerInvariant();
				if ( !path.EndsWith( ".tex" ) ) continue;
				path = path[..^4];
				if ( path.Length is > 0 and <= 180 && !path.StartsWith( '/' ) &&
					path.All( c => char.IsAsciiLetterOrDigit( c ) || c is '/' or '_' or '-' ) )
					result[name] = path;
				break;
			}
		}

		return result;
	}
}
