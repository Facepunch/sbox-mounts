using Sandbox.Animation;
using Sandbox.Mounting;
using static Sandbox.Animation.GraphBuilder;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class FlamethrowerGraph( string mesh, float idle, float draw, float prep, float fire, float end, float variation ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		string model = $"mount://{Host.Ident}/{mesh}";
		var graph = new GraphBuilder().WithSkeleton( Skeleton.Load( $"{model}/skeleton.skel" ) );
		var deploy = graph.BoolParameter( "b_deploy" );
		var attack = graph.BoolParameter( "b_attack" );
		var shot = graph.BoolParameter( "stream_shot" );
		var release = graph.BoolParameter( "end_cut" );
		var extra = graph.FloatParameter( "fire_speed_extra", 0, variation );
		var machine = graph.StateMachine();
		var cut = new TransitionSettings { Duration = 0 };
		var tween = new TransitionSettings { Duration = Weapon.FireTweenDuration };
		var rest = machine.AddState( Play( "Idle", idle, true ) );
		var equip = machine.AddState( Play( "Load", draw ) );
		var start = Action( "Shoot1Prep", prep );
		var firing = Action( "Shoot1", fire, graph.Add( extra, 1f ) );
		var stop = Action( "Shoot1End", end );
		machine.AddTransition( rest, equip, deploy, cut );
		machine.AddTransition( equip, rest, machine.Completed( equip ), cut );
		machine.AddTransition( rest, start.First, attack, tween );
		machine.AddTransition( start.Playing, firing.First, shot, tween );
		machine.AddTransition( firing.Playing, firing.First, shot, tween );
		machine.AddTransition( firing.Playing, stop.First, release, tween );
		machine.AddTransition( stop.Playing, rest, machine.Completed( stop.Playing ), cut );
		return graph.Create( machine.Build(), Path );

		Node Play( string name, float speed, bool loop = false ) =>
			graph.Clip( Clip.Load( $"{model}/{name}.anim" ), new() { Speed = speed, Looping = loop, SampleRootMotion = false } );

		(StateMachineBuilder.State First, StateMachineBuilder.State Playing) Action( string name, float speed, Node scale = default )
		{
			var node = Play( name, speed );
			var playing = machine.AddState( scale == default ? node : graph.SpeedScale( node, scale ) );
			return (WeaponTween.Before( graph, machine, Clip.Load( $"{model}/{name}.anim" ), playing, Weapon.FireTweenDuration ), playing);
		}
	}
}
