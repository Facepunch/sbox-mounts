using System;
using UnrealEngine4.Formats;

namespace UnrealEngine4;

sealed class Ue4TextureLoader( string package ) : ResourceLoader<TowerUniteMount>
{
	readonly string _package = package;

	protected override object Load()
	{
		var parsed = Host.ReadPackage( _package ) ?? throw new InvalidDataException( $"Missing texture package {_package}" );
		var texture = UeTexture.Parse( parsed );
		if ( texture.Width <= 0 || texture.Height <= 0 || ( texture.Width & ( texture.Width - 1 ) ) != 0 || ( texture.Height & ( texture.Height - 1 ) ) != 0 )
			throw new InvalidDataException( $"Texture {_package} has invalid dimensions {texture.Width}x{texture.Height}" );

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

		var format = texture.IsNormalMap ? ImageFormat.RGBA8888_LINEAR : ImageFormat.RGBA8888;
		return Texture.Create( texture.Width, texture.Height, format )
			.WithName( Path )
			.WithData( bytes )
			.WithMips()
			.Finish();
	}
}
