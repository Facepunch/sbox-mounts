using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class LaserSpot : MapEntity
{
	internal SpriteRenderer Dot { get; private set; }
	internal string EffectMountId { get; set; }

	protected override void OnStart() =>
		Dot = Create( GameObject, Sandbox.Mounting.Directory.Get( EffectMountId ?? "hl1" ) as GameMount, "Laser glow" );

	internal static SpriteRenderer Create( GameObject parent, GameMount mount, string name )
	{
		if ( Application.IsDedicatedServer || mount?.GetIndexedSprite( "laserdot" ) is not { } sprite ) return null;
		var visual = new GameObject( parent, true, name ) { NetworkMode = NetworkMode.Never };
		var dot = visual.AddComponent<SpriteRenderer>();
		dot.Sprite = sprite;
		var image = sprite.Animations[0].Frames[0].Texture;
		dot.Size = new Vector2( image.Width, image.Height );
		dot.Additive = true;
		return dot;
	}
}
