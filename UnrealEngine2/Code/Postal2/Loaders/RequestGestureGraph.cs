using Sandbox.Animation;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class RequestGestureGraph( RequestGestureSetup gesture, string idle, float idleSpeed ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		string path = $"mount://{Host.Ident}/{gesture.Mesh}";
		var graph = new GraphBuilder().WithSkeleton( Skeleton.Load( $"{path}/skeleton.skel" ) );
		var machine = graph.StateMachine();
		var fade = new GraphBuilder.TransitionSettings { Duration = Weapon.FireTweenDuration };
		var extra = gesture.Variation > 0 ? graph.FloatParameter( "gesture_speed", 1, 1 + gesture.Variation / gesture.Speed ) : default;
		var lowerSpeed = gesture.Can is not null && gesture.Variation > 0 ? graph.FloatParameter( "lower_speed", 1, 1 + gesture.Variation / gesture.Speed ) : extra;
		var deploy = graph.BoolParameter( "b_deploy" );
		var attack = graph.BoolParameter( "b_attack" );
		var accepted = gesture.Petition is null ? default : graph.BoolParameter( "sign" );
		var waiting = gesture.PhotoEndDelay.HasValue || gesture.Can is not null ? graph.BoolParameter( "wait_for_reply" ) : default;
		var rest = State( idle, idleSpeed, loop: true );
		var draw = State( gesture.Draw, gesture.DrawSpeed );
		var begin = State( gesture.Begin, gesture.Speed, scale: extra );
		machine.AddTransition( rest, draw, deploy, fade );
		machine.AddTransition( draw, rest, machine.Completed( draw ), fade );
		var request = First( gesture.Begin, begin );
		machine.AddTransition( rest, request, attack, fade );
		if ( gesture.End is null ) machine.AddTransition( begin, rest, machine.Completed( begin ), fade );
		else
		{
			var end = State( gesture.End, gesture.Speed, scale: lowerSpeed );
			var lower = gesture.AskTime is float time
				? machine.TimeCondition( begin, new() { Type = GraphBuilder.StateMachineBuilder.TimeComparisonType.TimeInState,
					Comparison = GraphBuilder.StateMachineBuilder.TimeComparison.GreaterThanEqual, Value = time - Weapon.FireTweenDuration } )
				: machine.Completed( begin );
			var closing = First( gesture.End, end );
			if ( waiting is not null )
			{
				var loop = State( "Gesture_Loop", gesture.Speed, loop: true );
				machine.AddTransition( begin, First( "Gesture_Loop", loop ), graph.And( lower, waiting ), fade );
				machine.AddTransition( loop, closing, graph.Not( waiting ), fade );
				lower = graph.And( lower, graph.Not( waiting ) );
			}
			machine.AddTransition( begin, closing, lower, fade );
			machine.AddTransition( end, rest, machine.Completed( end ), fade );
		}
		if ( gesture.Petition is not null )
		{
			var sign = State( "GetSignature", gesture.Speed );
			var first = First( "GetSignature", sign );
			machine.AddTransition( rest, first, accepted, fade );
			machine.AddTransition( begin, first, accepted, fade );
			machine.AddTransition( sign, rest, machine.Completed( sign ), fade );
		}
		return graph.Create( machine.Build(), Path );

		GraphBuilder.StateMachineBuilder.State First( string name, GraphBuilder.StateMachineBuilder.State playing ) =>
			WeaponTween.Before( graph, machine, Clip.Load( $"{path}/{name}.anim" ), playing, Weapon.FireTweenDuration );

		GraphBuilder.StateMachineBuilder.State State( string clip, float speed, GraphBuilder.Node scale = default, bool loop = false )
		{
			var pose = graph.Clip( Clip.Load( $"{path}/{clip}.anim" ), new() { Speed = speed, Looping = loop, SampleRootMotion = false } );
			return machine.AddState( scale != default ? graph.SpeedScale( pose, scale ) : pose );
		}
	}
}
