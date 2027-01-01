using System;
using System.Collections.Generic;
using System.IO;

namespace Prey.Archives;

/// <summary>All the files in the game's archives, by path. The patch's stand in for older ones of the same name.</summary>
internal sealed class GameFiles
{
	readonly Dictionary<string, (PakFile Pak, PakFile.Entry Entry)> files = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The archives that couldn't be opened, for telling the user.</summary>
	public List<string> Unreadable { get; } = new();

	public IEnumerable<string> Paths => files.Keys;
	public int Count => files.Count;

	public const string Code = "Binaries/Danielle/x64/Release/PreyDll.dll";

	/// <summary>The base game's archives, later ones over earlier ones.</summary>
	public static readonly string[] Archives =
	{
		"GameSDK/Objects-part0.pak", "GameSDK/Objects-part1.pak", "GameSDK/Objects-part2.pak", "GameSDK/Objects-part3.pak",
		"GameSDK/Objects-part4.pak", "GameSDK/Objects-part5.pak", "GameSDK/Objects-part6.pak", "GameSDK/Objects-part7.pak",
		"GameSDK/Textures.pak", "GameSDK/Animations.pak", "GameSDK/GameData.pak", "GameSDK/Audio.pak", "GameSDK/Precache/patch.pak",
		"Localization/english.pak", "Localization/english_patch.pak",
	};

	readonly Func<string, Stream> open;
	readonly Func<string, bool> exists;
	readonly ArchiveKey key;

	public GameFiles( Func<string, Stream> open, Func<string, bool> exists )
	{
		(this.open, this.exists) = (open, exists);
		if ( exists( Code ) )
		{
			using var code = open( Code );
			key = ArchiveKey.Find( code );
		}

		foreach ( var path in Archives )
		{
			if ( !exists( path ) )
				continue;
			if ( PakFile.Open( () => open( path ), key ) is not { } pak )
			{
				Unreadable.Add( path );
				continue;
			}
			foreach ( var entry in pak.Files )
				files[entry.Name] = (pak, entry);
		}
	}

	/// <summary>An archive that isn't one of those above, such as a level's: reads a file in there, or gives null. Null when there's no such archive.</summary>
	public Func<string, byte[]> OpenApart( string path )
	{
		if ( !exists( path ) || PakFile.Open( () => open( path ), key ) is not { } pak )
			return null;
		var inside = new Dictionary<string, PakFile.Entry>( StringComparer.OrdinalIgnoreCase );
		foreach ( var entry in pak.Files )
			inside[Normalize( entry.Name )] = entry;
		return name => inside.TryGetValue( Normalize( name ), out var entry ) ? pak.Read( entry ) : null;
	}

	/// <summary>Whether there's an archive outside of the ones above.</summary>
	public bool HasArchive( string path ) => exists( path );

	public static string Normalize( string path )
	{
		path = path.Replace( '\\', '/' );
		// A few of the levels' own have two in a row
		while ( path.Contains( "//", StringComparison.Ordinal ) )
			path = path.Replace( "//", "/" );
		while ( path.StartsWith( "./", StringComparison.Ordinal ) )
			path = path.Substring( 2 );
		return path.TrimStart( '/' );
	}

	public bool Exists( string path ) => path is not null && files.ContainsKey( Normalize( path ) );

	/// <summary>The checksum the archive has for a file.</summary>
	public uint CrcOf( string path ) => files[Normalize( path )].Entry.Crc;

	/// <summary>A file's contents, or null when there's no such file.</summary>
	public byte[] Read( string path ) => path is not null && files.TryGetValue( Normalize( path ), out var file ) ? file.Pak.Read( file.Entry ) : null;

	/// <summary>A part of a file, or null when there's no such file.</summary>
	public byte[] Read( string path, long from, int count )
		=> path is not null && files.TryGetValue( Normalize( path ), out var file ) ? file.Pak.Read( file.Entry, from, count ) : null;

	/// <summary>How long a file is, or 0 when there's no such file.</summary>
	public long SizeOf( string path ) => path is not null && files.TryGetValue( Normalize( path ), out var file ) ? file.Entry.Size : 0;
}
