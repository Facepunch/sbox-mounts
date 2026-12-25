using Sandbox;
using Sandbox.Animation;
using Sandbox.Mounting;
using System.Collections.Generic;
using Gesture = SourceEngine2.CounterStrike2.Weapon.Gesture;

namespace SourceEngine2.CounterStrike2;

// Both graphs consume the same gesture and crouch parameters. The human graph supplies
// locomotion and aim, while the model on hold_R plays the clip's secondary skeleton.
sealed class HoldGraph( WeaponLibrary library, WeaponData data, bool secondary ) : ResourceLoader
{
	// The world graphs use a duration scale for the return stroke, even on the dual knives.
	static float StrikeDuration( Gesture action, float original ) =>
		action is Gesture.LightMiss2 or Gesture.LightHit2 or Gesture.HeavyMissAlt ? 0.6f : original;

	protected override object Load()
	{
		var key = data.WorldKey;
		if ( library.WorldClip( $"idle_{key}" ) is not { } idleFile ) return null;
		var folder = idleFile[..(idleFile.LastIndexOf( '/' ) + 1)];
		var idle = library.WorldTrack( idleFile, secondary );
		var draw = library.WorldTrack( $"{folder}draw_{key}.vnmclip", secondary );
		if ( draw is null || (!secondary && idle is null) ) return null;

		var retarget = secondary ? null : new HoldPose( draw.Skeleton );
		var builder = Graph.Builder.WithSkeleton( retarget?.Human ?? draw.Skeleton );
		var gesture = builder.FloatParameter( "holdtype_pose", 0, (int)Gesture.Plant );
		var duck = builder.FloatParameter( "duck", 0, 1 );
		var speed = data.Clip > 0 ? builder.FloatParameter( "speed_reload" ) : null;
		var shells = data.ReloadByShell && library.WorldTrack( $"{folder}reload_{key}.vnmclip", false ) is { } source
			? new WeaponGraph.ShellReload( builder, source ) : null;
		var machine = builder.StateMachine();
		var states = new List<WeaponGraph.ActionState>();
		GraphBuilder.Node Trigger( Gesture action ) => builder.Compare( gesture, GraphBuilder.FloatComparison.NearEqual, (float)action );
		Clip Track( string path )
		{
			var clip = library.WorldTrack( path + ".vnmclip", secondary );
			return clip?.SkeletonName == draw.SkeletonName ? clip : null;
		}

		// Several knife states use the same full-body animation.
		var strikes = data.Knife && !secondary ? new Dictionary<Clip, Clip>() : null;
		Clip Convert( Clip clip, Gesture action )
		{
			if ( strikes is not null )
			{
				if ( !strikes.TryGetValue( clip, out var pose ) ) strikes[clip] = pose = retarget.Convert( clip );
				return pose;
			}
			if ( retarget is not null ) return retarget.Convert( clip );
			return !Application.IsHeadless && action != Gesture.None ? WithHandlingEvents( clip, action ) : clip;
		}

		GraphBuilder.Node Sample( Clip clip, GraphBuilder.Node trigger, Gesture action )
		{
			clip = Convert( clip, action );
			return trigger is null ? builder.Pose( clip, builder.Constant( 0f ) )
				: builder.Clip( clip, new() { Looping = false, SampleRootMotion = false, ResetTime = trigger } );
		}

		GraphBuilder.Node Pose( Clip clip, string crouch, GraphBuilder.Node trigger, Gesture action )
		{
			var node = Sample( clip, trigger, action );
			if ( crouch is null || Track( crouch ) is not { } low ) return node;
			// A blend space owns its playback clock and ignores repeated clip triggers.
			// Keep the action in charge of time, and follow it with the crouched pose.
			var layer = Sample( low, trigger, action );
			if ( trigger is null ) return builder.Blend( node, layer, duck );

			var pose = builder.Layers( node ).AddLayer( layer, new() { Weight = duck, Synchronized = true, IgnoreEvents = true } );
			if ( clip.Duration == low.Duration || secondary && data.Knife ) return pose;
			return builder.DurationScale( pose, builder.Remap( duck, new( 0, 1 ), new( clip.Duration, low.Duration ) ) );
		}

		// Most rigid guns omit a secondary idle. Their draw ends in the held pose.
		var rest = machine.AddState( idle is null ? builder.Pose( draw, builder.Constant( 1f ) ) : Pose( idle, $"{folder}idle_crouch_{key}", null, Gesture.None ) );
		states.Add( new( rest, Trigger( Gesture.Cancel ), null ) );

		bool Add( Gesture action, string path, string crouch = null, Gesture alternate = Gesture.None )
		{
			var clip = action == Gesture.Draw ? draw : Track( path );
			var stationary = clip is null && secondary && data.Knife && !Application.IsHeadless;
			if ( stationary ) clip = WithHandlingEvents( draw, action, stationary: true );
			if ( clip is null ) return false;
			var trigger = Trigger( action );
			if ( alternate != Gesture.None ) trigger = builder.Or( trigger, Trigger( alternate ) );
			if ( action == Gesture.Reload && shells is not null )
			{
				var low = Track( crouch );
				if ( shells.Add( machine, rest, states, trigger, speed, Convert( clip, action ),
					low is null ? null : Convert( low, action ), duck ) ) return true;
			}
			// Rigid knives only need the held pose and the sound timeline.
			var pose = stationary
				? Sample( clip, trigger, Gesture.None )
				: Pose( clip, crouch, trigger, action );
			var duration = StrikeDuration( action, clip.Duration );
			if ( !secondary && duration != clip.Duration )
				pose = builder.DurationScale( pose, duration );
			if ( action is Gesture.Reload or Gesture.ReloadEmpty or Gesture.Reload2 or Gesture.Reload2Empty )
				pose = builder.SpeedScale( pose, speed );
			states.Add( new( machine.AddState( pose ), trigger, action == Gesture.PullPin ? null : rest ) );
			return true;
		}

		Add( Gesture.Draw, null, $"{folder}draw_crouch_{key}" );
		if ( data.Knife )
		{
			var swings = data.ViewClips( library ).Swings;
			foreach ( var (action, strike) in WeaponClips.Strikes )
			{
				if ( !swings.TryGetValue( strike.World, out var path ) ) continue;
				Add( action, path, swings.GetValueOrDefault( strike.World + "_crouch" ) );
			}
		}
		else if ( data.Grenade )
		{
			const string common = "animation/anims/world/grenade/_default_grenade/";
			Add( Gesture.PullPin, $"{folder}pullpin_{key}", $"{folder}pullpin_crouch_{key}" );
			Add( Gesture.Throw, common + "throw_overhand_grenade", common + "crouch_throw_far_grenade" );
			Add( Gesture.Toss, common + "throw_underhand_grenade", common + "crouch_throw_near_grenade" );
		}
		else if ( key == "c4" ) Add( Gesture.Plant, folder + "planting", folder + "planting_crouch" );
		else
		{
			Add( Gesture.Shoot, folder + data.WorldShot, $"{folder}shoot_crouch_{key}" );
			if ( key == "elite" )
			{
				Add( Gesture.ShootLeft, folder + "shoot_left1_elite" );
				Add( Gesture.ShootLeftLast, folder + "shoot_leftlast_elite" );
				Add( Gesture.ShootRightLast, folder + "shoot_rightlast_elite" );
			}
			if ( key == "revolver" ) Add( Gesture.ShootAlt, folder + "shoot_alt_revolver" );
			var empty = Add( Gesture.ReloadEmpty, $"{folder}reload_empty_{key}", $"{folder}reload_empty_crouch_{key}" );
			Add( Gesture.Reload, $"{folder}reload_{key}", $"{folder}reload_crouch_{key}", empty ? Gesture.None : Gesture.ReloadEmpty );
			if ( data.ViewClips( library ).ContainsKey( "reload2" ) )
			{
				Add( Gesture.Draw2, $"{folder}draw2_{key}", $"{folder}draw2_crouch_{key}" );
				Add( Gesture.Reload2, $"{folder}reload2_{key}", $"{folder}reload2_crouch_{key}" );
				Add( Gesture.Reload2Empty, $"{folder}reload2_empty_{key}", $"{folder}reload2_empty_crouch_{key}" );
			}
			Add( Gesture.Attach, $"{folder}silencer_attach_{key}" );
			Add( Gesture.Detach, $"{folder}silencer_detach_{key}" );
		}

		WeaponGraph.Connect( machine, states, shells, data.Knife );
		GraphBuilder.Node result = machine;
		if ( !secondary )
			result = builder.TwoBoneIK( result, "hand_L", builder.BoneTarget( "hand_L_to_R_ikrule" ), new() { WorldSpace = false, BlendTime = 0 } );
		return builder.Create( result, Path );
	}

	// Handling sounds and magazine drops are authored on the first-person timeline.
	// Transfer them to the world action for players without a viewmodel.
	Clip WithHandlingEvents( Clip clip, Gesture action, bool stationary = false )
	{
		var name = action switch
		{
			Gesture.Draw => "draw", Gesture.Draw2 => "draw2",
			Gesture.Reload => "reload", Gesture.ReloadEmpty => "reload_empty",
			Gesture.Reload2 => "reload2", Gesture.Reload2Empty => "reload2_empty",
			Gesture.Attach => "silencer_attach", Gesture.Detach => "silencer_detach",
			Gesture.Shoot when data.Name == "healthshot" => "inject",
			Gesture.Shoot => "shoot1", Gesture.ShootAlt => "shoot_alt1",
			Gesture.PullPin => "pullpin", Gesture.Throw => "throw_overhand", Gesture.Toss => "throw_underhand",
			Gesture.Plant => "plant",
			_ => WeaponClips.Strikes.GetValueOrDefault( action ).Name
		};
		if ( name is null || !data.ViewClips( library ).TryGetValue( name, out var path )
			|| Clip.Load( path ) is not { Duration: > 0 } view ) return stationary ? null : clip;

		// The world clip only has one insert. Skip extra viewmodel inserts and align the outro.
		var shells = action == Gesture.Reload && data.ReloadByShell;
		var loop = shells ? WeaponGraph.Marker( view, "WPN_RELOAD_LOOP" ) : default;
		var outro = shells ? WeaponGraph.Marker( view, "WPN_RELOAD_OUTRO" ).StartTime : 0;
		var strike = data.Knife && action != Gesture.Draw;
		var rate = stationary ? 1 / view.Duration : (clip.FrameCount - 1) / StrikeDuration( action, clip.Duration );
		var frames = stationary ? 2 : clip.FrameCount;
		// The world hand can return to rest before the final blade withdrawal sound.
		if ( strike && !stationary ) frames = System.Math.Max( frames, (int)System.Math.Ceiling( view.Duration * rate ) + 1 );
		ClipBuilder builder = null;
		foreach ( var cue in view.GetEvents<Base.ClipEvent>() )
		{
			if ( cue.Data.Name != "CNmSoundEvent" && !WeaponModel.IsMagazineDrop( cue.Data ) ) continue;
			builder ??= new ClipBuilder { Skeleton = clip.Skeleton, FrameRate = rate };
			var time = strike ? cue.StartTime * rate / (frames - 1) : cue.StartTime / view.Duration;
			if ( shells )
			{
				if ( cue.StartTime >= loop.StartTime + loop.Duration && cue.StartTime < outro ) continue;
				time = cue.StartTime < outro ? cue.StartTime / clip.Duration : 1 - (view.Duration - cue.StartTime) / clip.Duration;
			}
			builder.AddEvent( time.Clamp( 0, 1 ), cue.Data );
		}
		if ( builder is null ) return stationary ? null : clip;

		var frame = new Transform[clip.Skeleton.BoneCount];
		for ( int i = 0; i < frames; i++ )
		{
			var time = stationary ? 1f : System.Math.Min( (float)i / (clip.FrameCount - 1), 1f );
			foreach ( var bone in clip.Skeleton.Bones ) frame[bone.Index] = clip.GetLocalTransform( time, bone.Index );
			builder.AddFrame( frame );
		}
		return builder.Create();
	}
}
