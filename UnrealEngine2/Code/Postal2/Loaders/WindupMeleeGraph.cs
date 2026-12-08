using Sandbox.Animation;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class WindupMeleeGraph( string mesh, string prep, string hold, float idle, float draw, float swingPrep, float throwPrep, float held, float swing, float toss, float prepVariation, float swingVariation, float holster ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var path = $"mount://{Host.Ident}/{mesh}";
		var graph = new GraphBuilder().WithSkeleton( Skeleton.Load( $"{path}/skeleton.skel" ) );
		var deploy = graph.BoolParameter( "b_deploy" );
		var prepSwing = graph.BoolParameter( "prep_swing" );
		var prepThrow = graph.BoolParameter( "prep_throw" );
		var strike = graph.BoolParameter( "b_attack" );
		var launch = graph.BoolParameter( "b_attack2" );
		var thrown = graph.BoolParameter( "thrown" );
		var prepExtra = graph.FloatParameter( "prep_speed_extra", 0, prepVariation / System.Math.Min( swingPrep, throwPrep ) );
		var fireExtra = graph.FloatParameter( "fire_speed_extra", 0, swingVariation / swing );
		var machine = graph.StateMachine();
		var fade = new GraphBuilder.TransitionSettings { Duration = 0.05f };
		var rest = State( "Idle", idle, true );
		var equip = State( "Load", draw );
		machine.AddTransition( rest, equip, deploy, fade );
		machine.AddTransition( equip, rest, machine.Completed( equip ), fade );
		Action( prep, hold, "Shoot1", swingPrep, swing, prepSwing, strike );
		var throwing = Action( "PrepThrow", "ThrowIdle", "Shoot2", throwPrep, toss, prepThrow, launch );
		var empty = State( "HolsterEmpty", holster );
		machine.AddTransition( throwing, empty, thrown, fade );
		machine.AddTransition( empty, equip, deploy, fade );
		return graph.Create( machine.Build(), Path );

		GraphBuilder.StateMachineBuilder.State State( string name, float speed, bool loop = false, GraphBuilder.Node extra = default )
		{
			var clip = graph.Clip( Clip.Load( $"{path}/{name}.anim" ), new() { Speed = speed, Looping = loop, SampleRootMotion = false } );
			return machine.AddState( extra == default ? clip : graph.SpeedScale( clip, graph.Add( extra, 1f ) ) );
		}

		GraphBuilder.StateMachineBuilder.State Action( string prepClip, string holdClip, string releaseClip, float prepSpeed, float releaseSpeed, GraphBuilder.Node begin, GraphBuilder.Node trigger )
		{
			var prep = State( prepClip, prepSpeed, extra: prepExtra );
			var hold = State( holdClip, held, true );
			var release = State( releaseClip, releaseSpeed, extra: trigger == strike ? fireExtra : default );

			machine.AddTransition( rest, prep, begin, fade );
			machine.AddTransition( prep, release, trigger, fade );
			machine.AddTransition( prep, hold, machine.Completed( prep ), fade );
			machine.AddTransition( hold, release, trigger, fade );
			machine.AddTransition( release, rest, machine.Completed( release ), fade );
			return release;
		}
	}
}
