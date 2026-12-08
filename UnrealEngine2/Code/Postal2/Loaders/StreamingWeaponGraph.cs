using Sandbox.Animation;
using Sandbox.Mounting;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record StreamClips( string Start, string Cut, string End, string[] Swings );

internal sealed class StreamingWeaponGraph( string mesh, float idle, float draw, float prep, float cut, float end, float alternate, StreamClips clips, float swingTween = 0 ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var model = $"mount://{Host.Ident}/{mesh}";
		var graph = new GraphBuilder().WithSkeleton( Skeleton.Load( $"{model}/skeleton.skel" ) );
		var deploy = graph.BoolParameter( "b_deploy" );
		var attack = graph.BoolParameter( "b_attack" );
		var endCut = graph.BoolParameter( "end_cut" );
		var swings = clips.Swings.Select( name => (name, trigger: graph.BoolParameter( name )) ).ToArray();
		var machine = graph.StateMachine();
		var fade = new GraphBuilder.TransitionSettings { Duration = Weapon.FireTweenDuration };
		var rest = State( "Idle", idle, true );
		var equip = State( "Load", draw );
		var start = State( clips.Start, prep );
		var loop = State( clips.Cut, cut, true );
		var stop = State( clips.End, end );
		machine.AddTransition( rest, equip, deploy, fade );
		machine.AddTransition( equip, rest, machine.Completed( equip ), fade );
		var release = Tween( clips.End, stop );
		machine.AddTransition( rest, Tween( clips.Start, start ), attack, fade );
		machine.AddTransition( start, release, endCut, fade );
		machine.AddTransition( start, loop, machine.Completed( start ), fade );
		machine.AddTransition( loop, release, endCut, fade );
		machine.AddTransition( stop, rest, machine.Completed( stop ), fade );
		foreach ( var (name, trigger) in swings )
		{
			var swing = State( name, alternate );
			var swingStart = swingTween > 0 ? WeaponTween.Before( graph, machine, Clip.Load( $"{model}/{name}.anim" ), swing, swingTween ) : swing;
			machine.AddTransition( rest, swingStart, trigger, fade );
			machine.AddTransition( swing, rest, machine.Completed( swing ), fade );
		}
		return graph.Create( machine.Build(), Path );

		GraphBuilder.StateMachineBuilder.State Tween( string name, GraphBuilder.StateMachineBuilder.State playing ) =>
			WeaponTween.Before( graph, machine, Clip.Load( $"{model}/{name}.anim" ), playing, Weapon.FireTweenDuration );

		GraphBuilder.StateMachineBuilder.State State( string name, float speed, bool looped = false ) =>
			machine.AddState( graph.Clip( Clip.Load( $"{model}/{name}.anim" ), new() { Speed = speed, Looping = looped, SampleRootMotion = false } ) );
	}
}
