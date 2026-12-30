using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace UnrealEngine2.ChaosTheory;

// Level and library packages agree on the numeric path of an exported
// object, but only the imports include a number for the containing package.
internal sealed class VersusCatalog
{
	internal const string Folder = "Versus/Packages";
	internal readonly record struct Link( VersusPackage Package, int Id )
	{
		internal string Key => $"{Package.Name}/{Package.ObjectPath( Id )}";
	}

	readonly Dictionary<string, VersusPackage> unique = new();
	readonly Dictionary<int, VersusPackage> roots = new();
	readonly Dictionary<(string, int), Link> objects = new();
	internal Dictionary<string, VersusPackage> Packages { get; } = new();

	internal VersusCatalog( IEnumerable<string> files, Func<string, Stream> open )
	{
		foreach ( string file in files )
		{
			using var stream = open( file );
			var package = new VersusPackage( file, VersusPackage.Read( stream ) );
			Packages.Add( package.Name, package );
			foreach ( int id in package.Exports )
			{
				if ( package.Kind( id ) == 674 ) continue; // Folder
				var link = new Link( package, id );
				objects.Add( (link.Key, package.Kind( id )), link );
				string path = package.ObjectPath( id );
				if ( !unique.TryAdd( path, package ) && unique[path] != package ) unique[path] = null;
			}
		}
		foreach ( var library in Packages.Values ) IndexRoots( library, roots );
	}

	internal Dictionary<int, VersusPackage> ForLevel( VersusPackage scene )
	{
		var result = new Dictionary<int, VersusPackage>( roots );
		IndexRoots( scene, result );
		return result;
	}

	void IndexRoots( VersusPackage source, Dictionary<int, VersusPackage> result )
	{
		foreach ( int id in source.Imports )
		{
			string path = source.ObjectPath( id );
			int split = path.IndexOf( '/' );
			if ( split < 0 || !unique.TryGetValue( path[(split + 1)..], out var target ) || target is null ) continue;
			int root = int.Parse( path[..split] );
			if ( result.TryGetValue( root, out var other ) && other != target )
				throw new InvalidDataException( "Ambiguous Versus library." );
			result[root] = target;
		}
	}

	internal Link Resolve( VersusPackage source, int id, Dictionary<int, VersusPackage> libraries )
	{
		if ( id == 0 ) return default;
		if ( id > 0 ) return new( source, id );
		var path = source.ObjectPath( id );
		int split = path.IndexOf( '/' );
		if ( split < 0 || !libraries.TryGetValue( int.Parse( path[..split] ), out var package ) ) return default;
		return objects.GetValueOrDefault( (package.Name + path[split..], source.Kind( id )) );
	}
}
