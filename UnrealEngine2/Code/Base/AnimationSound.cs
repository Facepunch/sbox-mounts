using Sandbox.Animation;

namespace UnrealEngine2.Base;

public sealed class AnimationSound : AnimationEvent
{
	public string Sample { get; set; }
	/// <summary>
	/// When the notify plays a UE2 <c>SoundGroup</c> (Killing Floor's Zed footsteps, bites and screams), the samples it
	/// picks from at random, as mount URLs; <see cref="Sample"/> is then the group's own path, which has no audio.
	/// </summary>
	public string[] Samples { get; set; }
	public float Volume { get; set; } = 1;
	public float Radius { get; set; }
}
