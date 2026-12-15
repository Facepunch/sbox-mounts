using System;
using System.Collections.Generic;
using System.Linq;

namespace TheSims4.Dbpf;

/// <summary>Ordered set of packages with first-match-wins lookup (earlier = higher priority,
/// mirroring the reference GlobalFiles composite-provider semantics).</summary>
public sealed class PackageSet
{
	public IReadOnlyList<DbpfPackage> Packages { get; }
	public string? PackOf( DbpfPackage package ) => package.SourceName.Split( '/', '\\' ).FirstOrDefault();

	public PackageSet( IEnumerable<DbpfPackage> packages )
	{
		Packages = packages.ToList();
		// Build type index once: FindAll(type) is the hot catalog path.
		_byType = new Dictionary<uint, List<(DbpfPackage Package, DbpfEntry Entry)>>();
		foreach ( var pkg in Packages )
			foreach ( var entry in pkg.Entries )
			{
				if ( !_byType.TryGetValue( entry.Key.Type, out var list ) ) _byType[entry.Key.Type] = list = new();
				list.Add( ( pkg, entry ) );
			}
	}
	readonly Dictionary<uint, List<(DbpfPackage Package, DbpfEntry Entry)>> _byType;

	public (DbpfPackage Package, DbpfEntry Entry)? Find( TgiKey key )
	{
		foreach ( var pkg in Packages )
			if ( pkg.Find( key ) is { } e ) return ( pkg, e );
		return null;
	}

	public byte[]? Read( TgiKey key ) => Find( key ) is { } hit ? hit.Package.Read( hit.Entry ) : null;

	public IEnumerable<(DbpfPackage Package, DbpfEntry Entry)> FindAll( uint type ) =>
		_byType.TryGetValue( type, out var list ) ? list : Enumerable.Empty<(DbpfPackage, DbpfEntry)>();

	public int CountOfType( uint type ) => _byType.TryGetValue( type, out var list ) ? list.Count : 0;
}
