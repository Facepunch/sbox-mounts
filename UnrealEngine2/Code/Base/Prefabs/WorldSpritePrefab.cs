using Sandbox;
using Sandbox.Mounting;

namespace UnrealEngine2.Base;

internal sealed class WorldSpritePrefab( string spritePath, float unitsPerPixel, Vector3 offset ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var sprite = GameResource.Load<Sprite>( $"mount://{Host.Ident}/{spritePath}" );
		if ( sprite is null ) return null;
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, "World Model" );
			var visual = new GameObject( root, true, "Sprite" ) { LocalPosition = offset };
			var renderer = visual.AddComponent<SpriteRenderer>();
			renderer.Sprite = sprite;
			renderer.Size = new Vector2( renderer.Texture.Width, renderer.Texture.Height ) * unitsPerPixel;
		}
		return builder.Create();
	}
}
