using Sandbox;
using System;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	// Humn +412 starts the motion chain. +420 is a different structure.
	// 448A32 selects slot 9, descriptor 6F0458 + 9*36 ("flyy").
	internal Rotation[] FlightPose()
	{
		var human = ReadGroups().Find( g => g.Type == 0x48756d6e );
		int first = Big( objectOrigin + human.Offset + 388 ) & 0xffffff;
		var motion = Chains( 0, human.Offset, 412, 1 ).First( m => m.Tag == 0x666c7979 );
		Require( motion.Frames == 36 );
		// 40683E..406854 passes +8 as frame, +0x10 as rate.
		// 4065CD, 4066E5 and 406060 advance frame 30 by zero.
		const int frame = 30 - 1;
		var rotations = new Rotation[19];
		int seen = 0;
		foreach ( var track in ReadTracks( motion ) )
		{
			int i = track.Node - first;
			Require( (uint)i < rotations.Length );
			rotations[i] = Rig.Rotate( Keys( motion, track, frame ) );
			seen++;
		}
		Require( seen == rotations.Length );
		return rotations;
	}
}

// Apply model-space overrides only while flying. Child bones inherit them.
// The weapon graph still owns the clavicle rotations, hands, grip and recoil.
public sealed partial class Jetpack
{
	static readonly string[] FlightBones = [
		"pelvis", "leg_upper_L", "leg_lower_L", "ankle_L", "leg_upper_R", "leg_lower_R", "ankle_R",
		"spine_0", "spine_1", "spine_2", "neck_0", "head", "clavicle_L", "clavicle_R"
	];
	static readonly int[] Parents = [-1,0,1,2,0,4,5,0,7,8,9,10,9,9];
	static readonly int[] Channels = [1,2,3,4,5,6,7,8,0,9,16,17,0,0];
	readonly struct Binding( int index, Transform bind )
	{
		internal readonly int Index = index;
		internal readonly Transform Bind = bind;
	}
	Binding[] bones;
	Transform[] targets;
	SceneModel posed;
	Model skeleton;
	float flightStart;
	bool overriding;

	void StopFlightPose()
	{
		if ( overriding && posed.IsValid() ) posed.ClearBoneOverrides();
		overriding = false;
	}

	void ReleasePose()
	{
		StopFlightPose();
		posed = null;
		skeleton = null;
		bones = null;
		targets = null;
	}

	void AnimateFlight()
	{
		var body = attached.Renderer;
		if ( posed != null && (!body.IsValid() || !posed.IsValid() || posed != body.SceneModel || skeleton != body.Model) )
			ReleasePose();
		if ( !Flying )
		{
			if ( overriding ) StopFlightPose();
			return;
		}
		if ( !body.IsValid() || !body.SceneModel.IsValid() || body.Model == null ) return;
		if ( posed == null )
		{
			posed = body.SceneModel;
			skeleton = body.Model;
			var binding = new Binding[FlightBones.Length];
			foreach ( var bone in skeleton.Bones.AllBones )
			{
				int i = Array.IndexOf( FlightBones, bone.Name );
				if ( i >= 0 ) binding[i] = new Binding( bone.Index, bone.LocalTransform );
			}
			// Keep other skeletons on their own graph if the expected rig is absent.
			if ( binding.Any( b => b.Bind.Scale == Vector3.Zero ) ) return;
			bones = binding;
			targets = new Transform[bones.Length];
		}
		if ( bones == null || !overriding && posed.HasBoneOverrides() ) return;
		if ( !overriding ) flightStart = Time.Now;
		float elapsed = Math.Max( 0, Time.Now - flightStart );
		float blend = Math.Clamp( elapsed / .25f, 0, 1 );
		var basis = Rotation.FromYaw( 90 );
		for ( int i = 0; i < bones.Length; ++i )
		{
			if ( !body.TryGetBoneTransformAnimation( FlightBones[i], out var animated ) )
			{
				StopFlightPose();
				return;
			}
			var source = body.WorldTransform.ToLocal( animated );
			var bind = bones[i].Bind;
			int parent = Parents[i];
			var rotation = Rotation.Identity;
			var position = source.Position;
			if ( parent >= 0 )
			{
				var rest = bones[parent].Bind;
				rotation = targets[parent].Rotation * rest.Rotation.Inverse;
				position = targets[parent].Position + rotation * (bind.Position - rest.Position);
			}
			var local = bank.Flight[Channels[i]];
			// Dash's thighs extend along +/-X in the unrotated PC skeleton.
			// Remove that rest-axis change after the knee and ankle rotations.
			if ( i is 2 or 3 or 5 or 6 )
			{
				var align = Rotation.FromAxis( Vector3.Left, i < 4 ? 90 : -90 );
				local = align * local * align.Inverse;
			}
			else if ( i is 1 or 4 ) local *= Rotation.FromAxis( Vector3.Left, i == 1 ? -90 : 90 );
			var target = rotation * basis * local * basis.Inverse * bind.Rotation;
			if ( i >= 12 ) target = source.Rotation;
			targets[i] = new Transform( position, target, source.Scale );
		}
		for ( int i = 0; i < bones.Length; ++i )
		{
			var pose = targets[i];
			if ( blend < 1 && body.TryGetBoneTransformAnimation( FlightBones[i], out var animated ) )
			{
				var source = body.WorldTransform.ToLocal( animated );
				pose.Position = Vector3.Lerp( source.Position, pose.Position, blend );
				pose.Rotation = Rotation.Slerp( source.Rotation, pose.Rotation, blend );
			}
			posed.SetBoneOverride( bones[i].Index, pose );
		}
		overriding = true;
	}
}
