namespace Doom;

public sealed class DirectionalSprite : Component
{
	[Property] public SpriteRenderer Renderer { get; set; }

	private Monster monster;
	private Vector3 lastPosition;
	protected override void OnStart()
	{
		monster = GetComponent<Monster>();
		lastPosition = WorldPosition;
	}

	protected override void OnUpdate()
	{
		if ( Application.IsHeadless || !Renderer.IsValid() || !Scene.Camera.IsValid() ) return;
		var direction = WorldRotation.Inverse * (Scene.Camera.WorldPosition - WorldPosition);
		int view = (int)System.MathF.Floor( System.MathF.Atan2( direction.y, direction.x ) * (4f / System.MathF.PI) + 0.5f ) & 7;
		if ( Renderer.Sprite?.GetAnimation( view ) is not { Frames.Count: > 0 } anim ) return;
		if ( Renderer.CurrentAnimation != anim ) Renderer.PlayAnimation( view );
		bool moving = WorldPosition.DistanceSquared( lastPosition ) > 0.0001f;
		lastPosition = WorldPosition;
		int frame = monster.IsValid()
			? monster.Frame( (int)(Time.Now * 35), moving ) % anim.Frames.Count
			: (int)(Time.Now * anim.FrameRate) % anim.Frames.Count;
		if ( Renderer.CurrentFrameIndex != frame ) Renderer.CurrentFrameIndex = frame;
	}
}
