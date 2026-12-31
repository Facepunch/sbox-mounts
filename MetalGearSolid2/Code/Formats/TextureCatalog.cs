using System;
using System.Collections.Generic;
using System.Text;

namespace Mgs2Tanker.Formats;

/// <summary>Texture hash → flatlist file name, built from every stage's bp_assets.txt. Read-only.</summary>
public sealed class TextureCatalog
{
	readonly Dictionary<uint, string> _names;
	TextureCatalog( Dictionary<uint, string> names ) => _names = names;

	public int Count => _names.Count;

	public string? NameFor( uint hash ) => _names.TryGetValue( hash, out var n ) ? n : null;

	/// <summary>An unreadable list is reported to <paramref name="warn"/> and skipped.</summary>
	public static TextureCatalog Load( IFileSource fs, Action<string>? warn = null )
	{
		var names = new Dictionary<uint, string>();
		foreach ( var locale in new[] { "us", "eu" } )
		{
			var dir = $"{locale}/stage";
			if ( !fs.DirectoryExists( dir ) ) continue;
			foreach ( var bp in fs.FindFiles( dir, "bp_assets.txt", true ) )
			{
				string text;
				try { text = Encoding.UTF8.GetString( fs.ReadAllBytes( bp ) ); }
				catch ( Exception e ) { warn?.Invoke( $"Skipping {bp}: {e.Message}" ); continue; }
				foreach ( var line in text.Split( '\n' ) )
					AddLine( names, line );
			}
		}
		return new TextureCatalog( names );
	}

	/// <summary>Line: "textures/flatlist/&lt;name&gt;.ctxr,&lt;stage path&gt;,&lt;locale&gt;/stage/&lt;id&gt;/cache/&lt;dir&gt;/&lt;hash8&gt;.ctxr".</summary>
	internal static void AddLine( Dictionary<uint, string> names, string line )
	{
		var parts = line.Trim().Split( ',' );
		if ( parts.Length != 3 || !parts[0].StartsWith( "textures/flatlist/", StringComparison.Ordinal ) || !parts[2].EndsWith( ".ctxr", StringComparison.Ordinal ) ) return;
		var file = parts[2][(parts[2].LastIndexOf( '/' ) + 1)..^5];
		if ( !uint.TryParse( file, System.Globalization.NumberStyles.HexNumber, null, out var hash ) ) return;
		names.TryAdd( hash, parts[0][(parts[0].LastIndexOf( '/' ) + 1)..] );
	}
}
