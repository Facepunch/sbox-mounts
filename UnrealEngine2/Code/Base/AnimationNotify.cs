using Sandbox.Animation;
using System.Linq;

namespace UnrealEngine2.Base;

public sealed class AnimationNotify : AnimationEvent
{
	public string Name { get; set; }

	internal static float TimeOf( Clip clip, string name ) => clip.GetEvents<AnimationNotify>().First( e => e.Data.Name == name ).StartTime;
}
