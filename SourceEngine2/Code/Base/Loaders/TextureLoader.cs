using Sandbox;
using Sandbox.Mounting;

namespace SourceEngine2.Base;

sealed class TextureLoader( Content content, string file ) : ResourceLoader
{
	protected override object Load() => content.ReadTexture( Path, file );

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.GameResource;
		return name == "static.sprite" ? new SpriteLoader() : null;
	}
}

file sealed class SpriteLoader : ResourceLoader
{
	protected override object Load() => Sprite.FromTexture( Texture.Load( Parent.Path, false ) );
}
