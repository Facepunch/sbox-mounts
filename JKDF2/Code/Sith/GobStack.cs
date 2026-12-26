using System;

namespace SithEngine.Sith;

/// <summary>
/// Layered lookup stack of mounted .GOB archives. Later archives override earlier ones,
/// with filename-based fallback when Sith assets omit directory prefixes.
/// </summary>
public sealed class GobStack : IDisposable
{
	private readonly List<GobFile> _archives = [];
	private readonly Dictionary<string, GobEntry> _byPath = new( StringComparer.OrdinalIgnoreCase );
	private readonly Dictionary<string, List<GobEntry>> _byFileName = new( StringComparer.OrdinalIgnoreCase );

	public IReadOnlyCollection<GobEntry> Entries => _byPath.Values;

	public void AddArchive( GobFile archive )
	{
		ArgumentNullException.ThrowIfNull( archive );
		_archives.Add( archive );

		foreach ( var entry in archive.Entries )
		{
			_byPath[entry.InternalPath] = entry;

			if ( !_byFileName.TryGetValue( entry.FileName, out var list ) )
			{
				list = [];
				_byFileName[entry.FileName] = list;
			}

			// Replace an existing entry from the same path so the newer archive wins in fallback order too.
			int existing = list.FindIndex( e => e.InternalPath.Equals( entry.InternalPath, StringComparison.OrdinalIgnoreCase ) );
			if ( existing >= 0 )
				list[existing] = entry;
			else
				list.Add( entry );
		}
	}

	public bool TryFind( string path, out GobEntry entry )
	{
		var norm = GobFile.NormalizePath( path );
		if ( string.IsNullOrEmpty( norm ) )
		{
			entry = null;
			return false;
		}

		return _byPath.TryGetValue( norm, out entry );
	}

	public IEnumerable<GobEntry> FindAll( string path )
	{
		var norm = GobFile.NormalizePath( path );
		if ( string.IsNullOrEmpty( norm ) )
			yield break;

		foreach ( var archive in _archives )
		{
			if ( archive.TryGetEntry( norm, out var entry ) )
				yield return entry;
		}
	}

	public bool TryFindByName( string fileNameOrPath, out GobEntry entry, params string[] preferredDirectories )
	{
		var norm = GobFile.NormalizePath( fileNameOrPath );
		if ( string.IsNullOrEmpty( norm ) )
		{
			entry = null;
			return false;
		}

		if ( _byPath.TryGetValue( norm, out entry ) )
			return true;

		var fileName = Path.GetFileName( norm );
		if ( preferredDirectories is not null )
		{
			foreach ( var dir in preferredDirectories )
			{
				var prefix = GobFile.NormalizePath( dir ).TrimEnd( '/' );
				var candidate = string.IsNullOrEmpty( prefix ) ? fileName : $"{prefix}/{fileName}";
				if ( _byPath.TryGetValue( candidate, out entry ) )
					return true;
			}
		}

		if ( _byFileName.TryGetValue( fileName, out var candidates ) && candidates.Count > 0 )
		{
			// Prefer the last added match (highest archive precedence).
			entry = candidates[^1];
			return true;
		}

		entry = null;
		return false;
	}

	public byte[] ReadBytes( string path )
	{
		if ( !TryFind( path, out var entry ) )
			throw new FileNotFoundException( $"Asset '{path}' was not found in mounted GOB archives.", path );

		return entry.ReadBytes();
	}

	public void Dispose()
	{
		foreach ( var archive in _archives )
			archive.Dispose();

		_archives.Clear();
		_byPath.Clear();
		_byFileName.Clear();
	}
}
