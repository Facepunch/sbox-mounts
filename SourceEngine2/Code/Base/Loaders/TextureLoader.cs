using Sandbox;
using Sandbox.Mounting;

namespace SourceEngine2.Base;

sealed class TextureLoader( Content content, string file ) : ResourceLoader
{
	protected override object Load() => content.ReadTexture( Path, file );

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.GameResource;
		return name switch
		{
			"static.sprite" => new SpriteLoader(),
			"luminance.sprite" => new LuminanceSpriteLoader(),
			_ => null
		};
	}
}

file sealed class SpriteLoader : ResourceLoader
{
	protected override object Load() => Sprite.FromTexture( Texture.Load( Parent.Path, false ) );
}

// Sprite cards can use luminance from a colour texture as a monochrome mask.
// Convert it once for the mounted sprite, preserving the original alpha.
file sealed class LuminanceSpriteLoader : ResourceLoader
{
	protected override object Load()
	{
		var texture = Texture.Load( Parent.Path, false );
		if ( !texture.IsValid() || texture.IsError ) return null;
		var pixels = texture.GetPixels();
		foreach ( ref var pixel in new System.Span<Color32>( pixels ) )
		{
			byte value = (byte)(pixel.r * 0.2126f + pixel.g * 0.7152f + pixel.b * 0.0722f);
			pixel.r = pixel.g = pixel.b = value;
		}
		var mask = Texture.Create( texture.Width, texture.Height ).WithData<Color32>( pixels ).WithMips().Finish();
		return Sprite.FromTexture( mask );
	}
}
