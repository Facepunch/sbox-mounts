using System;
using System.Globalization;

namespace Quake;

internal sealed class GameFiles : IDisposable
{
	internal readonly record struct Entry( Stream Archive, string LoosePath, int Offset = 0, int Length = 0 )
	{
		internal T Read<T>( BaseFileSystem fs, Func<Stream, long, T> decode )
		{
			if ( Archive is null )
			{
				using var stream = fs.OpenRead( LoosePath );
				return decode( stream, stream.Length );
			}
			lock ( Archive )
			{
				Archive.Position = Offset;
				return decode( Archive, Length );
			}
		}

		internal byte[] ReadBytes( BaseFileSystem fs, int maxLength = -1 ) => Read( fs, (stream, length) =>
		{
			var bytes = new byte[maxLength < 0 ? length : Math.Min( maxLength, length )];
			stream.ReadExactly( bytes );
			return bytes;
		} );

		internal Stream OpenRead( BaseFileSystem fs ) =>
			Archive is null ? fs.OpenRead( LoosePath ) : new MemoryStream( ReadBytes( fs ), false );
	}

	private static readonly StringComparer Comparer = StringComparer.OrdinalIgnoreCase;
	private readonly List<Stream> archives = [];
	internal Dictionary<string, Dictionary<string, Entry>> Games { get; } = new( Comparer );

	internal void Index( BaseFileSystem fs, MountContext context )
	{
		var paths = fs.FindFile( "", "*", true ).Select( p => p.Replace( '\\', '/' ) ).ToArray();
		var packs = paths.Where( p => p.EndsWith( ".pak", StringComparison.OrdinalIgnoreCase ) )
			.OrderByDescending( PackNumber ).ThenByDescending( p => p, Comparer );
		foreach ( var path in packs )
		{
			int slash = path.LastIndexOf( '/' );
			if ( slash < 0 ) continue;
			IndexArchive( fs, context, path, path[..slash] );
		}

		var directories = Games.GetAlternateLookup<ReadOnlySpan<char>>();
		foreach ( var path in paths )
		{
			int root = path.IndexOf( '/' );
			if ( path.StartsWith( "rerelease/", StringComparison.OrdinalIgnoreCase ) ) root = path.IndexOf( '/', root + 1 );
			if ( root < 0 || path.EndsWith( ".pak", StringComparison.OrdinalIgnoreCase ) ) continue;
			int end = path.LastIndexOf( '/' );
			Dictionary<string, Entry> files;
			while ( !directories.TryGetValue( path.AsSpan( 0, end ), out files ) && end > root )
				end = path.LastIndexOf( '/', end - 1 );
			if ( files is null ) Games[path[..end]] = files = new( Comparer );
			var file = path[(end + 1)..];
			if ( files.TryAdd( file, new( null, path ) ) && file.Equals( "gfx.wad", StringComparison.OrdinalIgnoreCase ) )
				IndexArchive( fs, context, path, path[..end] );
		}
	}

	private void IndexArchive( BaseFileSystem fs, MountContext context, string path, string game )
	{
		Stream stream = null;
		try
		{
			stream = fs.OpenRead( path );
			var entries = Pack.ReadDirectory( stream, path );
			if ( !Games.TryAdd( game, entries ) )
			{
				var files = Games[game];
				foreach ( var (name, entry) in entries ) files.TryAdd( name, entry );
			}
			archives.Add( stream );
			stream = null;
		}
		catch ( Exception ex ) when ( ex is IOException or InvalidDataException )
		{
			context.AddError( $"Failed to index {path}: {ex.Message}" );
		}
		finally
		{
			stream?.Dispose();
		}
	}

	private static int PackNumber( string path )
	{
		var stem = Path.GetFileNameWithoutExtension( path.AsSpan() );
		return stem.StartsWith( "pak", StringComparison.OrdinalIgnoreCase )
			&& int.TryParse( stem[3..], NumberStyles.None, CultureInfo.InvariantCulture, out int number ) ? number : -1;
	}

	internal string Resolve( string game, string file, out Entry entry )
	{
		if ( Games.TryGetValue( game, out var files ) && files.TryGetValue( file, out entry ) ) return game;
		var id1 = game.StartsWith( "rerelease/", StringComparison.OrdinalIgnoreCase ) ? "rerelease/id1" : "id1";
		if ( Games.TryGetValue( id1, out files ) && files.TryGetValue( file, out entry ) ) return id1;
		entry = default;
		return null;
	}

	public void Dispose()
	{
		foreach ( var pack in archives ) pack.Dispose();
		archives.Clear();
		Games.Clear();
	}
}
