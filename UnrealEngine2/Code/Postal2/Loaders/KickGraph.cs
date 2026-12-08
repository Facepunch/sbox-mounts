using Sandbox.Animation;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class KickGraph( string model, AttackAnimations attacks ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var clip = Clip.Load( $"mount://{Host.Ident}/{model}/Shoot1.anim" );
		var graph = new GraphBuilder().WithSkeleton( clip.Skeleton );
		var attack = graph.BoolParameter( "b_attack" );
		var extra = graph.FloatParameter( "fire_speed_extra", 0, attacks.ShootSpeedVariation / attacks.ShootSpeed );
		var machine = graph.StateMachine();
		var ready = machine.AddState( graph.Pose( clip, new GraphBuilder.PoseSettings { FixedTime = 0 } ) );
		var playing = machine.AddState( graph.SpeedScale( graph.Clip( clip, new() { Speed = attacks.ShootSpeed, Looping = false, SampleRootMotion = false } ), graph.Add( extra, 1f ) ) );
		// The first kick starts immediately. Later kicks blend from the previous kick's final pose.
		var restart = WeaponTween.Before( graph, machine, clip, playing, Weapon.FireTweenDuration );
		machine.AddTransition( ready, playing, attack, new GraphBuilder.TransitionSettings { Duration = 0 } );
		machine.AddTransition( playing, restart, attack, new GraphBuilder.TransitionSettings { Duration = Weapon.FireTweenDuration } );
		return graph.Create( machine.Build(), Path );
	}
}
