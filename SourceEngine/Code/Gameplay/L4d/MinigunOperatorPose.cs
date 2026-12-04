using Sandbox.Animation;

namespace Source1.L4d;

[WeaponHoldPose( "minigun" )]
public sealed class MinigunOperatorPose : WeaponHoldPoseBuilder<Valve.Left4Dead>
{
	protected override Graph Build( string name ) => Build( Host, "survivor_namvet" );

	internal static Graph Build( SourceGameMount mount, string survivor )
	{
		var donor = Model.Load( $"mount://{mount.Ident}/models/survivors/{survivor}.mdl.vmdl" );
		var sequences = ModelSequences.Of( donor );
		var idle = sequences.FindActivity( "ACT_IDLE_MINIGUN" );
		var grid = sequences.Get( idle )?.AdditiveLayers.Select( sequences.Get ).FirstOrDefault( s => s?.BlendAxes.Length == 2 );
		if ( grid is null ) return null;

		var source = mount.BuiltAnimations( donor.ResourcePath );
		var skeleton = ModelClips.Of( donor ).Skeleton;
		var human = Skeleton.Load( "models/citizen_human/animgraphs/human.skel" );
		var retarget = new HumanHoldRetarget( skeleton, human, null, false, fullBody: true );
		var builder = Graph.Builder.WithSkeleton( human );
		var pitch = builder.FloatParameter( "aim_body_pitch", -90, 90 );
		var yaw = builder.FloatParameter( "aim_body_yaw", -180, 180 );
		var left = builder.TargetParameter( "ik.hand_left" );
		var right = builder.TargetParameter( "ik.hand_right" );
		builder.AddControlParameter( "scale_height", GraphBuilder.NodeKind.Float, new() { Min = 0, Max = 2, DefaultFloat = 1 } );
		builder.FloatParameter( "scale_heel", -1, 1 );

		builder.AddControlParameter( "b_grounded", GraphBuilder.NodeKind.Bool, new() { DefaultBool = true } );
		var idleClip = source.Clips[idle];
		var rest = ClipLoader.BuildClip( skeleton, source, source.BakeStack( [idle], [], idleClip.FrameCount ), idleClip.FrameRate, false );
		var neutral = retarget.BakePose( rest );

		GraphBuilder.Node Sample( string cell )
		{
			var index = System.Array.IndexOf( grid.BlendGrid, cell );
			var angles = new Dictionary<string, float>();
			foreach ( var axis in grid.BlendAxes )
			{
				angles[axis.Parameter] = axis.Positions[index % axis.Positions.Length];
				index /= axis.Positions.Length;
			}
			var clip = source.BakeStack( [idle], angles, 1 );
			return builder.Pose( retarget.BakePose( ClipLoader.BuildClip( skeleton, source, clip, idleClip.FrameRate, false ), rest, neutral ), new GraphBuilder.PoseSettings() );
		}

		var aim = SourceBlendGrid.Build( builder, grid, axis => axis.Parameter == "body_pitch" ? pitch : yaw, Sample );
		var operatorBody = builder.Layers( builder.Clip( neutral, new() { Looping = true, SampleRootMotion = false } ) );
		operatorBody.AddLayer( aim, new() { BlendMode = GraphBuilder.LayerBlendMode.Additive } );

		// Keep the human's face and foot targets while the operator shifts weight to reach the grips.
		var standing = builder.Layers( builder.ReferencedGraph( "models/citizen_human/animgraphs/human.ag" ) );
		foreach ( var mask in new[] { "human_shuffle_pelvis", "human_airborne_spine", "human_seated_arms" } )
			standing.AddLayer( operatorBody, new() { BoneMask = builder.BoneMask( mask ) } );
		GraphBuilder.Node pose = builder.FootIK( standing, "ankle_L", "ankle_R", new()
		{
			LeftTarget = builder.BoneTarget( "foot_L_IK_target" ),
			RightTarget = builder.BoneTarget( "foot_R_IK_target" ),
			BlendTime = 0
		} );

		foreach ( var (hand, target) in new[] { ("hand_L", left), ("hand_R", right) } )
		{
			var grip = builder.TargetOffset( target, Vector3.Zero, retarget.BoneRotationOffset( hand ),
				boneSpace: true, translation: null, followTargetRotation: true );
			pose = builder.TwoBoneIK( pose, hand, grip, new() { WorldSpace = false, BlendTime = 0 } );
		}
		return builder.Create( pose );
	}
}
