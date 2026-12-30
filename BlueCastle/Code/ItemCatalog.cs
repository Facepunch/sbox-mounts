using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BlueCastle;

internal sealed record Surface( Entry Package, ItemTexture Image, Entry? HighResolution )
{
	internal (Entry Package, ItemTexture Image) Resolve( Stream stream, string name )
	{
		// DR3 stores full-size textures under lodtex_<item>.hrt. Keep
		// the matching embedded level for items without a streamed copy.
		if ( HighResolution is Entry source )
		{
			var bytes = source.Read( stream );
			var index = BigArchive.Open( bytes );
			if ( index.TryGetValue( name + ".bct", out var file ) && ItemTexture.Read( bytes, file ) is { } texture &&
				texture.Width >= Image.Width && texture.Height >= Image.Height )
				return (source, texture);
		}
		return (Package, Image);
	}
}

internal sealed record Item( string Name, Entry Package, List<Draw> Draws, Dictionary<string, Surface> Surfaces );

internal static class ItemCatalog
{
	internal static IEnumerable<Item> Read( Stream stream, bool dr3 )
	{
		var directory = BigArchive.Open( stream );
		foreach ( var file in directory )
		{
			var path = file.Key.ToLowerInvariant();
			if ( !path.EndsWith( ".big" ) || path.StartsWith( "anm_" ) || path.StartsWith( "fx_" ) ) continue;
			var name = path[..^4];
			if ( !ValidName( name ) ) continue;

			Item item;
			try
			{
				item = ReadItem( stream, dr3, directory, name, file.Value );
			}
			catch ( Exception e ) when ( e is InvalidDataException or EndOfStreamException )
			{
				// A malformed package shouldn't prevent other items from mounting.
				continue;
			}
			if ( item is not null ) yield return item;
		}
	}

	static bool ValidName( string name ) => name.Length is > 0 and <= 96 &&
		name.All( c => char.IsAsciiLetterOrDigit( c ) || c is '_' or '-' );

	static Item ReadItem( Stream stream, bool dr3, Dictionary<string, Entry> directory, string name, Entry package )
	{
		byte[] bytes = package.Read( stream );
		var bundle = BigArchive.Open( bytes );
		Dictionary<string, Entry> scene;

		if ( bundle.ContainsKey( "SceneHeader" ) ) scene = bundle;
		else if ( bundle.TryGetValue( name + ".big", out var model ) ) scene = BigArchive.Open( bytes, model );
		else return null;

		var draws = ItemMesh.Read( bytes, scene, dr3 );
		if ( draws is null ) return null;

		string file = name + ".tex";
		var source = package;
		Dictionary<string, Entry> images;
		if ( bundle.TryGetValue( file, out var embedded ) && embedded.Length > 0 )
		{
			images = BigArchive.Open( bytes, embedded );
		}
		else if ( directory.TryGetValue( file, out source ) )
		{
			bytes = source.Read( stream );
			images = BigArchive.Open( bytes );
		}
		else return null;

		Entry? high = directory.TryGetValue( $"lodtex_{name}.hrt", out var hrt ) ? hrt : null;
		var surfaces = new Dictionary<string, Surface>();
		foreach ( var key in draws.Select( d => d.Texture ).Distinct() )
		{
			if ( !ValidName( key ) || !images.TryGetValue( key, out var image ) ||
				ItemTexture.Read( bytes, image ) is not { } texture ) return null;

			surfaces.Add( key, new Surface( source, texture, high ) );
		}

		return new Item( name, package, draws, surfaces );
	}
}
