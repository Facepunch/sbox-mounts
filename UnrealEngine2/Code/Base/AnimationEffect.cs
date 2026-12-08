using Sandbox.Animation;

namespace UnrealEngine2.Base;

public sealed class AnimationEffect : AnimationEvent
{
	public string EffectClass { get; set; }
	public string Bone { get; set; }
	public bool Attach { get; set; }
	public string Tag { get; set; }
	public Vector3 Offset { get; set; }
	public float Scale { get; set; } = 1;
}

public sealed class AnimationDestroyEffect : AnimationEvent
{
	public string Tag { get; set; }
	public bool ExpireParticles { get; set; } = true;
}
