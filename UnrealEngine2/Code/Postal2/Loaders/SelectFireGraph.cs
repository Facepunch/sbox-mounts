using Sandbox.Animation;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record ModeClips( string Idle, string Draw, string Shoot, string Reload, string Switch, float FireSpeed, float Accuracy );
internal sealed record AutoFireCycle( string Prep, float PrepSpeed, string Loop, float LoopSpeed, string End, float EndSpeed );

internal sealed class SelectFireGraph( string mesh, ModeClips semi, ModeClips burst, ModeClips auto, float idleSpeed, float drawSpeed, float switchSpeed, float reloadSpeed, AutoFireCycle cycle ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		string model = $"mount://{Host.Ident}/models/{mesh}.vmdl";
		var builder = new GraphBuilder().WithSkeleton( Skeleton.Load( $"{model}/skeleton.skel" ) );
		var automatic = builder.BoolParameter( "automatic" );
		var deployTrigger = builder.BoolParameter( "b_deploy" );
		var attackTrigger = builder.BoolParameter( "b_attack" );
		var reloadTrigger = builder.BoolParameter( "b_reload" );
		var switchTrigger = builder.BoolParameter( "b_switch" );
		var cycling = cycle is null ? default : builder.BoolParameter( "cycling" );
		var bursting = burst is null ? default : builder.BoolParameter( "burst" );
		var manual = burst is null ? builder.Not( automatic ) : builder.And( builder.Not( automatic ), builder.Not( bursting ) );
		var machine = builder.StateMachine();
		var fade = new GraphBuilder.TransitionSettings { Duration = 0.05f };
		var cut = new GraphBuilder.TransitionSettings { Duration = 0 };
		GraphBuilder.Node ClipNode( string name, float speed, bool loop ) =>
			builder.Clip( Clip.Load( $"{model}/{name}.anim" ), new() { Speed = speed, Looping = loop, SampleRootMotion = false } );
		GraphBuilder.StateMachineBuilder.State State( System.Func<ModeClips, string> name, float speed, bool loop = false )
		{
			var first = ClipNode( name( semi ), speed, loop );
			var last = ClipNode( name( auto ), speed, loop );
			return machine.AddState( burst is null ? builder.ClipSelector( (first, manual), (last, automatic) )
				: builder.ClipSelector( (first, manual), (ClipNode( name( burst ), speed, loop ), bursting), (last, automatic) ) );
		}

		var idle = State( m => m.Idle, idleSpeed, true );
		if ( cycle is not null )
		{
			var prep = machine.AddState( ClipNode( cycle.Prep, cycle.PrepSpeed, false ) );
			var loop = machine.AddState( ClipNode( cycle.Loop, cycle.LoopSpeed, true ) );
			var end = machine.AddState( ClipNode( cycle.End, cycle.EndSpeed, false ) );
			machine.AddTransition( idle, prep, cycling, cut );
			machine.AddTransition( prep, loop, builder.StateCompletedCondition( prep, 0, default ), cut );
			machine.AddTransition( loop, end, builder.Not( cycling ), cut );
			machine.AddTransition( end, idle, builder.StateCompletedCondition( end, 0, default ), cut );
		}
		Action( State( m => m.Draw, drawSpeed ), deployTrigger );
		if ( burst is null )
		{
			var shot = machine.AddState( builder.ClipSelector( (ClipNode( semi.Shoot, semi.FireSpeed, false ), manual),
				(ClipNode( auto.Shoot, auto.FireSpeed, false ), automatic) ) );
			Action( shot, attackTrigger );
		}
		else
		{
			TweenAction( semi.Shoot, semi.FireSpeed, builder.And( attackTrigger, manual ), true );
			TweenAction( burst.Shoot, burst.FireSpeed, builder.And( attackTrigger, bursting ) );
			Action( machine.AddState( ClipNode( auto.Shoot, auto.FireSpeed, false ) ), builder.And( attackTrigger, automatic ) );
		}
		TweenAction( semi.Reload, reloadSpeed, builder.And( reloadTrigger, manual ) );
		TweenAction( auto.Reload, reloadSpeed, builder.And( reloadTrigger, automatic ) );
		if ( burst is not null ) TweenAction( burst.Reload, reloadSpeed, builder.And( reloadTrigger, bursting ) );
		var changeMode = State( m => m.Switch, switchSpeed );
		machine.AddTransition( idle, changeMode, switchTrigger, cut );
		machine.AddTransition( changeMode, idle, builder.StateCompletedCondition( changeMode, 0, default ), fade );
		return builder.Create( machine.Build(), Path );

		void TweenAction( string name, float speed, GraphBuilder.Node trigger, bool canRefire = false )
		{
			var clip = Clip.Load( $"{model}/{name}.anim" );
			var pose = builder.Clip( clip, new() { Speed = speed, Looping = false, SampleRootMotion = false } );
			if ( canRefire ) pose = builder.SpeedScale( pose, builder.Cached( builder.Switch( trigger, 0f, 1f ), cacheOnInit: false ) );
			var playing = machine.AddState( pose );
			var first = WeaponTween.Before( builder, machine, clip, playing, Weapon.FireTweenDuration );
			machine.AddTransition( idle, first, trigger, fade );
			if ( canRefire ) machine.AddTransition( playing, first, trigger, fade );
			machine.AddTransition( playing, idle, machine.Completed( playing ), fade );
		}

		void Action( GraphBuilder.StateMachineBuilder.State state, GraphBuilder.Node trigger )
		{
			machine.AddTransition( idle, state, trigger, fade );
			machine.AddTransition( state, idle, builder.StateCompletedCondition( state, fade.Duration, default ), fade );
		}
	}
}
