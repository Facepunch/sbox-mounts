using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnrealEngine2.Formats;
using Link = UnrealEngine2.ChaosTheory.VersusCatalog.Link;

namespace UnrealEngine2.ChaosTheory;

// CLU04 ships with a different revision of its libraries. The two symbol
// tables have different numbers, but retain the groups and relative order.
// Check the entire group before accepting any of its imports.
internal static class ClubImports
{
	internal static void ReadCounts( VersusPackage editor, byte[] bytes, Dictionary<int, int> counts )
	{
		var retail = new VersusPackage( editor.File, bytes );
		var ids = editor.Imports.Where( i => editor.Kind( i ) == 146 ).ToDictionary( editor.ObjectPath );
		foreach ( int i in retail.Exports )
		{
			if ( !retail[i].Actor ) continue;
			using var reader = retail.Open( bytes, i );
			int mesh = 0, instance = 0;
			foreach ( var field in retail.Properties( reader ) )
			{
				if ( field.Key == 146 && field.Type == 5 ) mesh = reader.ReadIndex();
				if ( field.Key == 157819 && field.Type == 5 ) instance = reader.ReadIndex();
			}
			if ( mesh == 0 || instance <= 0 ) continue;
			using var data = retail.Open( bytes, instance );
			foreach ( var _ in retail.Properties( data ) ) { }
			counts[ids[retail.ObjectPath( mesh )]] = data.ReadIndex();
		}
	}

	internal static void Match( VersusPackage scene, Dictionary<string, VersusPackage> packages,
		Dictionary<int, Link> aliases, Dictionary<int, int> vertexCounts, Func<Link, int> count )
	{
		var meshes = packages["clu04_stm"];
		var textures = packages["clu04_txt"];
		int Root( int id ) => scene[scene[scene[id].Parent].Parent].Symbol;
		bool Same( VersusPackage library, int a, int b ) =>
			scene.Kind( a ) == library.Kind( b ) && scene.Length( scene[a].Symbol ) == library.Length( library[b].Symbol );

		var counts = meshes.Exports.Where( i => meshes.Kind( i ) == 146 ).ToDictionary( i => i, i => count( new( meshes, i ) ) );
		foreach ( var group in scene.Imports.Where( i => scene.Kind( i ) == 146 ).GroupBy( i => scene[i].Parent ) )
		{
			int[] src = group.OrderBy( i => scene[i].Symbol ).ToArray();
			if ( Root( src[0] ) == 370 )
			{
				// Two shared gameplay meshes also changed folders.
				var library = packages["sgameplayobjects"];
				foreach ( int i in src )
				{
					int target = library.Exports.Single( j => library[j].Symbol == scene[i].Symbol + 52 && Same( library, i, j ) );
					aliases.Add( i, new( library, target ) );
				}
				continue;
			}

			int[] dst = counts.Keys.GroupBy( i => meshes[i].Parent )
				.Where( g => g.Count() == src.Length && Same( meshes, group.Key, g.Key ) )
				.Select( g => g.OrderByDescending( i => meshes[i].Symbol ).ToArray() )
				.Single( g => g.Select( i => meshes.Length( meshes[i].Symbol ) ).Order()
					.SequenceEqual( src.Select( i => scene.Length( scene[i].Symbol ) ).Order() ) );

			// Mesh instances retain a per-vertex lighting array. Its count
			// disambiguates objects of the same name length in these groups.
			if ( src.Length > 512 ) throw new InvalidDataException( "Oversized mesh group." );
			var options = src.Select( i => Enumerable.Range( 0, dst.Length )
				.Where( j => Same( meshes, i, dst[j] ) && (!vertexCounts.TryGetValue( i, out int size ) || counts[dst[j]] == size) )
				.ToArray() ).ToArray();
			var taken = new Dictionary<int, int>();
			bool Assign( int index, HashSet<int> seen )
			{
				foreach ( int slot in options[index].OrderBy( i => taken.ContainsKey( i ) ).ThenBy( i => Math.Abs( index - i ) ) )
				{
					if ( !seen.Add( slot ) ) continue;
					if ( taken.TryGetValue( slot, out int other ) && !Assign( other, seen ) ) continue;
					taken[slot] = index;
					return true;
				}
				return false;
			}
			foreach ( int i in Enumerable.Range( 0, src.Length ).OrderBy( i => options[i].Length ) )
				if ( !Assign( i, new() ) ) throw new InvalidDataException( "Inconsistent club geometry." );
			foreach ( var (slot, index) in taken ) aliases.Add( src[index], new( meshes, dst[slot] ) );
		}

		// Texture groups include extra exports which the level does not use.
		var entries = scene.Imports.Where( i => scene.Kind( i ) != 674 && scene[i].Parent != 0 &&
			scene[scene[i].Parent].Parent != 0 && Root( i ) == 6069 );
		foreach ( var group in entries.GroupBy( i => scene[i].Parent ) )
		{
			var src = group.OrderByDescending( i => scene[i].Symbol ).ToArray();
			var candidates = textures.Exports.Where( i => textures[i].Parent != 0 && textures.Kind( i ) != 674 )
				.GroupBy( i => textures[i].Parent ).Where( g => Same( textures, group.Key, g.Key ) );
			var matches = new List<Dictionary<int, Link>>();
			foreach ( var candidate in candidates )
			{
				var selection = new Dictionary<int, Link>();
				foreach ( int j in candidate.OrderBy( i => textures[i].Symbol ) )
				{
					int id = src[selection.Count];
					if ( Same( textures, id, j ) ) selection.Add( id, new( textures, j ) );
					if ( selection.Count == src.Length ) break;
				}
				if ( selection.Count == src.Length ) matches.Add( selection );
			}
			foreach ( var (id, target) in matches.Single() ) aliases.Add( id, target );
		}
	}
}
