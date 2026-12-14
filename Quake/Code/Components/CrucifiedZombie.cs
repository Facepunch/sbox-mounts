namespace Quake;

[Hide]
public sealed class CrucifiedZombie : Component
{
	private FrameInterpolation pose;

	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public string Moan { get; set; }

	private int frame, displayedFrame;
	private TimeUntil next;

	protected override void OnUpdate()
	{
		if ( !Renderer.IsValid() ) return;
		if ( next <= 0 )
		{
			displayedFrame = frame;
			if ( frame == 0 && Networking.IsHost && Moan is not null && Game.Random.Float() < 0.1f )
				MapAudio.Play( Moan, WorldPosition );
			next = frame == 0 ? 0.1f : Game.Random.Float( 0.1f, 0.2f );
			frame = (frame + 1) % 6;
		}
		if ( !Application.IsHeadless ) pose.Show( Renderer, displayedFrame );
	}
}
