using Sandbox.Animation;
using Sandbox.Mounting;
using System.Collections.Generic;

namespace UnrealEngine2.Postal2.Npcs;

internal sealed class LocomotionGraph( string model, float walkSpeed, float trotSpeed, float trotRate, float runSpeed, string idleName,
	string walkName, string alternateWalk, string turnName, string runName, float walkRate, float runRate, float scaredRunRate, string[] scaredRuns, string coreAnimation, bool humanHits, string[] animalHits, float pounceRate, bool armed, bool trained, string extraAnimation, string[] linkedAnimations, string[] gestures, bool canRest, bool canTalk ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var path = $"mount://{Host.Ident}/{model}";
		var idle = LoadClip( idleName );
		if ( idle is null ) return null;
		var builder = new GraphBuilder().WithSkeleton( idle.Skeleton );
		var speed = walkName is null ? default : builder.FloatParameter( "move_groundspeed", 0, runSpeed );
		var alternate = alternateWalk is null ? null : FindClip( alternateWalk );
		var walkStyle = alternate is null ? default : builder.FloatParameter( "walk_style", 0, 1 );
		var pivotClip = turnName ?? (idleName == "s_base1" ? "s_turn1" : null);
		var turn = walkName is not null && pivotClip is not null ? FindClip( pivotClip ) : null;
		var turning = turn is null ? default : builder.FloatParameter( "move_rotationspeed", 0, 120 );
		var scaredRun = scaredRuns is { Length: > 0 } ? FindClip( scaredRuns[0] ) : null;
		var fear = scaredRun is null ? default : builder.FloatParameter( "scared_run", 0, 1 );
		var fireRun = scaredRuns is { Length: > 1 } ? FindClip( "s_run1a" ) : null;
		var fearStyle = scaredRun is not null && scaredRuns.Length > 1 ? builder.FloatParameter( "scared_style", fireRun is null ? 0 : -1, scaredRuns.Length - 1 ) : default;
		var names = animalHits ?? new[] { "s_shotSPINE", "s_shotstomach", "s_shotRTfrontshoulder", "s_shotRTbackshoulder" };
		bool hasHits = (animalHits is null ? humanHits : animalHits.Length > 0) && System.Array.TrueForAll( names, name => Host.HasSequence( path, name ) || Host.HasSequence( path, name, coreAnimation ) );
		var direction = hasHits ? builder.FloatParameter( "hit_direction", 0, 3 ) : default;
		var weight = hasHits ? builder.FloatParameter( "hit_weight", 0, 1 ) : default;
		bool dogBite = pounceRate > 0;
		var biteTrigger = dogBite ? builder.BoolParameter( "bite" ) : default;
		var style = armed ? builder.FloatParameter( "gun_style", 0, 1 ) : default;
		var gunWeight = armed ? builder.FloatParameter( "gun_weight", 0, 1 ) : default;
		var draw = armed ? builder.BoolParameter( "gun_draw" ) : default;
		var fire = armed ? builder.BoolParameter( "gun_fire" ) : default;
		var reload = armed ? builder.BoolParameter( "gun_reload" ) : default;
		var jumpTrigger = dogBite ? builder.BoolParameter( "pounce" ) : default;
		var barkTrigger = dogBite ? builder.BoolParameter( "bark" ) : default;
		var pickupTrigger = dogBite ? builder.BoolParameter( "fetch_pickup" ) : default;
		var gestureTriggers = System.Array.ConvertAll( gestures, name => (name, trigger: builder.BoolParameter( name )) );
		var talk = canTalk ? builder.BoolParameter( "talk" ) : default;
		var gestureEnd = gestures.Length > 0 ? builder.BoolParameter( "gesture_end" ) : default;
		var talkEnd = canTalk || System.Array.Exists( gestures, IsReply ) ? builder.BoolParameter( "talk_end" ) : default;
		var talkStyle = canTalk ? builder.FloatParameter( "talk_style", 0, 2 ) : default;
		var talkRate = canTalk ? builder.FloatParameter( "talk_rate", 0.5f, 2 ) : default;
		var sitting = canRest ? builder.BoolParameter( "sitting" ) : default;
		var resting = canRest || dogBite ? builder.BoolParameter( "resting" ) : default;
		var crouch = walkName is null ? null : FindClip( "c_base_pose" );
		var crouching = crouch is null ? default : builder.BoolParameter( "crouching" );
		var rest = builder.Clip( idle, new() { SampleRootMotion = false } );
		if ( walkName is null ) return builder.Create( rest, Path );
		var walk = FindClip( walkName ) ?? (idleName == "s_base1" ? FindClip( "s_walk1" ) : null);
		var run = LoadClip( runName );
		if ( walk is null || run is null ) return null;
		var groundSpeed = builder.Spring( speed, new() { Hertz = 4, DampingRatio = 1 } );
		var motion = builder.BlendSpace( groundSpeed, looping: true );
		var onFire = fireRun is null ? default : builder.Clip( fireRun, new() { SampleRootMotion = false, Speed = runRate } );
		if ( turn is not null )
		{
			var pivot = builder.BlendSpace( builder.Spring( turning, new() { Hertz = 4, DampingRatio = 1 } ), looping: true );
			pivot.Add( 0, rest );
			var stepping = builder.Clip( turn, new() { SampleRootMotion = false } );
			if ( fireRun is not null && scaredRun is not null )
				stepping = builder.BlendSpace( fearStyle, looping: true ).Add( -1, onFire ).Add( 0, stepping );
			pivot.Add( 120, stepping );
			rest = pivot;
		}
		if ( crouch is not null )
		{
			var posture = builder.StateMachine();
			var standing = posture.AddState( rest );
			var lowered = posture.AddState( builder.Clip( crouch, new() { Looping = true, SampleRootMotion = false } ) );
			var blend = new GraphBuilder.TransitionSettings { Duration = 0.25f };
			posture.AddTransition( standing, lowered, crouching, blend );
			posture.AddTransition( lowered, standing, builder.Not( crouching ), blend );
			rest = posture.Build();
		}
		motion.Add( 0, rest );
		var walkSettings = new GraphBuilder.ClipSettings { SampleRootMotion = false, Speed = walkRate };
		var walking = builder.Clip( walk, walkSettings );
		if ( alternate is not null )
			walking = builder.Blend( walking, builder.Clip( alternate, walkSettings ), walkStyle );
		motion.Add( walkSpeed, walking );
		if ( trotRate > 0 && trotSpeed > walkSpeed && trotSpeed < runSpeed )
			motion.Add( trotSpeed, builder.Clip( walk, new() { SampleRootMotion = false, Speed = trotRate } ) );
		var running = builder.Clip( run, new() { SampleRootMotion = false, Speed = runRate } );
		if ( scaredRun is not null )
		{
			GraphBuilder.Node ScaredClip( Clip clip ) => builder.Clip( clip, new() { SampleRootMotion = false, Speed = scaredRunRate } );
			var frightened = ScaredClip( scaredRun );
			if ( scaredRuns.Length > 1 )
			{
				var styles = builder.BlendSpace( fearStyle, looping: true );
				if ( fireRun is not null ) styles.Add( -1, onFire );
				styles.Add( 0, frightened );
				for ( int i = 1; i < scaredRuns.Length; i++ )
					styles.Add( i, ScaredClip( FindClip( scaredRuns[i] ) ?? scaredRun ) );
				frightened = styles;
			}
			running = builder.Blend( running, frightened, builder.Spring( fear, new() { Hertz = 4, DampingRatio = 1 } ) );
		}
		motion.Add( runSpeed, running );
		GraphBuilder.Node movement = motion;
		if ( armed )
		{
			GraphBuilder.Node WeaponPose( Clip pistol, Clip longGun, Clip fallback, bool loop, float rate = 1 )
			{
				var settings = new GraphBuilder.ClipSettings { Looping = loop, Speed = rate, SampleRootMotion = false };
				return builder.BlendSpace( style, looping: loop )
					.Add( 0, builder.Clip( pistol ?? fallback, settings ) )
					.Add( 1, builder.Clip( longGun ?? fallback, settings ) );
			}
			var gait = builder.BlendSpace( groundSpeed, looping: true );
			gait.Add( 0, WeaponPose( FindClip( "ss_base_singleframe" ), FindClip( trained ? "sd1_base" : "sd2_base" ), idle, true ) );
			gait.Add( walkSpeed, WeaponPose( FindClip( "ss_walk" ), FindClip( trained ? "sd1_walk" : "sd2_walk" ), walk, true ) );
			gait.Add( runSpeed, WeaponPose( FindClip( trained ? "ss_run" : "s_run2" ), FindClip( trained ? "sd1_run" : "sd2_run" ), run, true ) );
			var upper = builder.StateMachine();
			var ready = upper.AddOffState();
			var actions = new List<(GraphBuilder.StateMachineBuilder.State State, GraphBuilder.Node Trigger, float Blend, float Fade)>();
			void Gesture( GraphBuilder.Node trigger, string pistol, string longGun, float rate, float blend, float fade )
			{
				var single = FindClip( pistol );
				var both = FindClip( longGun );
				if ( single is null && both is null ) return;
				var action = upper.AddState( WeaponPose( single, both, idle, false, rate ) );
				actions.Add( (action, trigger, blend, fade) );
			}
			Gesture( draw, "s_load_sh", "s_load_dh", 2f, 0f, 0.1f );
			Gesture( fire, "ss_recoil_singleframe1", trained ? "sd1_recoil_singleframe3" : "sd2_recoil_singleframe1", 1f, 0.05f, 0.05f );
			Gesture( reload, "ReloadSingle", "ReloadDouble", 0.8f, 0f, 0f );
			foreach ( var action in actions )
			{
				var transition = upper.CreateTransition( action.State, new() { Duration = action.Blend } );
				var route = new GraphBuilder.StateMachineBuilder.TransitionRouteSettings { Condition = action.Trigger, CanBeForced = true };
				upper.AddTransition( ready, action.State, transition, route );
				foreach ( var other in actions )
					if ( other.State != action.State ) upper.AddTransition( other.State, action.State, transition, route );
			}
			foreach ( var action in actions )
				upper.AddTransition( action.State, ready, upper.Completed( action.State ), new GraphBuilder.TransitionSettings { Duration = action.Fade } );
			var holdWeight = builder.Spring( gunWeight, new() { Hertz = 5, DampingRatio = 1 } );
			var weaponMotion = builder.Layers( gait ).AddLayer( upper, new() { BoneMask = builder.BoneMask( "MALE01 spine1" ) } );
			movement = builder.Blend( motion, weaponMotion, holdWeight );
		}
		if ( gestures.Length > 0 || canTalk )
		{
			var states = builder.StateMachine();
			var normal = states.AddState( movement );
			foreach ( var (gesture, trigger) in gestureTriggers )
			{
				bool kick = gesture == "body_kick";
				var gestureClip = kick ? FindBodyKick( Host, path, coreAnimation, extraAnimation, linkedAnimations ) : FindClip( gesture );
				if ( gestureClip is null ) continue;
				var gesturePose = states.AddState( builder.Clip( gestureClip, new() { SampleRootMotion = false, Looping = false, Speed = kick ? BodyKickSpeed : 1 } ) );
				states.AddTransition( normal, gesturePose, trigger, new GraphBuilder.TransitionSettings { Duration = kick ? 0.15f : gesture == "s_flames" ? 0.3f : 0.2f } );
				var end = IsReply( gesture ) ? builder.Or( gestureEnd, talkEnd ) : gestureEnd;
				states.AddTransition( gesturePose, normal, end, new GraphBuilder.TransitionSettings { Duration = 0.1f } );
				states.AddTransition( gesturePose, normal, states.Completed( gesturePose ), new GraphBuilder.TransitionSettings { Duration = 0.1f } );
			}
			if ( canTalk && FindClip( "s_gesture1" ) is { } first && FindClip( "s_gesture2" ) is { } second && FindClip( "s_gesture3" ) is { } third )
			{
				var blend = new GraphBuilder.TransitionSettings { Duration = 0.1f };
				var speaking = new List<(GraphBuilder.StateMachineBuilder.State State, GraphBuilder.Node Trigger)>();
				foreach ( var clip in new[] { first, second, third } )
				{
					var selected = builder.And( talk, builder.Compare( talkStyle, GraphBuilder.FloatComparison.NearEqual, speaking.Count, 0.01f ) );
					var gestureClip = builder.Clip( clip, new() { SampleRootMotion = false, Looping = false, ResetTime = selected } );
					speaking.Add( (states.AddState( builder.SpeedScale( gestureClip, talkRate ) ), selected) );
				}
				foreach ( var (state, selected) in speaking )
				{
					var enter = states.CreateTransition( state, blend );
					var route = new GraphBuilder.StateMachineBuilder.TransitionRouteSettings { Condition = selected, CanBeForced = true };
					states.AddTransition( normal, state, enter, route );
					foreach ( var (other, _) in speaking )
						if ( other != state ) states.AddTransition( other, state, enter, route );
					states.AddTransition( state, normal, talkEnd, blend );
					states.AddTransition( state, normal, states.Completed( state ), blend );
				}
			}
			void RestPose( string prefix, GraphBuilder.Node active )
			{
				if ( FindClip( $"{prefix}_in" ) is not { } down || FindClip( $"{prefix}_on" ) is not { } lying || FindClip( $"{prefix}_out" ) is not { } up ) return;
				var enter = states.AddState( builder.Clip( down, new() { Looping = false, SampleRootMotion = false } ) );
				var loop = states.AddState( builder.Clip( lying, new() { Looping = true, SampleRootMotion = false } ) );
				var exit = states.AddState( builder.Clip( up, new() { Looping = false, SampleRootMotion = false } ) );
				var blend = new GraphBuilder.TransitionSettings { Duration = 0.2f };
				var stand = builder.Not( active );
				states.AddTransition( normal, enter, active, blend );
				states.AddTransition( enter, exit, stand, blend );
				states.AddTransition( enter, loop, states.Completed( enter ), blend );
				states.AddTransition( loop, exit, stand, blend );
				states.AddTransition( exit, normal, states.Completed( exit ), blend );
			}
			if ( canRest || dogBite ) RestPose( "lay", resting );
			if ( canRest ) RestPose( "sit", sitting );
			movement = states.Build();
		}
		if ( !hasHits ) return builder.Create( movement, Path );

		GraphBuilder.Node Sample( string name ) => builder.TimeControlledClip( LoadClip( name ), builder.Constant( 0f ), new() { SampleRootMotion = false } );
		GraphBuilder.Node reaction = Sample( names[0] );
		if ( names.Length > 1 )
		{
			var hits = builder.BlendSpace( direction, looping: false ).Add( 0, reaction );
			for ( int i = 1; i < names.Length; i++ ) hits.Add( i, Sample( names[i] ) );
			reaction = hits;
		}
		var pose = builder.Layers( movement ).AddLayer( reaction, new() { BoneMask = humanHits ? builder.BoneMask( "MALE01 spine2" ) : default,
			Weight = weight, IgnoreEvents = true } );
		if ( !dogBite ) return builder.Create( pose, Path );
		var machine = builder.StateMachine();
		var moving = machine.AddState( pose );
		void DogAction( string clip, float rate, GraphBuilder.Node trigger, float blend )
		{
			var action = machine.AddState( builder.Clip( LoadClip( clip ), new() { Speed = rate, SampleRootMotion = false, Looping = false } ) );
			machine.AddTransition( moving, action, trigger, new GraphBuilder.TransitionSettings { Duration = blend } );
			machine.AddTransition( action, moving, machine.Completed( action ), new GraphBuilder.TransitionSettings { Duration = 0.1f } );
		}
		DogAction( "pounce", 1, pickupTrigger, 0.2f );
		DogAction( "pounce", pounceRate, jumpTrigger, 0.2f );
		DogAction( "bark", 1, barkTrigger, 0.3f );
		DogAction( "attack", 1.5f, biteTrigger, 0.2f );
		return builder.Create( machine.Build(), Path );

		Clip FindClip( string name ) => FindClipPath( Host, path, name, coreAnimation, extraAnimation, linkedAnimations ) is { } clipPath ? Clip.Load( clipPath ) : null;

		Clip LoadClip( string name )
		{
			var set = coreAnimation is null || Host.HasSequence( path, name ) ? "" : $"{coreAnimation}/";
			return Clip.Load( $"{path}/{set}{name}.anim" );
		}
	}

	static bool IsReply( string gesture ) => gesture is "s_angry" or "s_midfinger";

	internal const float BodyKickSpeed = 1.5f;
	internal static Clip FindBodyKick( GameMount mount, string model, string core, string extra, string[] linked )
	{
		var path = FindClipPath( mount, model, "pl_s_rodney", core, extra, linked ) ?? FindClipPath( mount, model, "s_rodney", core, extra, linked );
		return path is null ? null : Clip.Load( path );
	}

	internal static string FindClipPath( GameMount mount, string model, string name, string core, string extra, string[] linked )
	{
		if ( mount.HasSequence( model, name ) ) return $"{model}/{name}.anim";
		if ( core is not null && mount.HasSequence( model, name, core ) ) return $"{model}/{core}/{name}.anim";
		if ( extra is not null && mount.HasSequence( model, name, extra ) ) return $"{model}/{extra}/{name}.anim";
		if ( linked is not null )
			foreach ( var set in linked )
				if ( set is not null && mount.HasSequence( model, name, set ) ) return $"{model}/{set}/{name}.anim";
		return null;
	}
}
