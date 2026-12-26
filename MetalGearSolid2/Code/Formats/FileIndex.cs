using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Mgs2Tanker.Formats;

public enum AssetKind { Model, Texture, Level }

/// <param name="RelativePath">Path relative to the install root, forward slashes.</param>
/// <param name="VirtualPath">Path shown in the s&amp;box asset tree.</param>
public sealed record TankerAsset( AssetKind Kind, string StageId, string RelativePath, string VirtualPath );

/// <summary>Finds Tanker assets in an MGS2 Master Collection install. Read-only.</summary>
public static class FileIndex
{
	public const string ModelDir = "assets/kms/us/_win";
	public const string LevelDir = "assets/hzx/us";
	public static readonly string[] TextureDirs = { "textures/flatlist/ovr_stm/_win", "textures/flatlist/_win" };

	// A stage token: "w0N" optionally followed by a stage letter, not glued to a preceding letter/digit.
	static readonly Regex StageToken = new( @"(?<![a-z0-9])(w0[0-4])([a-f])?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant );

	public static IReadOnlyList<TankerAsset> Scan( IFileSource fs ) => Scan( fs, null );

	/// <summary>
	/// With a catalog, also lists every texture the Tanker models reference (once, under the first area using it).
	/// A file that fails to read is reported to <paramref name="warn"/> and skipped; scanning never throws for one asset.
	/// </summary>
	public static IReadOnlyList<TankerAsset> Scan( IFileSource fs, TextureCatalog? catalog, Action<string>? warn = null )
	{
		var result = new List<TankerAsset>();

		foreach ( var stage in TankerStages.All )
		{
			var rel = $"{LevelDir}/{stage}.hzx";
			if ( fs.FileExists( rel ) )
				result.Add( new TankerAsset( AssetKind.Level, stage, rel, $"{TankerStages.AreaName( stage )}/levels/{stage}" ) );
		}

		if ( fs.DirectoryExists( ModelDir ) )
		{
			foreach ( var rel in fs.FindFiles( ModelDir, "*.cmdl", false ) )
			{
				var stem = Stem( rel );
				var stage = StageFor( stem );
				if ( stage is null ) continue;
				result.Add( new TankerAsset( AssetKind.Model, stage, $"{ModelDir}/{stem}.cmdl", $"{TankerStages.AreaName( stage )}/models/{stem}" ) );
			}
		}

		if ( catalog is not null )
		{
			var seen = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			foreach ( var model in result.Where( a => a.Kind == AssetKind.Model ).ToList() )
			{
				CmdlMesh mesh;
				try { mesh = ModelLoader.Load( fs, model.RelativePath, catalog, warn ); }
				catch ( Exception e ) { warn?.Invoke( $"Skipping {model.RelativePath}: {e.Message}" ); continue; }
				foreach ( var name in mesh.Submeshes.Select( s => s.TextureName ).OfType<string>() )
				{
					if ( !seen.Add( name ) ) continue;
					var rel = ResolveTexture( fs, name );
					if ( rel is null ) continue;
					result.Add( new TankerAsset( AssetKind.Texture, model.StageId, rel, $"{TankerStages.AreaName( model.StageId )}/textures/{TextureStem( name )}" ) );
				}
			}
		}

		result.Sort( ( a, b ) => string.CompareOrdinal( a.VirtualPath, b.VirtualPath ) );
		return result;
	}

	static string Stem( string path )
	{
		var name = path[(path.LastIndexOfAny( new[] { '/', '\\' } ) + 1)..];
		var dot = name.LastIndexOf( '.' );
		return dot > 0 ? name[..dot] : name;
	}

	/// <summary>Maps a file stem to a Tanker stage id using the first stage token in it, or null.</summary>
	public static string? StageFor( string stem )
	{
		var m = StageToken.Match( stem );
		if ( !m.Success ) return null;
		var prefix = m.Groups[1].Value.ToLowerInvariant();
		var full = prefix + m.Groups[2].Value.ToLowerInvariant();
		return TankerStages.IsTanker( full ) ? full : TankerStages.FirstWithPrefix( prefix );
	}

	public static string TextureStem( string ctxrName )
	{
		var s = ctxrName.EndsWith( ".ctxr", StringComparison.OrdinalIgnoreCase ) ? ctxrName[..^5] : ctxrName;
		return s.Replace( ".bmp", "", StringComparison.OrdinalIgnoreCase );
	}

	/// <summary>Finds a .ctxr by file name; ovr_stm wins over _win. Returns a root-relative path, or null.</summary>
	public static string? ResolveTexture( IFileSource fs, string ctxrName )
	{
		if ( string.IsNullOrEmpty( ctxrName ) || ctxrName.IndexOfAny( new[] { '/', '\\' } ) >= 0 ) return null;
		foreach ( var dir in TextureDirs )
		{
			var rel = $"{dir}/{ctxrName}";
			if ( fs.FileExists( rel ) ) return rel;
		}
		return null;
	}
}
