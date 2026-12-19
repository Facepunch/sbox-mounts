using System;
using System.Collections.Generic;
using System.Linq;

namespace TheSims4.Dbpf;

/// <summary>Ordered set of packages with first-match-wins lookup (earlier = higher priority,
/// mirroring the reference GlobalFiles composite-provider semantics).
/// Lookup is O(1) via a global TGI dictionary built once — a linear scan over ~2.8M entries
/// per Find made mount registration quadratic (found via dotnet-trace on the live client).</summary>
public sealed class PackageSet
{
	public IReadOnlyList<DbpfPackage> Packages { get; }
	readonly Dictionary<uint, List<(DbpfPackage Package, DbpfEntry Entry)>> _byType;
	readonly Dictionary<TgiKey, (DbpfPackage Package, DbpfEntry Entry)> _index;

	public PackageSet( IEnumerable<DbpfPackage> packages )
	{
		Packages = packages.ToList();
		_byType = new Dictionary<uint, List<(DbpfPackage Package, DbpfEntry Entry)>>();
		_index = new Dictionary<TgiKey, (DbpfPackage Package, DbpfEntry Entry)>( 1 << 20 );
		foreach ( var pkg in Packages )
			foreach ( var entry in pkg.Entries )
			{
				if ( !_byType.TryGetValue( entry.Key.Type, out var list ) ) _byType[entry.Key.Type] = list = new();
				list.Add( ( pkg, entry ) );
				if ( entry.Size > 0 && entry.Compression != DbpfCompression.Deleted )
					_index.TryAdd( entry.Key, ( pkg, entry ) );
			}
	}

	public (DbpfPackage Package, DbpfEntry Entry)? Find( TgiKey key ) =>
		_index.TryGetValue( key, out var hit ) ? hit : null;

	public byte[]? Read( TgiKey key ) => Find( key ) is { } hit ? hit.Package.Read( hit.Entry ) : null;

	public IEnumerable<(DbpfPackage Package, DbpfEntry Entry)> FindAll( uint type ) =>
		_byType.TryGetValue( type, out var list ) ? list : Enumerable.Empty<(DbpfPackage, DbpfEntry)>();

	public int CountOfType( uint type ) => _byType.TryGetValue( type, out var list ) ? list.Count : 0;
}
