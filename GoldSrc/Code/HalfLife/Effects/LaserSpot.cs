using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class LaserSpot : MapEntity
{
	internal SpriteRenderer Dot { get; private set; }

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || Sandbox.Mounting.Directory.Get( "hl1" ) is not HalfLifeMount mount ||
			mount.GetIndexedSprite( "laserdot" ) is not { } sprite ) return;

		var visual = new GameObject( GameObject, true, "Laser glow" ) { NetworkMode = NetworkMode.Never };
		Dot = visual.AddComponent<SpriteRenderer>();
		Dot.Sprite = sprite;
		var image = sprite.Animations[0].Frames[0].Texture;
		Dot.Size = new Vector2( image.Width, image.Height );
		Dot.Additive = true;
	}
}
