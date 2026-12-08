using Sandbox.Animation;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class CatSilencerGraph( string model, string idle, string fire ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		string path = $"mount://{Host.Ident}/{model}";
		var rest = Clip.Load( $"{path}/{idle}.anim" );
		var recoil = Clip.Load( $"{path}/{fire}.anim" );
		var graph = new GraphBuilder().WithSkeleton( rest.Skeleton );
		var shot = graph.BoolParameter( "b_attack" );
		var machine = graph.StateMachine();
		var ready = machine.AddState( graph.Clip( rest, new() { Looping = true, SampleRootMotion = false } ) );
		var attack = Fire();
		var repeat = Fire();
		var instant = new GraphBuilder.TransitionSettings { Duration = 0 };
		machine.AddTransition( ready, attack, shot, instant );
		machine.AddTransition( attack, repeat, shot, instant );
		machine.AddTransition( repeat, attack, shot, instant );
		machine.AddTransition( attack, ready, machine.Completed( attack ), instant );
		machine.AddTransition( repeat, ready, machine.Completed( repeat ), instant );
		return graph.Create( machine.Build(), Path );

		GraphBuilder.StateMachineBuilder.State Fire() => machine.AddState( graph.Clip( recoil, new() { Looping = false, SampleRootMotion = false } ) );
	}
}
