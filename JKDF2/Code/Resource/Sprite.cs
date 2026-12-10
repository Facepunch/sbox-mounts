using System;
using SithEngine.Sith;

namespace SithEngine;

/// <summary>Decodes a single RGBA8888 cel from a Sith .MAT as a standard 2D texture for S&amp;box Sprite resources.</summary>
public sealed class MatCelTextureLoader( GobEntry entry, CmpPalette overridePalette, int celIndex ) : ResourceLoader<SithMount>
{
	protected override object Load()
	{
		var palette = overridePalette ?? Host.DefaultPalette;
		var mat = Host.TryLoadMatFile( entry, palette );
		int clampedCel = Math.Clamp( celIndex, 0, Math.Max( 0, mat.CelCount - 1 ) );
		int sliceBytes = mat.Width * mat.Height * 4;
		var slice = new byte[sliceBytes];
		mat.RgbaData.AsSpan( clampedCel * sliceBytes, sliceBytes ).CopyTo( slice );

		return Texture.Create( mat.Width, mat.Height, ImageFormat.RGBA8888 )
			.WithName( Path )
			.WithData( slice )
			.WithStaticUsage()
			.Finish();
	}
}

/// <summary>Imports a Sith .SPR definition as a native S&amp;box Sprite resource.</summary>
public sealed class SithSpriteLoader( string[] frameTextureUrls, float defaultFps = 16f ) : ResourceLoader<SithMount>
{
	protected override object Load()
	{
		var sprite = new Sprite();
		sprite.Animations.Clear();
		sprite.Animations.Add( new Sprite.Animation
		{
			Name = "default",
			FrameRate = frameTextureUrls.Length > 1 ? defaultFps : 0f,
			LoopMode = frameTextureUrls.Length > 1 ? Sprite.LoopMode.Loop : Sprite.LoopMode.None,
			Origin = new Vector2( 0.5f, 0.5f ),
			Frames = frameTextureUrls.Select( url => new Sprite.Frame { Texture = Texture.Load( url, false ) } ).ToList()
		} );
		return sprite;
	}
}
