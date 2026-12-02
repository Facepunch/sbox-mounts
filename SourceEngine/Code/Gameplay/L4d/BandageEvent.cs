using System;
using Sandbox.Animation;

namespace Source1.L4d;

/// <summary>The bandage roll's authored path, expressed in the retargeted limb's frame.</summary>
public sealed class BandageEvent : AnimationEvent
{
	public string Particle { get; set; }
	public string Bone { get; set; }
	public Vector3[] Path { get; set; }
	public float SampleInterval { get; set; }

	internal static void Bake( ClipBuilder builder, Clip clip, Model donor, SourceModelSequenceData sequence )
	{
		var source = donor.AnimationClips().Skeleton;
		foreach ( var ev in sequence.Events )
		{
			if ( ev.Name != "AE_CL_CREATE_PARTICLE_EFFECT" || ev.Options?.Split( ' ', StringSplitOptions.RemoveEmptyEntries )
				is not [var particle, "follow_attachment", var roll, "follow_attachment", var anchor] ) continue;
			var emission = donor.Attachments.Get( roll );
			var limb = donor.Attachments.Get( anchor );
			if ( emission?.Bone is null || limb?.Bone is null ) continue;
			var (target, tip, targetTip) = limb.Bone.Name switch
			{
				"ValveBiped.Bip01_L_Forearm" => ("arm_lower_L", "ValveBiped.Bip01_L_Hand", "hand_L"),
				"ValveBiped.Bip01_L_Calf" => ("leg_lower_L", "ValveBiped.Bip01_L_Foot", "ankle_L"),
				_ => default
			};
			if ( target is null ) continue;
			var src = Frame( source, limb.Bone.Name, tip, "ValveBiped.Bip01_L_UpperArm", "ValveBiped.Bip01_R_UpperArm" );
			var dst = Frame( builder.Skeleton, target, targetTip, "arm_upper_L", "arm_upper_R" );
			var samples = Math.Max( 2, (int)MathF.Ceiling( (clip.FrameCount - 1) * (1 - ev.Cycle) ) + 1 );
			var path = new Vector3[samples];
			var rollIndex = source.Bones.First( b => b.Name == emission.Bone.Name ).Index;
			var anchorIndex = source.Bones.First( b => b.Name == limb.Bone.Name ).Index;
			for ( int i = 0; i < samples; i++ )
			{
				var t = MathX.Lerp( ev.Cycle, 1, i / (float)(samples - 1) );
				Transform Pose( int bone )
				{
					var pose = clip.GetLocalTransform( t, bone );
					while ( (bone = source.Bones[bone].ParentIndex) >= 0 )
						pose = clip.GetLocalTransform( t, bone ).ToWorld( pose );
					return pose;
				}
				var offset = Pose( anchorIndex ).PointToLocal( Pose( rollIndex ).PointToWorld( emission.LocalTransform.Position ) );
				path[i] = dst.PointToWorld( FitWrap( src.PointToLocal( offset ), target == "arm_lower_L" ) );
			}
			builder.AddEvent( ev.Cycle, new BandageEvent { Bone = target, Particle = particle, Path = path,
				SampleInterval = FirstAidKit.Duration * (1 - ev.Cycle) / (samples - 1) } );
		}
	}

	// Cross sections fitted to Bill's sleeves and trousers and the human's bare limbs, in units of limb length.
	static Vector3 FitWrap( Vector3 point, bool forearm )
	{
		var fitted = forearm
			? new Vector3( point.x, point.y * 0.67f - 0.049f, point.z * 0.79f - 0.017f )
			: new Vector3( point.x, point.y * 0.74f + 0.047f, point.z * 0.83f - 0.034f );
		return fitted + fitted.WithX( 0 ).Normal * 0.016f;
	}

	// Both bind skeletons have a different forward axis. Compare along the limb and toward the outside of the body.
	static Transform Frame( Skeleton rig, string bone, string tip, string left, string right )
	{
		Transform Bind( string name ) => rig.Bones.First( b => b.Name == name ).Transform;
		var start = Bind( bone );
		var length = start.PointToLocal( Bind( tip ).Position );
		var outward = start.Rotation.Inverse * (Bind( left ).Position - Bind( right ).Position);
		return new Transform( Vector3.Zero, Rotation.LookAt( length.Normal, outward.Normal ), length.Length );
	}
}
