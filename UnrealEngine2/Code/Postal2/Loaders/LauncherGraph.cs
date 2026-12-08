using Sandbox.Animation;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class LauncherGraph( string mesh, float idleSpeed, float drawSpeed, float chargeSpeed, float fireSpeed, bool directPrimary = false, float fireVariation = 0 ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var path = $"mount://{Host.Ident}/{mesh}";
		var graph = new GraphBuilder().WithSkeleton( Skeleton.Load( $"{path}/skeleton.skel" ) );
		var deploy = graph.BoolParameter( "b_deploy" );
		var primary = graph.BoolParameter( "b_attack" );
		var alternate = graph.BoolParameter( "b_attack2" );
		var released = graph.BoolParameter( "release_charge" );
		var chargePlayback = graph.FloatParameter( "charge_playback", 0, 1 );
		var extra = fireVariation > 0 ? graph.FloatParameter( "fire_speed_extra", 0, fireVariation / fireSpeed ) : null;
		var charging = graph.Compare( chargePlayback, GraphBuilder.FloatComparison.GreaterThanEqual, 1f );
		var machine = graph.StateMachine();
		var fade = new GraphBuilder.TransitionSettings { Duration = 0.05f };
		var idle = State( "Idle", idleSpeed, true );
		var draw = State( "Load", drawSpeed );
		var fireClip = Clip.Load( $"{path}/Shoot1.anim" );
		var pose = graph.Clip( fireClip, new() { Speed = fireSpeed, Looping = false, SampleRootMotion = false } );
		if ( extra is not null ) pose = graph.SpeedScale( pose, graph.Add( extra, 1f ) );
		var playing = machine.AddState( pose );
		var fire = directPrimary ? WeaponTween.Before( graph, machine, fireClip, playing, Weapon.FireTweenDuration ) : playing;
		machine.AddTransition( idle, draw, deploy, fade );
		machine.AddTransition( draw, idle, machine.Completed( draw ), fade );
		machine.AddTransition( playing, idle, machine.Completed( playing ), fade );
		if ( directPrimary ) machine.AddTransition( idle, fire, primary, fade );
		else AddCharge( primary, "Shoot1Prep", "ShootDistanceMax" );
		AddCharge( alternate, "Shoot2Prep", "Shoot2DistanceMax" );
		return graph.Create( machine.Build(), Path );

		void AddCharge( GraphBuilder.Node parameter, string prepClip, string heldClip )
		{
			var windup = ClipNode( prepClip, chargeSpeed, false );
			if ( directPrimary ) windup = graph.ClipVariation( graph.RandomFloat( 0, 2 ), (windup, 1), (ClipNode( "Shoot1Prep", chargeSpeed, false ), 1) );
			var prep = machine.AddState( graph.SpeedScale( windup, chargePlayback ) );
			var held = State( heldClip, 1, true );
			machine.AddTransition( idle, prep, parameter, fade );
			machine.AddTransition( prep, fire, released, fade );
			machine.AddTransition( prep, held, graph.And( charging, machine.Completed( prep ) ), fade );
			machine.AddTransition( held, fire, released, fade );
		}

		GraphBuilder.StateMachineBuilder.State State( string name, float speed, bool loop = false ) =>
			machine.AddState( ClipNode( name, speed, loop ) );

		GraphBuilder.Node ClipNode( string name, float speed, bool loop ) =>
			graph.Clip( Clip.Load( $"{path}/{name}.anim" ), new() { Speed = speed, Looping = loop, SampleRootMotion = false } );
	}
}
