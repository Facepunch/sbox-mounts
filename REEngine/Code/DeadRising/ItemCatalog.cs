using System;
using System.Collections.Generic;
using System.IO;

namespace REEngine.DeadRising;

internal static class ItemCatalog
{
	internal sealed record ColorMap( string Path, PakArchive.Entry Entry, ItemTexture Image );
	internal sealed record Model( string Name, PakArchive.Entry Entry, ItemMesh Mesh, Dictionary<string, ColorMap> Surfaces );

	// The PAK directory contains no path strings. Item models follow a
	// numbered naming scheme, shared by the MESH and its companion MDF2.
	internal static IEnumerable<Model> Read( PakArchive pak, Func<string, Stream> open )
	{
		var images = new Dictionary<string, ColorMap>();
		for ( int number = 1; number <= 0x23b; ++number )
		{
			string name = $"om{number:x4}";
			var path = $"natives/stm/item/model/om/{name}/{name}";
			if ( !pak.Find( path + ".mesh.240424828", out var model ) ||
				!pak.Find( path + ".mdf2.40", out var materials ) )
				continue;

			Model item;
			try
			{
				item = ReadItem( name, model, materials, pak, open, images );
			}
			catch ( Exception e ) when ( e is InvalidDataException or EndOfStreamException )
			{
				// Unsupported or truncated entries only invalidate the affected item.
				continue;
			}
			if ( item is not null ) yield return item;
		}
	}

	static Model ReadItem( string name, PakArchive.Entry model, PakArchive.Entry materials, PakArchive pak,
		Func<string, Stream> open, Dictionary<string, ColorMap> images )
	{
		var paths = ItemMaterials.Read( new AssetData( materials.Read( open ) ) );
		if ( paths.Count == 0 ) return null;

		var mesh = new ItemMesh( new AssetData( model.Read( open ) ) );
		if ( !mesh.Rigid ) return null;

		// Require an opaque colour binding and a valid mip table for every
		// first-LOD section. Load the actual pixels on demand.
		var surfaces = new Dictionary<string, ColorMap>();
		foreach ( var section in mesh.Sections )
		{
			if ( !paths.TryGetValue( section.Material, out var texture ) ) return null;
			if ( !images.TryGetValue( texture, out var image ) )
			{
				if ( !FindTexture( pak, texture, out var entry ) ) return null;
				var header = new AssetData( entry.Read( open, ItemTexture.HeaderSize ) );
				image = new ColorMap( texture, entry, new ItemTexture( header, entry.Length ) );
				images.Add( texture, image );
			}
			surfaces[section.Material] = image;
		}
		return new Model( name, model, mesh, surfaces );
	}

	internal static bool FindTexture( PakArchive pak, string path, out PakArchive.Entry entry )
	{
		var file = path + ".tex.240606151";
		return pak.Find( "natives/stm/streaming/" + file, out entry ) || pak.Find( "natives/stm/" + file, out entry );
	}
}
