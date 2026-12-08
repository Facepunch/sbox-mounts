using Sandbox.Animation;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class GrenadeCatGraph( string model ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		string path = $"mount://{Host.Ident}/{model}";
		var fall = Clip.Load( $"{path}/fall.anim" );
		var graph = new GraphBuilder().WithSkeleton( fall.Skeleton );
		var grounded = graph.BoolParameter( "grounded" );
		var running = graph.BoolParameter( "running" );
		var machine = graph.StateMachine();
		GraphBuilder.StateMachineBuilder.State Loop( Clip clip, float speed ) => machine.AddState( graph.Clip( clip, new() { Speed = speed, Looping = true, SampleRootMotion = false } ) );
		var air = Loop( fall, 1 );
		var walk = Loop( Clip.Load( $"{path}/walk.anim" ), 1 );
		var run = Loop( Clip.Load( $"{path}/run.anim" ), 2.5f );
		var fade = new GraphBuilder.TransitionSettings { Duration = 0.2f };
		machine.AddTransition( air, walk, grounded, fade );
		machine.AddTransition( walk, run, running, fade );
		machine.AddTransition( run, walk, graph.Not( running ), fade );
		return graph.Create( machine.Build(), Path );
	}
}
