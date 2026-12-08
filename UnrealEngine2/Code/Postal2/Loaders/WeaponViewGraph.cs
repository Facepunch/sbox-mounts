using Sandbox.Animation;
using Sandbox.Mounting;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

internal readonly record struct SwingClip( string Name, bool Secondary = false )
{
	public string Trigger => Secondary ? $"alt_{Name}" : Name;
}

internal sealed record AttackAnimations( float ShootSpeed, float ShootSpeedVariation, float AlternateSpeed, float ReloadSpeed = 0 )
{
	public SwingClip[] Swings { get; init; }
	public float? RightPunchVariation { get; init; }
	public float ChargeSpeed { get; init; }
	public float ReleaseFrame { get; init; }
}

internal sealed class WeaponViewGraph( string modelPath, float idleSpeed, float drawSpeed, AttackAnimations attacks = null, string idle = "Idle", string draw = "Load" ) : ResourceLoader<GameMount>
{
	public HandGestureSetup Gestures { get; init; }
	public (string Clip, float Speed, int Weight)[] IdleVariations { get; init; }
	public float ZoomSpeed { get; init; }
	public (float WaitSpeed, float WaitVariation, float CatchSpeed)? ReturningBlade { get; init; }
	public float FireTween { get; init; }
	public bool DualFire { get; init; }
	public bool DualReload { get; init; }
	public float AlternateTween { get; init; }
	public float ReloadTween { get; init; }
	public float DeployBlend { get; init; } = 0.05f;

	protected override object Load()
	{
		string model = $"mount://{Host.Ident}/{modelPath}";
		var builder = new GraphBuilder().WithSkeleton( Skeleton.Load( $"{model}/skeleton.skel" ) );
		var attack = attacks is null ? default : builder.BoolParameter( "b_attack" );
		var alternate = attacks?.AlternateSpeed > 0 ? builder.BoolParameter( "b_attack2" ) : default;
		var charge = attacks?.ChargeSpeed > 0 ? builder.BoolParameter( "wind_up" ) : default;
		var deploy = builder.BoolParameter( "b_deploy" );
		var bladeCaught = ReturningBlade.HasValue ? builder.BoolParameter( "blade_caught" ) : default;
		var zoomIn = ZoomSpeed > 0 ? builder.BoolParameter( "b_zoom_in" ) : default;
		var zoomOut = ZoomSpeed > 0 ? builder.BoolParameter( "b_zoom_out" ) : default;
		var reloading = attacks is null ? default : builder.BoolParameter( "b_reload" );
		float variation = attacks is null ? 0 : System.Math.Max( attacks.ShootSpeedVariation / attacks.ShootSpeed, attacks.RightPunchVariation ?? 0 );
		var extraSpeed = variation > 0 ? builder.FloatParameter( "fire_speed_extra", 0, variation ) : default;
		var swings = attacks?.Swings?.Select( swing => (swing, trigger: builder.BoolParameter( swing.Trigger )) ).ToArray();
		var gestures = Gestures?.Clips.Select( name => (name, trigger: builder.BoolParameter( name )) ).ToArray();
		var gestureSpeed = Gestures?.Variation > 0 ? builder.FloatParameter( "gesture_speed", 1, 1 + Gestures.Variation / System.Math.Min( Gestures.PrimarySpeed, Gestures.SecondarySpeed ) ) : default;
		var refireElapsed = FireTween > 0 ? builder.FloatParameter( "refire_elapsed", 0, FireTween ) : default;
		var dual = DualFire && Host.HasSequence( model, "DualFire" ) ? builder.BoolParameter( "dual_wield" ) : default;
		var dualReload = DualReload && Host.HasSequence( model, "DualReload" ) ? builder.BoolParameter( "dual_reload" ) : default;
		var machine = builder.StateMachine();
		GraphBuilder.Node Play( string name, float speed, bool loop = false, GraphBuilder.Node restart = default ) =>
			builder.Clip( Clip.Load( $"{model}/{name}.anim" ), new() { Speed = speed, Looping = loop, ResetTime = restart, SampleRootMotion = false } );

		var idleState = machine.AddState( IdleVariations is null ? Play( idle, idleSpeed, true ) : VaryIdle() );
		var drawState = machine.AddState( Play( draw, drawSpeed ) );
		var fade = new GraphBuilder.TransitionSettings { Duration = 0.05f };
		AddAction( drawState, deploy, new GraphBuilder.TransitionSettings { Duration = DeployBlend } );
		if ( ReturningBlade is { } blade )
		{
			var clip = Clip.Load( $"{model}/Shoot2.anim" );
			var release = Base.AnimationNotify.TimeOf( clip, "NotifyMacheteThrow" ) / clip.Duration;
			var toss = machine.AddState( Play( "Shoot2", attacks.AlternateSpeed ) );
			var waiting = machine.AddState( Cycle( () => builder.SpeedScale( Play( "BladeWait", 1 ),
				builder.RandomFloat( blade.WaitSpeed, blade.WaitSpeed + blade.WaitVariation ) ) ) );
			var caught = machine.AddState( Play( "BladeCatch", blade.CatchSpeed ) );
			machine.AddTransition( idleState, toss, alternate, fade );
			machine.AddTransition( toss, waiting, machine.TimeCondition( toss, new() { Value = release, Comparison = GraphBuilder.StateMachineBuilder.TimeComparison.GreaterThanEqual } ), fade );
			machine.AddTransition( waiting, caught, bladeCaught, fade );
			machine.AddTransition( caught, idleState, machine.Completed( caught ), fade );
		}
		if ( attacks?.ChargeSpeed > 0 )
		{
			var clip = Clip.Load( $"{model}/Shoot1Right.anim" );
			float wait = Base.AnimationNotify.TimeOf( clip, "Notify_WaitToSwing" ) / clip.Duration;
			var windup = machine.AddState( builder.SpeedScale( Play( "Shoot1Right", attacks.ChargeSpeed ), builder.Add( extraSpeed, 1f ) ) );
			var held = machine.AddState( builder.Pose( clip, new GraphBuilder.PoseSettings { FixedTime = wait } ) );
			var strike = machine.AddState( builder.SpeedScale( Play( "Shoot1Right", attacks.AlternateSpeed ), builder.Add( extraSpeed, 1f ) ) );
			var release = new GraphBuilder.TransitionSettings { Duration = 0.05f, TimeOffset = attacks.ReleaseFrame };
			machine.AddTransition( idleState, windup, charge, fade );
			machine.AddTransition( windup, strike, alternate, release );
			machine.AddTransition( windup, held, machine.TimeCondition( windup, new() { Value = wait, Comparison = GraphBuilder.StateMachineBuilder.TimeComparison.GreaterThanEqual } ), new GraphBuilder.TransitionSettings { Duration = 0 } );
			machine.AddTransition( held, strike, alternate, release );
			machine.AddTransition( strike, idleState, machine.Completed( strike ), fade );
		}
		if ( ZoomSpeed > 0 )
		{
			AddAction( machine.AddState( Play( "StartZoom", ZoomSpeed ) ), zoomIn );
			AddAction( machine.AddState( Play( "EndZoom", ZoomSpeed ) ), zoomOut );
		}
		if ( gestures is not null )
		{
			foreach ( var (name, trigger) in gestures )
			{
				var pose = Play( name, Gestures.Speed( name ) );
				if ( Gestures.Variation > 0 ) pose = builder.SpeedScale( pose, gestureSpeed );
				var playing = machine.AddState( pose );
				var first = WeaponTween.Before( builder, machine, Clip.Load( $"{model}/{name}.anim" ), playing, Weapon.FireTweenDuration );
				machine.AddTransition( idleState, first, trigger, fade );
				machine.AddTransition( playing, idleState, machine.Completed( playing ), fade );
			}
		}
		if ( swings is not null )
		{
			foreach ( var (swing, trigger) in swings )
			{
				var pose = Play( swing.Name, swing.Secondary ? attacks.AlternateSpeed : attacks.ShootSpeed, restart: trigger );
				if ( variation > 0 ) pose = builder.SpeedScale( pose, builder.Add( extraSpeed, 1f ) );
				AddAction( machine.AddState( pose ), trigger );
			}
		}
		else if ( attacks is not null )
		{
			if ( dual is not null )
			{
				AddShot( "Shoot1", builder.And( attack, builder.Not( dual ) ) );
				AddShot( "DualFire", builder.And( attack, dual ) );
			}
			else AddShot( "Shoot1", attack );
			if ( attacks.AlternateSpeed > 0 )
				AddClipAction( "Shoot2", Play( "Shoot2", attacks.AlternateSpeed, restart: AlternateTween > 0 ? default : alternate ), alternate, AlternateTween );
			if ( attacks.ReloadSpeed > 0 && Host.HasSequence( model, "Reload" ) )
				AddClipAction( "Reload", Play( "Reload", attacks.ReloadSpeed ), reloading, ReloadTween );
			if ( dualReload is not null )
				AddClipAction( "DualReload", Play( "DualReload", attacks.ReloadSpeed ), dualReload, Weapon.FireTweenDuration );
		}
		return builder.Create( machine.Build(), Path );

		void AddShot( string name, GraphBuilder.Node trigger )
		{
			var shoot = Play( name, attacks.ShootSpeed, restart: FireTween > 0 ? default : trigger );
			if ( attacks.ShootSpeedVariation > 0 ) shoot = builder.SpeedScale( shoot, builder.Add( extraSpeed, 1f ) );
			// On refire, hold the last recoil pose while blending into the next shot.
			if ( FireTween > 0 ) shoot = builder.SpeedScale( shoot, builder.Cached( builder.Switch( trigger, 0f, 1f ), cacheOnInit: false ) );
			AddClipAction( name, shoot, trigger, FireTween );
		}

		void AddClipAction( string clip, GraphBuilder.Node pose, GraphBuilder.Node trigger, float duration )
		{
			var firing = machine.AddState( pose );
			if ( duration <= 0 ) { AddAction( firing, trigger ); return; }
			var blendDuration = clip is "Shoot1" or "DualFire" ? builder.Add( builder.Negate( refireElapsed ), duration ) : default;
			var first = WeaponTween.Before( builder, machine, Clip.Load( $"{model}/{clip}.anim" ), firing, duration, blendDuration );
			var blend = new GraphBuilder.TransitionSettings { Duration = duration, DurationOverride = blendDuration };
			machine.AddTransition( idleState, first, trigger, blend );
			machine.AddTransition( firing, first, trigger, blend );
			machine.AddTransition( firing, idleState, machine.Completed( firing ), new GraphBuilder.TransitionSettings { Duration = 0 } );
		}

		GraphBuilder.Node VaryIdle()
		{
			// The weapon chooses another idle whenever the previous clip finishes.
			int weight = IdleVariations.Sum( v => v.Weight );
			return Cycle( () => builder.ClipVariation( builder.RandomFloat( 0, weight ),
				IdleVariations.Select( v => (Play( v.Clip, v.Speed ), v.Weight) ).ToArray() ) );
		}

		GraphBuilder.Node Cycle( System.Func<GraphBuilder.Node> nextClip )
		{
			var cycle = builder.StateMachine();
			var first = cycle.AddState( nextClip() );
			var next = cycle.AddState( nextClip() );
			var cut = new GraphBuilder.TransitionSettings { Duration = 0 };
			cycle.AddTransition( first, next, cycle.Completed( first ), cut );
			cycle.AddTransition( next, first, cycle.Completed( next ), cut );
			return cycle.Build();
		}

		void AddAction( GraphBuilder.StateMachineBuilder.State action, GraphBuilder.Node trigger, GraphBuilder.TransitionSettings blend = null )
		{
			blend ??= fade;
			machine.AddTransition( idleState, action, trigger, blend );
			machine.AddTransition( action, idleState, builder.StateCompletedCondition( action, blend.Duration, default ), blend );
		}
	}
}
