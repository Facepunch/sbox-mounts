using Sandbox;

namespace SourceEngine2.Base;

// Constant rotation is deterministic in scene time. No per-frame transform traffic.
[Hide]
sealed class RotatingBrush : Component
{
	[Property] public Vector3 Axis { get; set; }
	[Property] public float Speed { get; set; }
	Rotation start;

	protected override void OnStart() => start = LocalRotation;
	protected override void OnFixedUpdate() => LocalRotation = Rotation.FromAxis( Axis, Time.Now * Speed ) * start;
}
