using Sandbox.Animation;

namespace UnrealEngine2.Base;

public sealed class AnimationSound : AnimationEvent
{
	public string Sample { get; set; }
	public float Volume { get; set; } = 1;
	public float Radius { get; set; }
}
