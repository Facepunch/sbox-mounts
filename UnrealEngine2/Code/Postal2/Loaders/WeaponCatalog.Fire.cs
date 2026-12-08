using Sandbox;
using System;
using System.IO;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed partial class WeaponCatalog
{
	static int ReadFireDetail( BaseFileSystem files )
	{
		const string path = "System/Default.ini";
		if ( !files.FileExists( path ) ) return 10;
		using var reader = new StreamReader( files.OpenRead( path ) );
		bool gameSection = false;
		while ( reader.ReadLine() is { } line )
		{
			var text = line.AsSpan().Trim();
			if ( text.StartsWith( "[" ) ) gameSection = text.Equals( "[Postal2Game.P2GameInfo]", StringComparison.OrdinalIgnoreCase );
			else if ( gameSection && text.StartsWith( "FireDetail=", StringComparison.OrdinalIgnoreCase ) && int.TryParse( text[11..], out var value ) )
				return Math.Clamp( value, 0, 10 );
		}
		return 10;
	}
}
