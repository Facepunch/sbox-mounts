using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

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

			var item = TryRead( name, model, materials, false );
			if ( item is not null ) yield return item;
		}

		// SCN entries pair each set piece with its own MDF2. Use only
		// self-contained props with a single material assignment per mesh.
		var source = new MapSource( pak, open );
		var sets = new Dictionary<string, string>();
		foreach ( var area in Willamette.Areas )
		{
			if ( !source.Has( area.Root + ".21" ) ) continue;
			try
			{
				foreach ( var scene in source.Scenes( area ) )
					foreach ( var instance in scene.Models )
					{
						string path = instance.Path;
						if ( !path.StartsWith( "setmodel/" ) || !path.EndsWith( ".mesh" ) ||
							path.Contains( "glass" ) || path.Contains( "decal" ) || path.Contains( "/vfx/" ) ) continue;
						if ( !sets.TryAdd( path, instance.Material ) && sets[path] != instance.Material ) sets[path] = null;
					}
			}
			catch ( Exception e ) when ( e is InvalidDataException or EndOfStreamException )
			{
				// An incomplete area shouldn't disable other items.
				continue;
			}
		}

		foreach ( var (path, surface) in sets )
		{
			if ( surface is null || !pak.Find( $"natives/stm/{path}.240424828", out var model ) ||
				!pak.Find( $"natives/stm/{surface}.40", out var materials ) ) continue;
			var parts = path.Split( '/' );
			if ( parts.Length != 4 ) continue;
			string name = $"{parts[1]}/{parts[3][..^5]}";
			if ( !name.All( c => char.IsAsciiLetterOrDigit( c ) || c is '_' or '-' or '/' ) ) continue;
			var item = TryRead( name, model, materials, true );
			if ( item is not null ) yield return item;
		}

		Model TryRead( string name, PakArchive.Entry model, PakArchive.Entry materials, bool setPiece )
		{
			try
			{
				return ReadItem( name, model, materials, pak, open, images, setPiece );
			}
			catch ( Exception e ) when ( e is InvalidDataException or EndOfStreamException )
			{
				// Unsupported or truncated entries only invalidate the affected item.
				return null;
			}
		}
	}

	static Model ReadItem( string name, PakArchive.Entry model, PakArchive.Entry materials, PakArchive pak,
		Func<string, Stream> open, Dictionary<string, ColorMap> images, bool setPiece )
	{
		var paths = ItemMaterials.Read( new AssetData( materials.Read( open ) ) );
		if ( paths.Count == 0 ) return null;

		var data = new AssetData( model.Read( open ) );
		if ( setPiece )
		{
			var bounds = MapPlacement.MeshBounds( data );
			var size = bounds.Size;
			if ( size.Length > 200 || MathF.Min( size.x, MathF.Min( size.y, size.z ) ) < 0.5f ||
				bounds.Center.Length > size.Length * 1.5f ) return null;
		}
		var mesh = new ItemMesh( data, setPiece );
		// The convex prop collider requires at least four faces.
		if ( !mesh.Rigid || mesh.Sections.Sum( s => s.Count ) < 12 ) return null;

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
