using Sandbox.Animation;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class AttachmentAttackGraph( string mesh, string sequence, float delay, float speed ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		string path = $"mount://{Host.Ident}/models/{mesh}.vmdl";
		var graph = new GraphBuilder().WithSkeleton( Skeleton.Load( $"{path}/skeleton.skel" ) );
		var clip = Clip.Load( $"{path}/{sequence}.anim" );
		var trigger = graph.Or( graph.BoolParameter( "b_attack" ), graph.BoolParameter( "b_attack2" ) );
		var machine = graph.StateMachine();
		var idle = machine.AddState( graph.Pose( clip, new GraphBuilder.PoseSettings { FixedTime = 0 } ) );
		var waiting = machine.AddState( graph.Pose( clip, new GraphBuilder.PoseSettings { FixedTime = 0 } ) );
		var attack = machine.AddState( graph.Clip( clip, new() { Speed = speed, SampleRootMotion = false } ) );
		var instant = new GraphBuilder.TransitionSettings { Duration = 0 };
		machine.AddTransition( idle, waiting, trigger, instant );
		machine.AddTransition( attack, waiting, trigger, instant );
		machine.AddTransition( waiting, attack, machine.TimeCondition( waiting, new()
		{
			Type = GraphBuilder.StateMachineBuilder.TimeComparisonType.TimeInState,
			Comparison = GraphBuilder.StateMachineBuilder.TimeComparison.GreaterThanEqual, Value = delay
		} ), instant );
		machine.AddTransition( attack, idle, machine.Completed( attack ), instant );
		return graph.Create( machine.Build(), Path );
	}
}
