using Sandbox;
using Sandbox.Animation;
using System;
using System.Linq;

namespace SourceEngine2.CounterStrike2;

// Convert CS2's upper body once, leaving locomotion and aim pitch to the player's graph.
sealed class HoldPose
{
	internal Skeleton Human { get; } = Skeleton.Load( "models/citizen_human/animgraphs/human.skel" );

	readonly int[] map;
	readonly int[] child;
	readonly Rotation[] offsets;
	readonly int pelvis, weapon, left, right, hold, target;
	readonly Transform[] source, pose, frame;

	// The body snapshot is authored on CS2's world rig. Keep the offsets in model
	// space because the human rig uses different local axes, especially on the legs.
	internal static void BindImpact( SkinnedModelRenderer body, Base.ParticleSkin skin )
	{
		var model = body.Model;
		if ( !model.IsValid() || model.Bones.GetBone( "head" ) is not { } head || model.Bones.HasBone( "head_0" ) ) return;
		var rig = Skeleton.Load( "mount://cs2/animation/skeletons/characters/worldmodel.skel" );
		if ( rig is not { IsError: false } ) return;
		var height = model.GetBoneTransform( head.Index ).Position.z;
		var sourceHead = rig.Bones.FirstOrDefault( b => b.Name == "head_0" );
		if ( height <= 0 || sourceHead is null ) return;

		var scale = sourceHead.Transform.Position.z / height;
		foreach ( var bone in rig.Bones )
		{
			var name = bone.Name switch { "head_0" => "head", "spine_3" => "spine_2", _ => bone.Name };
			if ( model.Bones.GetBone( name ) is not { } target ) continue;
			var rest = model.GetBoneTransform( target.Index );
			skin.BindBone( bone.Name, target, new Transform( bone.Transform.Position, rest.Rotation, scale ) );
		}
	}

	internal HoldPose( Skeleton rig )
	{
		var names = rig.Bones.ToDictionary( b => b.Name, b => b.Index );
		pelvis = names["pelvis"];
		weapon = names["wpn"];
		int Bone( string name ) => Human.Bones.First( b => b.Name == name ).Index;
		left = Bone( "hand_L" );
		right = Bone( "hand_R" );
		hold = Bone( "hold_R" );
		target = Bone( "hand_L_to_R_ikrule" );

		source = new Transform[rig.BoneCount];
		pose = new Transform[Human.BoneCount];
		frame = new Transform[Human.BoneCount];
		map = new int[Human.BoneCount];
		child = new int[Human.BoneCount];
		offsets = new Rotation[Human.BoneCount];
		Array.Fill( child, -1 );
		foreach ( var bone in Human.Bones )
		{
			var name = bone.Name switch { "head" => "head_0", "spine_2" => "spine_3", _ => bone.Name };
			bool upper = name.StartsWith( "spine_" ) || name.StartsWith( "clavicle_" ) || name.StartsWith( "arm_" )
				|| name.StartsWith( "finger_" ) || name is "hand_L" or "hand_R" or "head_0" or "neck_0";
			map[bone.Index] = upper && names.TryGetValue( name, out var index ) ? index : -1;
			if ( map[bone.Index] < 0 ) continue;
			if ( name is "arm_lower_L" or "arm_lower_R" or "hand_L" or "hand_R"
				|| name.StartsWith( "finger_" ) && Human.Bones[bone.ParentIndex].Name.StartsWith( "finger_" ) )
				child[bone.ParentIndex] = bone.Index;

			offsets[bone.Index] = rig.Bones[map[bone.Index]].Transform.Rotation.Inverse * bone.Transform.Rotation;
		}

		// The rigs share a forward axis but their palms rest at different angles.
		foreach ( var side in new[] { "L", "R" } )
		{
			var wrist = Bone( $"hand_{side}" );
			var index = Bone( $"finger_index_0_{side}" );
			var pinky = Bone( $"finger_pinky_0_{side}" );
			if ( map[index] < 0 || map[pinky] < 0 ) continue;
			var change = Palm( rig, map[wrist], map[index], map[pinky] ) * Palm( Human, wrist, index, pinky ).Inverse;
			foreach ( var bone in Human.Bones )
				if ( map[bone.Index] >= 0 && (bone.Index == wrist || bone.Name.StartsWith( "finger_" ) && bone.Name.EndsWith( $"_{side}" )) )
					offsets[bone.Index] = rig.Bones[map[bone.Index]].Transform.Rotation.Inverse * change * bone.Transform.Rotation;
		}
	}

	static Rotation Palm( Skeleton skeleton, int wrist, int index, int pinky )
	{
		var hand = skeleton.Bones[wrist].Transform.Position;
		var a = skeleton.Bones[index].Transform.Position - hand;
		var b = skeleton.Bones[pinky].Transform.Position - hand;
		return Rotation.LookAt( a + b, a.Cross( b ) );
	}

	internal Clip Convert( Clip clip )
	{
		var builder = new ClipBuilder { Skeleton = Human };
		if ( clip.FrameCount > 1 ) builder.FrameRate = (clip.FrameCount - 1) / clip.Duration;
		for ( int i = 0; i < clip.FrameCount; i++ )
		{
			var cycle = i / (float)Math.Max( 1, clip.FrameCount - 1 );
			foreach ( var bone in clip.Skeleton.Bones )
			{
				var local = clip.GetLocalTransform( cycle, bone.Index );
				source[bone.Index] = bone.ParentIndex < 0 ? local : source[bone.ParentIndex].ToWorld( local );
			}

			var hips = clip.Skeleton.Bones[pelvis].Transform.Rotation * source[pelvis].Rotation.Inverse;
			foreach ( var bone in Human.Bones )
			{
				var parent = bone.ParentIndex < 0 ? Transform.Zero : pose[bone.ParentIndex];
				var local = bone.LocalTransform;
				var index = map[bone.Index];
				if ( index >= 0 )
				{
					var rotation = source[index].Rotation * offsets[bone.Index];
					if ( bone.Name == "spine_0" ) rotation = hips * rotation;
					if ( bone.Name == "spine_1" ) rotation = Rotation.Slerp( hips, Rotation.Identity, 0.5f ) * rotation;
					var next = child[bone.Index];
					if ( next >= 0 )
					{
						var direction = source[map[next]].Position - source[index].Position;
						rotation = Rotation.FromToRotation( rotation * Human.Bones[next].LocalTransform.Position.Normal, direction.Normal ) * rotation;
					}
					local = local.WithRotation( parent.Rotation.Inverse * rotation );
				}
				frame[bone.Index] = local;
				pose[bone.Index] = parent.ToWorld( local );
			}

			// Keep the authored grip and support hand relative to the right wrist, independent of arm length.
			var shift = pose[right].Position - source[map[right]].Position;
			frame[hold] = pose[right].ToLocal( source[weapon].WithPosition( source[weapon].Position + shift ) );
			frame[target] = pose[Human.Bones[target].ParentIndex].ToLocal( pose[left].WithPosition( source[map[left]].Position + shift ) );
			builder.AddFrame( frame );
		}
		return builder.Create();
	}
}
