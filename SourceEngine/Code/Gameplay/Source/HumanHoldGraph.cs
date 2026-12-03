using Sandbox.Animation;

namespace Source1;

internal static class HumanHoldGraph
{
	// The human graph uses attack variants 0 and 1 for its two fists.
	internal const float AlternateAttackVariant = 2f;

	internal readonly record struct TimedAction( int Pose, float Duration, string Standing, string Crouching, System.Action<ClipBuilder, Clip, string> AddEvents = null );

	internal static Graph Build( Model donor, string idleName, string crouch, string shot, string load, bool aimed,
		string weaponBone = null, string crouchShot = null, string crouchLoad = null, SourceAnimations source = null, string lowerIdle = null, string lowerCrouch = null, bool invertAim = false, bool parentPitch = false, TimedAction[] actions = null, (string Standing, string Crouching)? sighted = null, (string Idle, string Moving)? alternateAttack = null, bool leftHandWeapon = false, System.Action<ClipBuilder, string> reloadEvents = null )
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
		var holdPose = actions is { Length: > 0 } || sighted.HasValue ? builder.FloatParameter( "holdtype_pose", -1, 16 ) : default;
		var attackVariant = alternateAttack is not null ? builder.FloatParameter( "holdtype_attack", 0, 8 ) : default;
		var hasMovingAttack = alternateAttack?.Moving is not null;
		var moveX = hasMovingAttack ? builder.FloatParameter( "move_x", -1000, 1000 ) : default;
		var moveY = hasMovingAttack ? builder.FloatParameter( "move_y", -1000, 1000 ) : default;
		var grounded = hasMovingAttack ? builder.BoolParameter( "b_grounded" ) : default;
		var pitch = parentPitch ? builder.Constant( 0f ) : builder.FloatParameter( "aim_body_pitch", -90, 90 );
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

		GraphBuilder.Node Hold( string name )
		{
			var raw = source is not null ? (name == idleName ? idle : Compose( name )) :
				clips.TryGetValue( SourceAnimations.UnlayeredClip( name ), out var unlayered ) ? unlayered : clips[name];
			var held = raw == idle ? neutral : retarget.BakePose( raw );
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
			return layers;
		}

		var standing = Hold( idleName );
		var pose = clips.ContainsKey( crouch ) ? builder.Blend( standing, Hold( crouch ), duck ) : standing;
		if ( sighted is { } sights && clips.ContainsKey( sights.Standing ) && clips.ContainsKey( sights.Crouching ) )
			pose = builder.Blend( pose, builder.Blend( Hold( sights.Standing ), Hold( sights.Crouching ), duck ), holdPose );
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
		var fade = new GraphBuilder.TransitionSettings { Duration = 0.08f, CanBeForced = true };

		GraphBuilder.StateMachineBuilder.State Gesture( string sequence, string crouched, GraphBuilder.Node trigger, System.Action<ClipBuilder, string> events = null )
		{
			if ( !clips.TryGetValue( sequence, out var clip ) ) return off;
			GraphBuilder.Node Play( string name, Clip action, Clip rest, Clip reference ) =>
				builder.Clip( retarget.BakePose( action, rest, reference, b => events?.Invoke( b, name ) ), new() { ResetTime = trigger, SampleRootMotion = false } );
			var node = Play( sequence, source is null ? clip : Compose( idleName, sequence ), idle, neutral );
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
		var gestures = new List<(GraphBuilder.StateMachineBuilder.State State, GraphBuilder.Node Trigger)>
		{
			(Gesture( shot, crouchShot, primary ), primary),
			(Gesture( load, crouchLoad, reload, reloadEvents ), reload)
		};
		if ( alternateAttack is { } variant )
		{
			var alternate = builder.And( attack, secondary );
			if ( hasMovingAttack )
			{
				var speed = builder.VectorInfo( builder.VectorCreate( moveX, moveY ), GraphBuilder.VectorComponent.Length );
				var moving = builder.Or( builder.Not( grounded ), builder.Compare( duck, GraphBuilder.FloatComparison.GreaterThan, 0.5f ),
					builder.Compare( speed, GraphBuilder.FloatComparison.GreaterThan, 0.5f ) );
				var inMotion = builder.And( alternate, moving );
				gestures.Add( (Gesture( variant.Moving, null, inMotion ), inMotion) );
				alternate = builder.And( alternate, builder.Not( moving ) );
			}
			gestures.Add( (Gesture( variant.Idle, null, alternate ), alternate) );
		}
		foreach ( var from in gestures )
			foreach ( var to in gestures )
				if ( from.State != off && to.State != off && from.State != to.State )
					machine.AddTransition( from.State, to.State, to.Trigger, fade );
		// Blend gestures within the hold so their transitions leave the player's locomotion mask intact.
		var layers = builder.Layers( pose ).AddLayer( machine, new() { BlendMode = GraphBuilder.LayerBlendMode.Additive } );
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
		var grip = builder.TwoBoneIK( result, "hand_L", builder.BoneTarget( "hand_L_to_R_ikrule" ),
			new() { WorldSpace = false, BlendTime = 0 } );
		return builder.Create( grip );
	}
}
