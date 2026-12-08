using Sandbox.Animation;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class EnsmallenGraph( string mesh, float idleSpeed, float drawSpeed, float attackSpeed ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		string path = $"mount://{Host.Ident}/{mesh}";
		var graph = new GraphBuilder().WithSkeleton( Skeleton.Load( $"{path}/skeleton.skel" ) );
		var deploy = graph.BoolParameter( "b_deploy" );
		var attack = graph.BoolParameter( "b_attack" );
		var missed = graph.BoolParameter( "miss" );
		var hit = graph.BoolParameter( "inject" );
		var machine = graph.StateMachine();
		var fade = new GraphBuilder.TransitionSettings { Duration = 0.05f };
		var idle = State( "Idle", idleSpeed, true );
		var draw = State( "Load", drawSpeed );
		var jab = State( "Jab", attackSpeed );
		var miss = State( "Jab_finish", attackSpeed );
		var inject = State( "Inject", attackSpeed );
		var finish = State( "Inject_finish", attackSpeed );
		machine.AddTransition( idle, draw, deploy, fade );
		machine.AddTransition( draw, idle, machine.Completed( draw ), fade );
		machine.AddTransition( idle, jab, attack, fade );
		machine.AddTransition( jab, miss, missed, fade );
		machine.AddTransition( jab, inject, hit, fade );
		machine.AddTransition( miss, idle, machine.Completed( miss ), fade );
		machine.AddTransition( inject, finish, machine.Completed( inject ), fade );
		machine.AddTransition( finish, idle, machine.Completed( finish ), fade );
		return graph.Create( machine.Build(), Path );

		GraphBuilder.StateMachineBuilder.State State( string name, float speed, bool loop = false ) =>
			machine.AddState( graph.Clip( Clip.Load( $"{path}/{name}.anim" ), new() { Speed = speed, Looping = loop, SampleRootMotion = false } ) );
	}
}
