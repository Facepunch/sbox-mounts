using Sandbox;
using System;
using Basis = ShadowsOfTheEmpire.LevelData.Basis;

namespace ShadowsOfTheEmpire;

public sealed partial class Swoop
{
	// Parent-first Citizen chains. The PC has two spine channels and no separate clavicles.
	static readonly string[] RiderBones = [
		"pelvis", "spine_0", "spine_1", "spine_2", "neck_0", "head", "clavicle_L", "clavicle_R",
		"leg_upper_L", "leg_lower_L", "ankle_L", "leg_upper_R", "leg_lower_R", "ankle_R",
		"arm_upper_L", "arm_lower_L", "hand_L", "arm_upper_R", "arm_lower_R", "hand_R"
	];

	// Neutral Citizen axes in bike space. Apply the PC wrist/ankle changes relative to frame 1.5.
	static readonly Rotation[] NeutralEnds = [
		Rotation.LookAt( new Vector3( 0.76f,0.18f,-0.62f ), new Vector3( 0.38f,-0.90f,0.21f ) ),
		Rotation.LookAt( new Vector3( 0.77f,-0.17f,-0.62f ), new Vector3( -0.37f,-0.91f,-0.21f ) ),
		Rotation.LookAt( new Vector3( 0.30f,-0.94f,0.18f ), new Vector3( 0.01f,-0.18f,-0.98f ) ),
		Rotation.LookAt( new Vector3( 0.18f,0.97f,0.14f ), new Vector3( 0,-0.14f,0.99f ) )
	];

	readonly record struct RiderBone( int Index, Transform Bind );
	RiderBone[] binding;
	SceneModel riderScene;
	Model riderModel;
	bool ownsPose;
	SkinnedModelRenderer riderBody;
	Transform bodyLocal;
	Transform submittedSpine, evaluatedSpine;
	ulong spineFrame;

	void ReleaseRider()
	{
		if ( ownsPose && riderScene.IsValid() ) riderScene.ClearBoneOverrides();
		if ( riderBody.IsValid() ) riderBody.LocalTransform = bodyLocal;
		riderBody = null;
		submittedSpine = evaluatedSpine = default;
		ownsPose = false;
		riderScene = null;
		riderModel = null;
		binding = null;
	}

	void PoseRider( PlayerController rider, Transform bike, float frame )
	{
		var body = rider.Renderer;
		if ( !body.IsValid() || !body.SceneModel.IsValid() || body.Model == null )
		{
			ReleaseRider();
			return;
		}
		if ( riderScene != body.SceneModel || riderModel != body.Model )
		{
			ReleaseRider();
			riderScene = body.SceneModel;
			riderModel = body.Model;
			var bones = new RiderBone[RiderBones.Length];
			foreach ( var bone in riderModel.Bones.AllBones )
			{
				int i = Array.IndexOf( RiderBones, bone.Name );
				if ( i >= 0 ) bones[i] = new RiderBone( bone.Index, bone.LocalTransform );
			}
			foreach ( var bone in bones )
				if ( bone.Bind.Scale == Vector3.Zero ) return;
			binding = bones;
		}
		if ( binding == null || (!ownsPose && riderScene.HasBoneOverrides()) ) return;

		Span<Basis> joints = stackalloc Basis[18];
		Span<Transform> pose = stackalloc Transform[20];
		var rig = assets.Rider;
		rig.SamplePose( frame, joints );
		ReadOnlySpan<int> parents = [-1,0,1,2,3,4,3,3];
		ReadOnlySpan<int> channels = [1,8,9,9,16,17,9,9];
		var axes = Rotation.FromYaw( -90 );
		for ( int i = 0; i < parents.Length; i++ )
		{
			var bind = binding[i].Bind;
			var origin = i == 0 ? joints[1].Origin*S : Child( pose, i, parents[i] );
			pose[i] = new Transform( origin, Orientation( joints[channels[i]] ) * axes * bind.Rotation, bind.Scale );
		}

		Limb( pose, joints, 8, 0, 2, 0 );
		Limb( pose, joints, 11, 0, 5, 1 );
		Limb( pose, joints, 14, 6, 13, 2 );
		Limb( pose, joints, 17, 7, 10, 3 );

		// Overrides are consumed by the next animation evaluation. Keep them in
		// saddle space, never bake this frame's chair interpolation error into them.
		var model = riderScene.Transform;
		if ( body.GameObject != rider.GameObject && seat.SeatPosition.IsValid() )
		{
			if ( !riderBody.IsValid() )
			{
				riderBody = body;
				bodyLocal = body.LocalTransform;
			}
			model = Saddle( bike );
			body.WorldTransform = model;
			riderScene.Transform = model;
		}
		for ( int i = 0; i < pose.Length; i++ )
		{
			var tr = pose[i];
			tr.Position = model.PointToLocal( bike.PointToWorld( tr.Position ) );
			tr.Rotation = model.Rotation.Inverse * bike.Rotation * tr.Rotation;
			if ( i == 3 )
			{
				if ( !ownsPose || spineFrame != Application.FrameCount )
					evaluatedSpine = ownsPose ? submittedSpine : tr;
				submittedSpine = tr;
				spineFrame = Application.FrameCount;
			}
			riderScene.SetBoneOverride( binding[i].Index, tr );
		}
		ownsPose = true;
	}

	Transform Saddle( Transform bike ) =>
		new( bike.PointToWorld( seat.SeatPosition.LocalPosition ), bike.Rotation, riderBody.WorldScale );

	// Equipment can render before or after this frame's override submission.
	// Use the model-space override from the last animation evaluation either way.
	internal bool TryRiderSpine( SkinnedModelRenderer body, out Transform spine )
	{
		spine = default;
		if ( !ownsPose || body != riderBody || !riderScene.IsValid() || riderScene != body.SceneModel ||
			!seat.IsValid() || !seat.SeatPosition.IsValid() ) return false;
		var local = spineFrame == Application.FrameCount ? evaluatedSpine : submittedSpine;
		spine = Saddle( RenderPose( out _ ) ).ToWorld( local );
		return true;
	}

	static Rotation Orientation( Basis joint ) => Rotation.LookAt( joint.X.Normal, joint.Z.Normal );

	Vector3 Child( ReadOnlySpan<Transform> pose, int child, int parent )
	{
		var rest = binding[parent].Bind;
		return pose[parent].Position + pose[parent].Rotation * rest.Rotation.Inverse *
			(binding[child].Bind.Position - rest.Position);
	}

	// Keep Citizen lengths, Dash's bend plane and animated contact point. Limit unreachable
	// contacts to full extension. Swing each source segment onto that chain, preserving twist.
	void Limb( Span<Transform> pose, ReadOnlySpan<Basis> joints, int i, int parent, int j, int end )
	{
		var start = Child( pose, i, parent );
		var upper = binding[i+1].Bind.Position - binding[i].Bind.Position;
		var lower = binding[i+2].Bind.Position - binding[i+1].Bind.Position;
		float a = upper.Length, b = lower.Length;
		var goal = joints[j+2].Origin*S;
		if ( end >= 2 )
		{
			// Dash has longer arms. Rotate the Citizen clavicle only as far as needed
			// to reach the wrist with the source elbow angle, without stretching.
			var u = (joints[j+1].Origin - joints[j].Origin).Normal;
			var v = (joints[j+2].Origin - joints[j+1].Origin).Normal;
			float desired = (u*a + v*b).Length;
			var shoulder = pose[parent];
			var offset = start - shoulder.Position;
			var target = goal - shoulder.Position;
			if ( (goal-start).Length > desired )
			{
				float x = Math.Clamp( (target.LengthSquared + offset.LengthSquared - desired*desired) /
					(2*target.Length), 0, offset.Length );
				var dir = target.Normal;
				var radial = (offset - dir*dir.Dot( offset )).Normal;
				var rotated = dir*x + radial*MathF.Sqrt( Math.Max( 0, offset.LengthSquared - x*x ) );
				shoulder.Rotation = Rotation.FromToRotation( offset.Normal, rotated.Normal ) * shoulder.Rotation;
				pose[parent] = shoulder;
				start = shoulder.Position + rotated;
			}
		}
		var reach = goal - start;
		var axis = reach.Normal;
		float d = Math.Clamp( reach.Length, Math.Max( 0.001f, Math.Abs( a-b ) ), a+b );
		float along = (a*a-b*b+d*d)/(2*d);
		var line = (joints[j+2].Origin - joints[j].Origin).Normal;
		var bend = joints[j+1].Origin - joints[j].Origin;
		bend = Rotation.FromToRotation( line, axis ) * (bend - line*line.Dot( bend )).Normal;
		var mid = start + axis*along + bend*MathF.Sqrt( Math.Max( 0, a*a-along*along ) );
		var tip = start + axis*d;
		pose[i] = Segment( i, joints[j], upper, start, mid );
		pose[i+1] = Segment( i+1, joints[j+1], lower, mid, tip );
		var change = Orientation( joints[j+2] ) * Orientation( assets.Rider.Neutral( j+2 ) ).Inverse;
		pose[i+2] = new Transform( tip, change * NeutralEnds[end], binding[i+2].Bind.Scale );
	}

	Transform Segment( int i, Basis joint, Vector3 rest, Vector3 start, Vector3 finish )
	{
		var bind = binding[i].Bind;
		var side = rest.y > 0 ? Vector3.Left : Vector3.Right;
		var turn = Orientation( joint ) * Rotation.FromYaw( -90 ) * Rotation.FromToRotation( rest.Normal, side );
		var fit = Rotation.FromToRotation( turn * rest.Normal, (finish-start).Normal );
		return new Transform( start, fit * turn * bind.Rotation, bind.Scale );
	}
}
