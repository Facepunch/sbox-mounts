using Sandbox;
using Sandbox.Mounting;

namespace UnrealEngine2.Base;

internal sealed class TextureSprite( string texture ) : ResourceLoader<GameMount>
{
	protected override object Load() => Sprite.FromTexture( Texture.Load( $"mount://{Host.Ident}/{texture}" ) );
}
