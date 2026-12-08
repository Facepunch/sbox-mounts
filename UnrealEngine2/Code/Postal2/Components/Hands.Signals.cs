using Sandbox;
using Sandbox.Animation;
using System;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

public partial class Hands
{
	[Property] public string FollowSignalPath { get; set; }
	[Property] public string StaySignalPath { get; set; }

	Clip signal;
	TimeSince signalTime;
	float signalSpeed;
	SkinnedModelRenderer signalBody;
	Skeleton.Bone leftHand, rightHand;

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void PlaySignal( bool stay )
	{
		if ( Application.IsDedicatedServer ) return;
		signal = Clip.Load( stay ? StaySignalPath : FollowSignalPath );
		if ( signal is null ) return;
		leftHand = FindHand( "MALE01 L Hand" );
		rightHand = FindHand( "MALE01 r hand" );
		signalSpeed = stay ? 1 : 1.4f;
		signalTime = 0;
	}

	Skeleton.Bone FindHand( string name ) => signal.Skeleton.Bones.FirstOrDefault( b => b.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) );

	protected override void UpdateBodyAnimations( SkinnedModelRenderer body )
	{
		base.UpdateBodyAnimations( body );
		if ( signal is null ) return;
		float cycle = signalTime * signalSpeed / signal.Duration;
		if ( cycle >= 1 || !IsActive ) { EndSignal(); return; }
		if ( body.Model?.ResourcePath != "models/citizen_human/human.vmdl" || !body.Animation.IsValid ) return;

		signalBody = body;
		PoseHand( body, cycle, leftHand, "hand_L", "arm_upper_L", "ik.hand_left", "ik.hand_left.enabled" );
		PoseHand( body, cycle, rightHand, "hand_R", "arm_upper_R", "ik.hand_right", "ik.hand_right.enabled" );
	}

	void PoseHand( SkinnedModelRenderer body, float cycle, Skeleton.Bone hand, string wrist, string shoulder, string target, string enabled )
	{
		var bones = signal.Skeleton.Bones;
		if ( hand is null ) return;
		var upper = bones[bones[hand.ParentIndex].ParentIndex];
		var arm = signal.GetLocalTransform( cycle, upper.Index );
		for ( int i = upper.ParentIndex; i >= 0; i = bones[i].ParentIndex )
			arm = signal.GetLocalTransform( cycle, i ).ToWorld( arm );
		var end = arm.ToWorld( signal.GetLocalTransform( cycle, hand.ParentIndex ) ).ToWorld( signal.GetLocalTransform( cycle, hand.Index ) );

		if ( !body.TryGetBoneTransform( shoulder, out var origin ) ) return;
		var humanWrist = body.Model.Bones.GetBone( wrist ).LocalTransform;
		var humanShoulder = body.Model.Bones.GetBone( shoulder ).LocalTransform;
		float reach = (humanWrist.Position - humanShoulder.Position).Length / (hand.Transform.Position - upper.Transform.Position).Length;
		// Scale the authored shoulder-to-wrist motion to the human arm.
		var position = body.WorldTransform.PointToLocal( origin.Position ) + (end.Position - arm.Position) * reach;
		var rotation = end.Rotation * hand.Transform.Rotation.Inverse * humanWrist.Rotation;
		if ( body.Animation.Parameters.TrySet( target, new Transform( position, rotation ) ) )
			body.Animation.Parameters.TrySet( enabled, true );
	}

	void EndSignal()
	{
		if ( signalBody.IsValid() )
		{
			signalBody.Animation.Parameters.TrySet( "ik.hand_left.enabled", false );
			signalBody.Animation.Parameters.TrySet( "ik.hand_right.enabled", false );
		}
		signalBody = null;
		signal = null;
	}

	protected override void OnHolstered() { EndSignal(); base.OnHolstered(); }
	protected override void OnDisabled() { EndSignal(); base.OnDisabled(); }
}
