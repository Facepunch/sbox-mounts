using System;
using TheSims4.Dbpf;
using TheSims4.Resources;
using TheSims4.Textures;

namespace TheSims4;

/// <summary>Decodes one Sims image resource (DST/DDS/PNG) to a Sandbox Texture.
/// Lookup is by exact TGI first; on miss, probes by instance across the supported
/// image types (exporter probing order) before giving up.</summary>
public sealed class TextureLoader( TgiKey key ) : ResourceLoader<TheSims4Mount>
{
	protected override async Task<object> LoadAsync()
	{
		var hit = Host.Packages.Find( key );
		if ( hit == null )
		{
			foreach ( var (pkg, entry) in Host.Packages.Packages.SelectMany( p => p.Entries.Select( e => (p, e) ) ) )
			{
				if ( entry.Key.Instance != key.Instance ) continue;
				uint t = entry.Key.Type;
				if ( t is ResourceTypes.DstImage or ResourceTypes.DdsImage or ResourceTypes.PngImage or ResourceTypes.Rle2Image or ResourceTypes.RlesImage )
				{
					hit = ( pkg, entry );
					break;
				}
			}
		}
		if ( hit == null )
		{
			throw new InvalidDataException( "Texture " + Path + ": resource " + key + " not found" );
		}

		byte[] payload = hit.Value.Package.Read( hit.Value.Entry );
		var image = ImageDecoders.Decode( payload, hit.Value.Entry.Key.Type );
		if ( image == null )
		{
			throw new InvalidDataException( "Texture " + Path + ": unsupported image format for " + hit.Value.Entry.Key );
		}

		var pixels = new Color32[image.Rgba.Length / 4];
		for ( int i = 0; i < pixels.Length; i++ )
		{
			int o = i * 4;
			pixels[i] = new Color32( image.Rgba[o], image.Rgba[o + 1], image.Rgba[o + 2], image.Rgba[o + 3] );
		}
		return await Task.FromResult( Texture.Create( image.Width, image.Height, ImageFormat.RGBA8888 )
			.WithName( Path )
			.WithData( pixels )
			.WithMips()
			.Finish() );
	}
}
