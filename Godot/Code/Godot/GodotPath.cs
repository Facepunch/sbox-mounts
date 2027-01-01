using System;

namespace CrueltySquad.Godot;

public static class GodotPath
{
	/// <summary>
	/// Turns a Godot resource path (<c>res://Maps/foo.png</c>) into the form used by this mount (<c>Maps/foo.png</c>).
	/// </summary>
	public static string Normalize( string path )
	{
		if ( string.IsNullOrEmpty( path ) )
			return path;

		path = path.Replace( '\\', '/' );

		if ( path.StartsWith( "res://", StringComparison.OrdinalIgnoreCase ) )
			path = path[6..];

		return path.TrimStart( '/' );
	}

	const string InScene = ".tscn/";

	/// <summary>The path of a branch of a scene as a scene of its own (TextResource.Branch): <c>Levels/Level6.tscn/Civilian2.tscn</c>.</summary>
	public static string Branch( string scene, string node ) => $"{Normalize( scene )}/{node}.tscn";

	/// <summary>Splits a <see cref="Branch"/> path into its scene and node; false for a plain path.</summary>
	public static bool SplitBranch( string path, out string scene, out string node )
	{
		scene = node = null;
		var cut = path?.IndexOf( InScene, StringComparison.OrdinalIgnoreCase ) ?? -1;
		if ( cut < 0 || !path.EndsWith( ".tscn", StringComparison.OrdinalIgnoreCase ) )
			return false;
		scene = path[..(cut + 5)];
		node = path[(cut + 6)..^5];
		return true;
	}

	/// <summary>What to call something made from a scene: its file's name, with the level's in front for a branch of one (<c>level6_civilian2</c>).</summary>
	public static string Stem( string path )
	{
		var name = System.IO.Path.GetFileNameWithoutExtension( path );
		return (SplitBranch( path, out var scene, out _ ) ? $"{System.IO.Path.GetFileNameWithoutExtension( scene )}_{name}" : name).ToLowerInvariant();
	}

	/// <summary>Lower-case extension without the dot, e.g. <c>png</c>.</summary>
	public static string Extension( string path )
	{
		var slash = path.LastIndexOf( '/' );
		var dot = path.LastIndexOf( '.' );
		return dot > slash ? path[(dot + 1)..].ToLowerInvariant() : "";
	}
}
