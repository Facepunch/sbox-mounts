using System;
using System.Buffers.Binary;

namespace Descent;

/// <summary>One PIG bitmap as a texture. Palette index 255 is transparent (PIGGY.H / RLE.C).</summary>
internal sealed class TextureLoader( int bitmap ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var header = Host.Pig.Bitmaps[bitmap];
		var palette = Host.Palette;
		var canvas = Host.Pig.Canvas( bitmap );
		if ( canvas.Width > 0 )
		{
			var (colors, alpha) = Host.Pig.DecodeSprite( bitmap );
			return Texture.Create( canvas.Width, canvas.Height ).WithName( Path )
				.WithPixelSource( pixels =>
				{
					for ( int i = 0; i < colors.Length; i++ )
					{
						var color = palette[colors[i]];
						pixels[i * 4] = PigFile.SpriteChannel( color.r );
						pixels[i * 4 + 1] = PigFile.SpriteChannel( color.g );
						pixels[i * 4 + 2] = PigFile.SpriteChannel( color.b );
						pixels[i * 4 + 3] = alpha[i];
					}
				} ).Finish();
		}
		var indices = Host.Pig.DecodeBitmap( header );
		return Texture.Create( header.Width, header.Height ).WithName( Path )
			.WithPixelSource( pixels =>
			{
				for ( int i = 0; i < indices.Length; i++ )
				{
					var color = palette[indices[i]];
					pixels[i * 4] = color.r;
					pixels[i * 4 + 1] = color.g;
					pixels[i * 4 + 2] = color.b;
					pixels[i * 4 + 3] = indices[i] == PigFile.TransparentIndex ? (byte)0 : (byte)255;
				}
			} ).WithMips().Finish();
	}
}

/// <summary>Material for a PIG bitmap; translucent only when the bitmap is flagged transparent (BM_FLAG_TRANSPARENT/SUPER_TRANSPARENT).</summary>
internal sealed class MaterialLoader( int bitmap ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var header = Host.Pig.Bitmaps[bitmap];
		bool cutout = (header.Flags & 3) != 0;
		var texture = Texture.Load( Host.TexturePath( bitmap ) );
		var material = Material.Create( Path, cutout ? "shaders/standard.shader" : "simple_color" );
		material.Attributes.Set( "NeedsLightProbe", true );
		material.Attributes.Set( "UsesBakedLightingFromProbe", true );
		if ( cutout ) material.SetFeature( "F_TRANSLUCENT", 1 );
		if ( texture is not { IsError: false } || !material.Set( "g_tColor", texture ) )
			throw new InvalidDataException( $"Could not bind the texture for {Path}" );
		return material;
	}
}

/// <summary>Flat-shaded polygon colour (opcode 2 in a polymodel) as a 1x1 palette colour material.</summary>
internal sealed class FlatMaterialLoader( int paletteIndex ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var color = Host.Palette[paletteIndex];
		var texture = Texture.Create( 1, 1 ).WithName( Path ).WithData( new[] { color } ).Finish();
		var material = Material.Create( Path, "simple_color" );
		material.Attributes.Set( "NeedsLightProbe", true );
		material.Attributes.Set( "UsesBakedLightingFromProbe", true );
		if ( !material.Set( "g_tColor", texture ) ) throw new InvalidDataException( $"Could not bind flat colour for {Path}" );
		return material;
	}
}

/// <summary>PIG digital sound: 8-bit unsigned mono PCM at 11025 Hz, wrapped in a WAV header.</summary>
internal sealed class SoundLoader( int sound ) : ResourceLoader<GameMount>
{
	const int SampleRate = 11025;

	protected override object Load()
	{
		var pcm = Host.Pig.ReadSound( Host.Pig.Sounds[sound] );
		var wav = new byte[44 + pcm.Length];
		var w = wav.AsSpan();
		"RIFF"u8.CopyTo( w );
		BinaryPrimitives.WriteInt32LittleEndian( w[4..], 36 + pcm.Length );
		"WAVEfmt "u8.CopyTo( w[8..] );
		BinaryPrimitives.WriteInt32LittleEndian( w[16..], 16 );
		BinaryPrimitives.WriteInt16LittleEndian( w[20..], 1 );          // PCM
		BinaryPrimitives.WriteInt16LittleEndian( w[22..], 1 );          // mono
		BinaryPrimitives.WriteInt32LittleEndian( w[24..], SampleRate );
		BinaryPrimitives.WriteInt32LittleEndian( w[28..], SampleRate ); // byte rate
		BinaryPrimitives.WriteInt16LittleEndian( w[32..], 1 );          // block align
		BinaryPrimitives.WriteInt16LittleEndian( w[34..], 8 );          // bits
		"data"u8.CopyTo( w[36..] );
		BinaryPrimitives.WriteInt32LittleEndian( w[40..], pcm.Length );
		pcm.CopyTo( w[44..] );
		return SoundFile.FromWav( Path, wav );
	}
}
