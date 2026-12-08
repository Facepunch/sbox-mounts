using Sandbox.Animation;
using System.Linq;
using static Sandbox.Animation.GraphBuilder;

namespace UnrealEngine2.Postal2.Weapons;

internal static class WeaponTween
{
	// UE2 blends to frame zero before advancing the clip. Carry the unused part of the last blend tick into playback.
	public static StateMachineBuilder.State Before( GraphBuilder graph, StateMachineBuilder machine, Clip clip, StateMachineBuilder.State playing, float duration, Node blendDuration = default )
	{
		var hold = new ClipBuilder { Skeleton = clip.Skeleton, FrameRate = 1 / clip.Duration };
		var pose = clip.Skeleton.Bones.Select( bone => clip.GetLocalTransform( 0, bone.Index ) ).ToArray();
		hold.AddFrame( pose ).AddFrame( pose );
		var first = machine.AddState( graph.Clip( hold.Create(), new ClipSettings { Looping = false } ) );
		var ready = machine.TimeCondition( first, new() { Type = StateMachineBuilder.TimeComparisonType.TimeInState,
			Comparison = StateMachineBuilder.TimeComparison.GreaterThanEqual, Value = duration, InputValue = blendDuration } );
		// During the incoming blend, MatchSourceTime still includes the outgoing animation's clock.
		var fullyInHold = machine.Completed( first, clip.Duration, default, requireFullyInState: true );
		machine.AddTransition( first, playing, graph.And( ready, fullyInHold ), new TransitionSettings { Duration = 0, TimeMode = TransitionTimeMode.MatchSourceTime,
			MatchTimeInSeconds = true, TimeOffset = -duration, TimeOffsetOverride = blendDuration is null ? default : graph.Negate( blendDuration ) } );
		return first;
	}
}
