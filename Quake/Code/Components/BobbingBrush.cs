namespace Quake;

[Hide]
public sealed class BobbingBrush : Component
{
	[Property] public Vector3 Center { get; set; }
	[Property] public Vector3 SineOffset { get; set; }
	[Property] public Vector3 CosineOffset { get; set; }
	[Property] public float Period { get; set; }
	[Property] public float StartPhase { get; set; }
	[Property] public bool StartOn { get; set; }
	private float phase;
	private bool moving;

	protected override void OnStart()
	{
		phase = StartPhase;
		moving = StartOn;
	}

	public void Toggle()
	{
		if ( Networking.IsHost ) moving = !moving;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !moving || Period == 0 ) return;
		phase = (phase + Time.Delta / Period) % 1;
		var (sin, cos) = System.MathF.SinCos( phase * System.MathF.Tau );
		LocalPosition = Center + SineOffset * sin + CosineOffset * cos;
	}
}
