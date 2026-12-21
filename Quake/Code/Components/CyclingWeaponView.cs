namespace Quake;

public sealed class CyclingWeaponView : BaseWeaponModel
{
	private FrameInterpolation pose;

	[Property] public int Frames { get; set; } = 8;
	[Property] public int FrameStride { get; set; } = 1;
	private int frame;
	private TimeSince lastShot;

	public override void OnAttack( Vector3? hitPoint = null, Vector3? origin = null )
	{
		base.OnAttack( hitPoint, origin );
		frame = frame % Frames + 1;
		lastShot = 0;
		pose.Show( Renderer, 1 + (frame - 1) * FrameStride );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( lastShot >= 0.15f ) frame = 0;
		pose.Show( Renderer, frame == 0 ? 0 : 1 + (frame - 1) * FrameStride );
	}
}
