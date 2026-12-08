using Sandbox.Animation;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class GrenadeLauncherGraph( string mesh, float idle, float draw, float fire, float dualSpeed ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var path = $"mount://{Host.Ident}/{mesh}";
		var graph = new GraphBuilder().WithSkeleton( Skeleton.Load( $"{path}/skeleton.skel" ) );
		var machine = graph.StateMachine();
		var deploy = graph.BoolParameter( "b_deploy" );
		var attack = graph.BoolParameter( "b_attack" );
		var dualAttack = graph.BoolParameter( "dual_attack" );
		var empty = graph.BoolParameter( "last_round" );
		var fade = new GraphBuilder.TransitionSettings { Duration = 0.05f };
		Clip ClipFor( string name ) => Clip.Load( $"{path}/{name}.anim" );
		var rest = machine.AddState( graph.Clip( ClipFor( "Idle" ), new() { Speed = idle, Looping = true, SampleRootMotion = false } ) );
		var load = ClipFor( "Load" );
		var shoot = ClipFor( "Shoot1" );
		var equip = machine.AddState( graph.Clip( load, new() { Speed = draw, SampleRootMotion = false } ) );
		var shot = machine.AddState( graph.Clip( shoot, new() { Speed = fire, SampleRootMotion = false } ) );
		machine.AddTransition( rest, equip, deploy, fade );
		machine.AddTransition( equip, rest, At( equip, load, "Notify_GoIdle" ), fade );
		machine.AddTransition( rest, shot, attack, fade );
		machine.AddTransition( shot, rest, graph.And( empty, At( shot, shoot, "Notify_SkipReload" ) ), fade );
		machine.AddTransition( shot, rest, machine.Completed( shot ), fade );
		var dualClip = ClipFor( "DualFire" );
		var dual = machine.AddState( graph.Clip( dualClip, new() { Speed = dualSpeed, SampleRootMotion = false } ) );
		var start = WeaponTween.Before( graph, machine, dualClip, dual, Weapon.FireTweenDuration );
		machine.AddTransition( rest, start, dualAttack, fade );
		machine.AddTransition( dual, start, dualAttack, fade );
		machine.AddTransition( dual, rest, machine.Completed( dual ), fade );
		return graph.Create( machine.Build(), Path );

		GraphBuilder.Node At( GraphBuilder.StateMachineBuilder.State state, Clip clip, string notify ) =>
			machine.TimeCondition( state, new() { Value = Base.AnimationNotify.TimeOf( clip, notify ) / clip.Duration, Comparison = GraphBuilder.StateMachineBuilder.TimeComparison.GreaterThanEqual } );
	}
}
