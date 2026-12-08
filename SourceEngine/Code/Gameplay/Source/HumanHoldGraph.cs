using Sandbox.Animation;

namespace Source1;

internal static class HumanHoldGraph
{
	// The human graph uses attack variants 0 and 1 for its two fists.
	internal const float AlternateAttackVariant = 2f;
	internal static float ComboAttackVariant( int index ) => index == 0 ? 0 : AlternateAttackVariant + index;

	internal readonly record struct TimedAction( int Pose, float Duration, string Standing, string Crouching, System.Action<ClipBuilder, Clip, string> AddEvents = null );

	internal readonly record struct MovingHold( string Walk, float WalkSpeed, string Run, float RunSpeed, string CrouchWalk, float CrouchSpeed );

	internal static Graph Build( Model donor, string idleName, string crouch, string shot, string load, bool aimed,
		string weaponBone = null, string crouchShot = null, string crouchLoad = null, SourceAnimations source = null, string lowerIdle = null, string lowerCrouch = null, bool invertAim = false, bool parentPitch = false, TimedAction[] actions = null, (string Standing, string Crouching)? alternateHold = null, (string Idle, string Moving)? alternateAttack = null, bool leftHandWeapon = false, System.Action<ClipBuilder, string> gestureEvents = null, string heldGesture = null, string deploy = null, (string Idle, string Moving)[] swings = null, (string Idle, string Moving)? readyGesture = null, string movingShot = null, MovingHold? alternateMovement = null, Model holdModel = null )
	{
		var human = Skeleton.Load( "models/citizen_human/animgraphs/human.skel" );
		var sequences = ModelSequences.Of( donor );
		var clips = donor.AnimationClips();
		if ( !clips.TryGetValue( idleName, out var idle ) ) return null;

		var retarget = new HumanHoldRetarget( clips.Skeleton, human, weaponBone, leftHandWeapon );
		var builder = Graph.Builder.WithSkeleton( human );
		var attack = builder.BoolParameter( "b_attack" );
		var reload = builder.BoolParameter( "b_reload" );
		var duck = builder.FloatParameter( "duck", 0, 1 );
		var yaw = builder.FloatParameter( "aim_body_yaw", -180, 180 );
		var holdPose = actions is { Length: > 0 } || alternateHold.HasValue || heldGesture is not null ? builder.FloatParameter( "holdtype_pose", -1, 16 ) : default;
		var attackVariant = alternateAttack is not null || swings is not null ? builder.FloatParameter( "holdtype_attack", 0, System.Math.Max( 8, (swings?.Length ?? 0) + AlternateAttackVariant ) ) : default;
		var variation = swings is null ? default : builder.FloatParameter( "variation_seed", 0, 100000 );
		var usesMovement = alternateMovement.HasValue || movingShot is not null || readyGesture?.Moving is not null || swings?.Any( swing => swing.Moving is not null ) == true || alternateAttack?.Moving is not null;
		var moveX = usesMovement ? builder.FloatParameter( "move_x", -1000, 1000 ) : default;
		var moveY = usesMovement ? builder.FloatParameter( "move_y", -1000, 1000 ) : default;
		var grounded = usesMovement ? builder.BoolParameter( "b_grounded" ) : default;
		var pitch = parentPitch ? builder.Constant( 0f ) : builder.FloatParameter( "aim_body_pitch", -90, 90 );
		var speed = usesMovement ? builder.VectorInfo( builder.VectorCreate( moveX, moveY ), GraphBuilder.VectorComponent.Length ) : default;
		var gridPitch = invertAim ? builder.Negate( pitch ) : pitch;
		var gridYaw = invertAim ? builder.Negate( yaw ) : yaw;
		var machine = builder.StateMachine();
		Clip Compose( string stance, string action = null, Dictionary<string, float> angles = null )
		{
			if ( source is null ) return clips[action ?? stance];
			var lower = stance == crouch ? lowerCrouch : lowerIdle;
			string[] stack = lower is null ? [stance] : [lower, stance];
			if ( action is not null ) stack = [.. stack, action];
			var clip = source.Clips[action ?? stance];
			var baked = source.BakeStack( stack, angles ?? [], angles is null ? clip.FrameCount : 1 );
			return ClipLoader.BuildClip( clips.Skeleton, source, baked, clip.FrameRate, false );
		}
		idle = Compose( idleName );
		var neutral = retarget.BakePose( idle );
		var holdClips = holdModel?.AnimationClips();
		var holdRetarget = holdClips is null ? null : new HumanHoldRetarget( holdClips.Skeleton, human, weaponBone, leftHandWeapon );

		GraphBuilder.Node Hold( string name )
		{
			var raw = source is not null ? (name == idleName ? idle : Compose( name )) :
				clips.TryGetValue( SourceAnimations.UnlayeredClip( name ), out var unlayered ) ? unlayered : clips[name];
			var held = raw == idle ? neutral : retarget.BakePose( raw );
			if ( holdClips is not null && holdClips.TryGetValue( name, out var replacement ) )
				held = holdRetarget.BakePose( replacement );
			var layers = builder.Layers( builder.Clip( held, new() { Looping = true, SampleRootMotion = false } ) );
			foreach ( var companion in sequences.Get( name ).AdditiveLayers )
			{
				var grid = sequences.Get( companion );
				if ( grid is not { Delta: true, BlendGrid.Length: > 0 } || grid.BlendAxes.Any( axis => axis.Parameter is not ("aim_pitch" or "aim_yaw" or "body_pitch" or "body_yaw") ) )
					continue;
				GraphBuilder.Node Sample( string cell )
				{
					var sample = clips[cell];
					if ( source is not null )
					{
						var index = System.Array.IndexOf( grid.BlendGrid, cell );
						var angles = new Dictionary<string, float>();
						foreach ( var axis in grid.BlendAxes )
						{
							angles[axis.Parameter] = axis.Positions[index % axis.Positions.Length];
							index /= axis.Positions.Length;
						}
						sample = Compose( name, angles: angles );
					}
					return builder.Pose( retarget.BakePose( sample, raw, held ), new GraphBuilder.PoseSettings() );
				}
				var aim = SourceBlendGrid.Build( builder, grid, axis => axis.Parameter is "aim_pitch" or "body_pitch" ? gridPitch : gridYaw,
					Sample );
				layers.AddLayer( aim, new() { BlendMode = GraphBuilder.LayerBlendMode.Additive } );
			}
			if ( heldGesture is not null && clips.ContainsKey( heldGesture ) )
			{
				var gesture = retarget.BakePose( Compose( name, heldGesture ), raw, held );
				layers.AddLayer( builder.Clip( gesture, new() { Looping = true, SampleRootMotion = false } ),
					new() { BlendMode = GraphBuilder.LayerBlendMode.Additive, Weight = holdPose } );
			}
			return layers;
		}

		var fade = new GraphBuilder.TransitionSettings { Duration = 0.08f, CanBeForced = true };
		var primed = readyGesture.HasValue && alternateHold.HasValue ? builder.Compare( holdPose, GraphBuilder.FloatComparison.GreaterThan, 0.5f ) : default;
		var standing = Hold( idleName );
		var pose = clips.ContainsKey( crouch ) ? builder.Blend( standing, Hold( crouch ), duck ) : standing;
		if ( alternateHold is { Standing: { } alternateStanding, Crouching: { } alternateCrouching } && clips.ContainsKey( alternateStanding ) && clips.ContainsKey( alternateCrouching ) )
		{
			var upright = Hold( alternateStanding );
			var low = Hold( alternateCrouching );
			if ( alternateMovement is { } gait )
			{
				if ( clips.ContainsKey( gait.Walk ) )
				{
					var movingHold = builder.BlendSpace( speed ).Add( 0, upright ).Add( gait.WalkSpeed, Hold( gait.Walk ) );
					if ( clips.ContainsKey( gait.Run ) ) movingHold.Add( gait.RunSpeed, Hold( gait.Run ) );
					upright = movingHold;
				}
				if ( clips.ContainsKey( gait.CrouchWalk ) )
					low = builder.BlendSpace( speed ).Add( 0, low ).Add( gait.CrouchSpeed, Hold( gait.CrouchWalk ) );
			}
			var weight = readyGesture.HasValue ? builder.FloatSelector( [(primed, 1f)], easeTime: fade.Duration ) : holdPose;
			pose = builder.Blend( pose, builder.Blend( upright, low, duck ), weight );
		}
		if ( aimed )
		{
			// Express the standing weapon's forward direction in the animated hold frame.
			var rotation = Rotation.Identity;
			for ( int bone = human.Bones.First( b => b.Name == "hold_R" ).Index; bone >= 0; bone = human.Bones[bone].ParentIndex )
				rotation = neutral.GetLocalTransform( 0, bone ).Rotation * rotation;
			pose = builder.LookAt( pose, pitch, yaw, new()
			{
				ReferenceBone = "hold_R", ReferenceRotation = rotation.Inverse, PitchLimit = 90, YawLimit = 180,
				Bones = [new( "spine_2", 1 ), new( "spine_1", 0.6f ), new( "spine_0", 0.3f )]
			} );
		}
		var off = machine.AddOffState();

		GraphBuilder.StateMachineBuilder.State Gesture( string sequence, string crouched, GraphBuilder.Node trigger )
		{
			if ( !clips.ContainsKey( sequence ) ) return off;
			GraphBuilder.Node Play( string name, Clip action, Clip rest, Clip reference ) =>
				builder.Clip( retarget.BakePose( action, rest, reference, b => gestureEvents?.Invoke( b, name ) ), new() { ResetTime = trigger, SampleRootMotion = false } );
			GraphBuilder.Node Standing( string name ) => Play( name, source is null ? clips[name] : Compose( idleName, name ), idle, neutral );
			var node = Standing( sequence );
			if ( swings?.Any( swing => swing.Idle == sequence || swing.Moving == sequence ) == true )
			{
				var selected = sequences.Get( sequence );
				var variants = sequences.WithActivity( selected.Activity ).Where( s => s.Delta == selected.Delta && s.ActivityWeight > 0 &&
					s.ActivityModifiers.SequenceEqual( selected.ActivityModifiers ) && clips.ContainsKey( s.Name ) ).ToArray();
				if ( variants.Length > 1 )
					node = builder.ClipVariation( variation, variants.Select( s => (s.Name == sequence ? node : Standing( s.Name ),
						System.Math.Min( s.ActivityWeight, byte.MaxValue )) ).ToArray() );
			}
			if ( crouched != sequence && clips.TryGetValue( crouched, out var gesture ) && clips.TryGetValue( crouch, out var rest ) )
			{
				rest = Compose( crouch );
				node = builder.Blend( node, Play( crouched, source is null ? gesture : Compose( crouch, crouched ), rest, retarget.BakePose( rest ) ), duck );
			}
			var state = machine.AddState( node );
			machine.AddTransition( off, state, trigger, fade );
			machine.AddTransition( state, off, machine.Completed( state, fade.Duration ), fade );
			return state;
		}

		var secondary = alternateAttack is null ? default : builder.Compare( attackVariant, GraphBuilder.FloatComparison.NearEqual, AlternateAttackVariant, 0.01f );
		var primary = alternateAttack is null ? attack : builder.And( attack, builder.Not( secondary ) );
		var gestures = new List<(GraphBuilder.StateMachineBuilder.State State, GraphBuilder.Node Trigger)>();
		var moving = usesMovement ? builder.Or( builder.Not( grounded ), builder.Compare( duck, GraphBuilder.FloatComparison.GreaterThan, 0.5f ),
			builder.Compare( speed, GraphBuilder.FloatComparison.GreaterThan, 0.5f ) ) : default;

		void AddAttack( string idleClip, string crouchClip, string movingClip, GraphBuilder.Node trigger )
		{
			if ( movingClip is not null )
			{
				var inMotion = builder.And( trigger, moving );
				gestures.Add( (Gesture( movingClip, null, inMotion ), inMotion) );
				trigger = builder.And( trigger, builder.Not( moving ) );
			}
			gestures.Add( (Gesture( idleClip, crouchClip, trigger ), trigger) );
		}

		if ( swings is null )
			AddAttack( shot, crouchShot, movingShot, primary );
		else
		{
			foreach ( var group in swings.Index().GroupBy( item => item.Item ) )
			{
				var matches = group.Select( item => builder.Compare( attackVariant, GraphBuilder.FloatComparison.NearEqual,
					ComboAttackVariant( item.Index ), 0.01f ) ).ToArray();
				AddAttack( group.Key.Idle, null, group.Key.Moving, builder.And( primary, matches.Length == 1 ? matches[0] : builder.Or( matches ) ) );
			}
		}
		gestures.Add( (Gesture( load, crouchLoad, reload ), reload) );
		if ( alternateAttack is { } variant )
			AddAttack( variant.Idle, null, variant.Moving, builder.And( attack, secondary ) );
		foreach ( var from in gestures )
			foreach ( var to in gestures )
				if ( from.State != off && to.State != off && from.State != to.State )
					machine.AddTransition( from.State, to.State, to.Trigger, fade );
		// Blend gestures within the hold so their transitions leave the player's locomotion mask intact.
		var layers = builder.Layers( pose ).AddLayer( machine, new() { BlendMode = GraphBuilder.LayerBlendMode.Additive } );
		if ( readyGesture is { } prime && alternateHold is { } ready && clips.ContainsKey( prime.Idle ) && clips.ContainsKey( ready.Standing ) && clips.ContainsKey( ready.Crouching ) )
		{
			GraphBuilder.Node PrimeClip( string stance, string name )
			{
				var rest = Compose( stance );
				var gesture = retarget.BakePose( Compose( stance, name ), rest, retarget.BakePose( rest ) );
				return builder.Clip( gesture, new() { SampleRootMotion = false } );
			}
			var clip = PrimeClip( ready.Standing, prime.Idle );
			if ( clips.ContainsKey( prime.Moving ) )
			{
				var crouched = builder.Compare( duck, GraphBuilder.FloatComparison.GreaterThan, 0.5f );
				var choices = new List<(GraphBuilder.Node, GraphBuilder.Node)>();
				if ( alternateMovement is { } gait )
				{
					var travelling = builder.Compare( speed, GraphBuilder.FloatComparison.GreaterThan, 0.5f );
					if ( clips.ContainsKey( gait.CrouchWalk ) )
						choices.Add( (PrimeClip( gait.CrouchWalk, prime.Moving ), builder.And( crouched, travelling )) );
					if ( clips.ContainsKey( gait.Walk ) )
						choices.Add( (PrimeClip( gait.Walk, prime.Moving ), builder.And( builder.Not( crouched ), travelling )) );
				}
				choices.Add( (PrimeClip( ready.Crouching, prime.Moving ), crouched) );
				choices.Add( (PrimeClip( ready.Standing, prime.Moving ), moving) );
				choices.Add( (clip, builder.Not( moving )) );
				clip = builder.ClipSelector( choices.ToArray() );
			}

			var readying = builder.StateMachine();
			var waiting = readying.AddOffState();
			var raising = readying.AddState( clip );
			var held = readying.AddOffState();
			readying.AddTransition( waiting, raising, primed, fade );
			readying.AddTransition( raising, held, readying.Completed( raising, fade.Duration ), fade );
			readying.AddTransition( raising, waiting, builder.Not( primed ), fade );
			readying.AddTransition( held, waiting, builder.Not( primed ), fade );
			layers.AddLayer( readying, new() { BlendMode = GraphBuilder.LayerBlendMode.Additive } );
		}
		GraphBuilder.Node result = layers;
		if ( actions is { Length: > 0 } )
		{
			var use = builder.StateMachine();
			var holding = use.AddState( layers );
			foreach ( var action in actions )
			{
				if ( !clips.TryGetValue( action.Standing, out var stand ) ) continue;
				var active = builder.Compare( holdPose, GraphBuilder.FloatComparison.NearEqual, action.Pose, 0.01f );
				GraphBuilder.Node Sample( Clip clip, string name ) => builder.Clip( retarget.BakePose( clip, addEvents: b => action.AddEvents?.Invoke( b, clip, name ) ), new()
				{
					Looping = false, SampleRootMotion = false, Speed = clip.Duration / action.Duration
				} );
				var playing = Sample( stand, action.Standing );
				if ( clips.TryGetValue( action.Crouching, out var low ) ) playing = builder.Blend( playing, Sample( low, action.Crouching ), duck );
				var state = use.AddState( playing );
				use.AddTransition( holding, state, active, fade );
				use.AddTransition( state, holding, builder.Not( active ), fade );
			}
			result = use;
		}
		if ( deploy is not null && clips.TryGetValue( deploy, out var draw ) )
		{
			var equip = builder.StateMachine();
			var drawing = equip.AddState( builder.Clip( retarget.BakePose( draw ), new() { Looping = false, SampleRootMotion = false } ) );
			var held = equip.AddState( result );
			equip.AddTransition( drawing, held, equip.Completed( drawing, fade.Duration ), fade );
			result = equip;
		}
		var grip = builder.TwoBoneIK( result, "hand_L", builder.BoneTarget( "hand_L_to_R_ikrule" ),
			new() { WorldSpace = false, BlendTime = 0 } );
		return builder.Create( grip );
	}
}
