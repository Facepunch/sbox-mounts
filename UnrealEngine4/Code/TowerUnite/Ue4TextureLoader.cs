using System;
using UnrealEngine4.Formats;

namespace UnrealEngine4;

sealed class Ue4TextureLoader( string package ) : ResourceLoader<TowerUniteMount>
{
	readonly string _package = package;

	protected override object Load()
	{
		var parsed = Host.ReadPackage( _package ) ?? throw new InvalidDataException( $"Missing texture package {_package}" );
		if ( UeTexture.ReadMipChain( parsed ) is { } chain && ( chain.Mips[0].Width & 3 ) == 0 && ( chain.Mips[0].Height & 3 ) == 0 )
			return CreateStreamed( Host, _package, Path, chain );

		var texture = UeTexture.Parse( parsed );
		var bytes = new byte[texture.Pixels.Length * 4];
		for ( var i = 0; i < texture.Pixels.Length; i++ )
		{
			var p = texture.Pixels[i];
			var o = i * 4;
			bytes[o] = p.R;
			bytes[o + 1] = p.G;
			bytes[o + 2] = p.B;
			bytes[o + 3] = p.A;
		}

		return Texture.Create( texture.Width, texture.Height, texture.IsNormalMap ? ImageFormat.RGBA8888_LINEAR : ImageFormat.RGBA8888 )
			.WithName( Path )
			.WithData( bytes )
			.WithMips()
			.Finish();
	}

	/// <summary>
	/// Hand the cooked mip chain to the engine's texture streamer. It reads each level from the pak when a
	/// view needs it, so distant and unseen textures only occupy their smallest levels.
	/// </summary>
	static Texture CreateStreamed( TowerUniteMount host, string package, string name, UeTextureMipChain chain )
	{
		var format = chain.PixelFormat.ToUpperInvariant() switch
		{
			"PF_DXT1" => ImageFormat.DXT1,
			"PF_DXT3" => ImageFormat.DXT3,
			"PF_DXT5" => ImageFormat.DXT5,
			"PF_BC4" => ImageFormat.ATI1N,
			"PF_BC5" => ImageFormat.ATI2N,
			_ => ImageFormat.BC7
		};
		var mips = chain.Mips;
		return Texture.Create( mips[0].Width, mips[0].Height, format )
			.WithName( name )
			.WithMipSource( mips.Count, request =>
			{
				foreach ( var level in request.Mips )
				{
					var mip = mips[level.Level];
					var bytes = mip.Inline ?? host.ReadBulk( package, mip.BulkOffset, mip.Size );
					bytes.AsSpan().CopyTo( level.Data );
				}
			} )
			.Finish();
	}
}
