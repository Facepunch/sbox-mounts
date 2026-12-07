using System;
using System.Text.RegularExpressions;

namespace GoldSrc.CryOfFear;

internal static class InventoryItemManifest
{
	static readonly Regex Field = new( @"""([^""]+)""\s*\{\s*data\s+""([^""]*)""\s*\}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant );

	internal static Dictionary<string, string> Read( CryOfFearMount mount, string path )
	{
		if ( string.IsNullOrEmpty( path ) || !path.StartsWith( "inventoryitems/", StringComparison.OrdinalIgnoreCase ) ||
			mount.FindFile( path ) is not { } file ) return null;

		var fields = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		foreach ( Match field in Field.Matches( mount.FileSystem.ReadAllText( file ) ) )
			fields.TryAdd( field.Groups[1].Value, field.Groups[2].Value );
		return fields;
	}
}
