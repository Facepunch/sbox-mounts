using System;

namespace Source1.Tf2;

/// <summary>Building data from the mounted game's scripts/objects.txt, such as what each one costs to build.</summary>
internal static class Tf2Objects
{
	static VmtNode _objects;
	static bool _loaded;

	static VmtNode Objects()
	{
		if ( _loaded ) return _objects;
		_loaded = true;
		if ( Sandbox.Mounting.Directory.Get( "tf2" ) is not SourceGameMount mount || !mount.TryOpenContentFile( "scripts/objects.txt", out var stream ) )
			return null;
		using var reader = new StreamReader( stream );
		_objects = VmtFile.ParseKeyValues( reader.ReadToEnd(), "scripts/objects.txt", diagnostic => Log.Trace( $"objects.txt:{diagnostic.Line}: {diagnostic.Message}" ) )
			.FirstOrDefault( x => x.IsBlock && x.Name.Equals( "objects", StringComparison.OrdinalIgnoreCase ) );
		return _objects;
	}

	/// <summary>The object block's name for one of the mount's building prefabs: both teleporter ends are OBJ_TELEPORTER.</summary>
	static string ObjectName( string prefab ) => prefab switch
	{
		"sentrygun" => "OBJ_SENTRYGUN",
		"dispenser" => "OBJ_DISPENSER",
		_ when prefab.StartsWith( "teleporter", StringComparison.Ordinal ) => "OBJ_TELEPORTER",
		_ => null
	};

	/// <summary>The metal a building costs to build, or <paramref name="fallback"/> when the script can't be read.</summary>
	public static int Cost( string prefab, int fallback ) =>
		ObjectName( prefab ) is { } name && Objects()?.GetBlock( name )?.Values.GetValueOrDefault( "Cost" ) is { } text
			&& int.TryParse( text, out var cost ) && cost >= 0 ? cost : fallback;
}
