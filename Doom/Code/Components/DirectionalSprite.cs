namespace Doom;

public sealed class DirectionalSprite : Component, Component.ExecuteInEditor
{
	[Property] public SpriteRenderer Renderer { get; set; }

	private Monster monster;
	private Vector3 lastPosition;
	protected override void OnStart()
	{
		monster = GetComponent<Monster>();
		lastPosition = WorldPosition;
	}

	protected override void OnPreRender()
	{
		if ( Application.IsHeadless || !Renderer.IsValid() ) return;

		var camera = Scene.Camera;
		if ( !camera.IsValid() && Scene.IsEditor ) camera = Application.Editor.Camera;
		if ( !camera.IsValid() ) return;

		var direction = WorldRotation.Inverse * (camera.WorldPosition - WorldPosition);
		int view = (int)System.MathF.Floor( System.MathF.Atan2( direction.y, direction.x ) * (4f / System.MathF.PI) + 0.5f ) & 7;
		if ( Renderer.Sprite?.GetAnimation( view ) is not { Frames.Count: > 0 } anim )
			return;

		if ( Renderer.CurrentAnimation != anim ) Renderer.PlayAnimation( view );

		bool moving = WorldPosition.DistanceSquared( lastPosition ) > 0.0001f;
		lastPosition = WorldPosition;

		int frame = monster.IsValid()
			? monster.Frame( (int)(Time.Now * 35), moving ) % anim.Frames.Count
			: (int)(Time.Now * anim.FrameRate) % anim.Frames.Count;
		if ( Renderer.CurrentFrameIndex != frame ) Renderer.CurrentFrameIndex = frame;
	}
}
