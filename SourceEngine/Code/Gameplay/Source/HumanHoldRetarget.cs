using Sandbox.Animation;

namespace Source1;

/// <summary>Transfers mounted player poses to the Sandbox human skeleton.</summary>
internal sealed class HumanHoldRetarget
{
	readonly Skeleton _source;
	readonly Skeleton _human;
	readonly bool _fullBody;
	readonly int[] _sourceBones;
	readonly int _sourcePelvis;
	readonly int _weaponBone;
	readonly int _leftWeaponBone;
	readonly bool _leftHandWeapon;
	readonly int[] _limbChild;
	readonly Rotation[] _bindFrames;
	readonly Rotation _humanToSourceBind;

	internal HumanHoldRetarget( Skeleton source, Skeleton human, string weaponBone, bool leftHandWeapon, bool fullBody = false )
	{
		_leftHandWeapon = leftHandWeapon;
		_source = source;
		_fullBody = fullBody;
		_human = human;
		var pairs = new Dictionary<string, string>
		{
			["spine_0"] = "Spine", ["spine_1"] = "Spine2", ["spine_2"] = "Spine4",
			["neck_0"] = "Neck1", ["head"] = "Head1"
		};

		if ( fullBody ) pairs["pelvis"] = "Pelvis";
		foreach ( var side in new[] { "L", "R" } )
		{
			if ( fullBody )
			{
				pairs[$"leg_upper_{side}"] = $"{side}_Thigh";
				pairs[$"leg_lower_{side}"] = $"{side}_Calf";
				pairs[$"ankle_{side}"] = $"{side}_Foot";
				pairs[$"ball_{side}"] = $"{side}_Toe0";
			}
			pairs[$"clavicle_{side}"] = $"{side}_Clavicle";
			pairs[$"arm_upper_{side}"] = $"{side}_UpperArm";
			pairs[$"arm_lower_{side}"] = $"{side}_Forearm";
			pairs[$"hand_{side}"] = $"{side}_Hand";
			var fingers = new[] { "thumb", "index", "middle", "ring", "pinky" };
			for ( int finger = 0; finger < fingers.Length; finger++ )
			for ( int joint = 0; joint < 3; joint++ )
			{
				var suffix = joint == 0 ? "" : joint.ToString();
				pairs[$"finger_{fingers[finger]}_{joint}_{side}"] = $"{side}_Finger{finger}{suffix}";
			}
		}

		var indices = source.Bones.ToDictionary( bone => bone.Name, bone => bone.Index );
		_weaponBone = weaponBone is null ? -1 : indices[weaponBone];
		_leftWeaponBone = leftHandWeapon && indices.TryGetValue( "weapon_hand_L", out var leftWeapon ) ? leftWeapon : -1;
		var valveBiped = indices.ContainsKey( "ValveBiped.Bip01_Pelvis" );
		string SourceName( string humanName, string valveName ) => valveBiped ? $"ValveBiped.Bip01_{valveName}"
			: humanName switch { "head" => "head_0", "spine_2" => "spine_3", _ => humanName };
		_sourcePelvis = indices[SourceName( "pelvis", "Pelvis" )];
		_sourceBones = human.Bones.Select( bone => pairs.TryGetValue( bone.Name, out var name )
			&& indices.TryGetValue( SourceName( bone.Name, name ), out var index ) ? index : -1 ).ToArray();

		_limbChild = new int[human.BoneCount];
		System.Array.Fill( _limbChild, -1 );
		foreach ( var bone in human.Bones )
		{
			if ( bone.Name is "arm_lower_L" or "arm_lower_R" or "hand_L" or "hand_R"
				|| bone.Name.StartsWith( "finger_" ) && bone.ParentIndex >= 0 && _sourceBones[bone.Index] >= 0
				&& _sourceBones[bone.ParentIndex] >= 0 && human.Bones[bone.ParentIndex].Name.StartsWith( "finger_" ) )
				_limbChild[bone.ParentIndex] = bone.Index;
		}

		// Both clips play facing forward, but their reference skeletons can face different axes.
		Rotation BodyFrame( Transform left, Transform right, Transform head, Transform pelvis )
		{
			var up = (head.Position - pelvis.Position).Normal;
			return Rotation.LookAt( (left.Position - right.Position).Cross( up ), up );
		}
		Transform Source( string name ) => source.Bones[indices[SourceName( name, pairs[name] )]].Transform;
		Transform Human( string name ) => human.Bones.First( b => b.Name == name ).Transform;
		var sourceFrame = BodyFrame( Source( "arm_upper_L" ), Source( "arm_upper_R" ), Source( "head" ), source.Bones[_sourcePelvis].Transform );
		var humanFrame = BodyFrame( Human( "arm_upper_L" ), Human( "arm_upper_R" ), Human( "head" ), Human( "pelvis" ) );
		_humanToSourceBind = sourceFrame * humanFrame.Inverse;
		_bindFrames = Enumerable.Repeat( _humanToSourceBind, human.BoneCount ).ToArray();
		foreach ( var side in new[] { "L", "R" } )
		{
			var wrist = human.Bones.First( b => b.Name == $"hand_{side}" ).Index;
			var index = human.Bones.First( b => b.Name == $"finger_index_0_{side}" ).Index;
			var pinky = human.Bones.First( b => b.Name == $"finger_pinky_0_{side}" ).Index;
			if ( _sourceBones[index] < 0 || _sourceBones[pinky] < 0 ) continue;

			// The fingers curl relative to the palm, whose bind orientation can differ from the body's.
			Rotation Palm( Skeleton rig, int w, int i, int p )
			{
				var first = rig.Bones[i].Transform.Position - rig.Bones[w].Transform.Position;
				var last = rig.Bones[p].Transform.Position - rig.Bones[w].Transform.Position;
				return Rotation.LookAt( first + last, first.Cross( last ) );
			}
			var palm = Palm( source, _sourceBones[wrist], _sourceBones[index], _sourceBones[pinky] ) * Palm( human, wrist, index, pinky ).Inverse;
			foreach ( var bone in human.Bones )
				if ( bone.Index == wrist || bone.Name.StartsWith( "finger_" ) && bone.Name.EndsWith( $"_{side}" ) )
					_bindFrames[bone.Index] = palm;
		}
	}

	internal Rotation BoneRotationOffset( string name )
	{
		var bone = _human.Bones.First( b => b.Name == name );
		return _source.Bones[_sourceBones[bone.Index]].Transform.Rotation.Inverse * _bindFrames[bone.Index] * bone.Transform.Rotation;
	}

	internal Clip BakePose( Clip clip, Clip idle = null, Clip relativeTo = null, System.Action<ClipBuilder> addEvents = null )
	{
		var builder = new ClipBuilder { Skeleton = _human, IsAdditive = relativeTo is not null };
		if ( clip.FrameCount > 1 ) builder.FrameRate = clip.FrameRate;
		if ( clip.IsAdditive && idle is null )
			throw new System.ArgumentException( "An additive gesture needs its held idle pose.", nameof( idle ) );

		var sourcePose = new Transform[_source.BoneCount];
		var humanPose = new Transform[_human.BoneCount];
		var frame = new Transform[_human.BoneCount];
		var hold = _human.Bones.First( b => b.Name == "hold_R" );
		var wrist = _human.Bones[hold.ParentIndex];
		var wristInHold = hold.Transform.PointToLocal( wrist.Transform.Position );
		var leftWrist = _human.Bones.First( b => b.Name == "hand_L" );
		var leftHold = _human.Bones.First( b => b.Name == "hold_L" );
		var leftWristInHold = leftHold.Transform.PointToLocal( leftWrist.Transform.Position );
		var leftTarget = _human.Bones.First( b => b.Name == "hand_L_to_R_ikrule" );

		for ( int i = 0; i < clip.FrameCount; i++ )
		{
			var cycle = i / (float)System.Math.Max( 1, clip.FrameCount - 1 );
			foreach ( var bone in _source.Bones )
			{
				var local = clip.GetLocalTransform( cycle, bone.Index );
				if ( clip.IsAdditive )
				{
					var held = idle.GetLocalTransform( 0, bone.Index );
					local = new Transform( held.Position + local.Position, held.Rotation * local.Rotation, held.Scale + local.Scale );
				}
				sourcePose[bone.Index] = bone.ParentIndex < 0 ? local : sourcePose[bone.ParentIndex].ToWorld( local );
			}

			// Locomotion owns the hips. Transfer the torso relative to the donor's hips,
			// while the hands and head retain the direction they aim in model space.
			var hips = sourcePose[_sourcePelvis].Rotation * _source.Bones[_sourcePelvis].Transform.Rotation.Inverse * _humanToSourceBind;
			foreach ( var bone in _human.Bones )
			{
				var parent = bone.ParentIndex < 0 ? Transform.Zero : humanPose[bone.ParentIndex];
				var local = bone.LocalTransform;
				var index = _sourceBones[bone.Index];
				if ( index >= 0 )
				{
					// Carry the change from the source bind frame into the human bind frame.
					// Keep the human's bone lengths and the local offsets of unmapped twist bones.
					var delta = sourcePose[index].Rotation * _source.Bones[index].Transform.Rotation.Inverse;
					var rotation = delta * _bindFrames[bone.Index];
					if ( !_fullBody && bone.Name == "spine_0" )
						rotation = hips.Inverse * rotation;
					else if ( !_fullBody && bone.Name == "spine_1" )
						rotation = Rotation.Slerp( hips.Inverse, Rotation.Identity, 0.5f ) * rotation;
					rotation *= bone.Transform.Rotation;
					var child = _limbChild[bone.Index];
					if ( child >= 0 )
					{
						// Follow the animated segment direction while preserving the length of the target bone.
						var direction = sourcePose[_sourceBones[child]].Position - sourcePose[index].Position;
						rotation = Rotation.FromToRotation( rotation * _human.Bones[child].LocalTransform.Position.Normal, direction.Normal ) * rotation;
					}
					local = local.WithRotation( parent.Rotation.Inverse * rotation );
					if ( _fullBody && index == _sourcePelvis ) local = local.WithPosition( parent.PointToLocal( sourcePose[index].Position ) );
				}
				if ( bone.Index == hold.Index )
				{
					// Wrist-mounted world models use the opposite roll axis.
					// Carry that frame with the source wrist while keeping the human wrist as its pivot.
					var rotation = sourcePose[_sourceBones[wrist.Index]].Rotation * Rotation.FromRoll( 180 );
					var grip = new Transform( parent.Position - rotation * wristInHold, rotation );
					if ( _weaponBone >= 0 )
					{
						// Bone-merged weapons follow the animated weapon bone relative to the wrist.
						var anchor = sourcePose[_weaponBone];
						grip = anchor.WithPosition( parent.Position + anchor.Position - sourcePose[_sourceBones[wrist.Index]].Position );
					}
					local = parent.ToLocal( grip );
				}
				if ( _leftHandWeapon && bone.Index == leftHold.Index )
				{
					// Dual-pistol models skin the second pistol directly to the donor's left wrist.
					var rotation = sourcePose[_sourceBones[leftWrist.Index]].Rotation;
					local = parent.ToLocal( new Transform( parent.Position - rotation * leftWristInHold, rotation ) );
					if ( _leftWeaponBone >= 0 )
					{
						var anchor = sourcePose[_leftWeaponBone];
						local = parent.ToLocal( anchor.WithPosition( parent.Position + anchor.Position - sourcePose[_sourceBones[leftWrist.Index]].Position ) );
					}
				}
				frame[bone.Index] = local;
				humanPose[bone.Index] = parent.ToWorld( local );
			}
			// Preserve the authored distance between the hands even when the target rig has different arm lengths.
			var handOffset = sourcePose[_sourceBones[leftWrist.Index]].Position - sourcePose[_sourceBones[wrist.Index]].Position;
			var target = humanPose[leftWrist.Index].WithPosition( humanPose[wrist.Index].Position + handOffset );
			frame[leftTarget.Index] = humanPose[leftTarget.ParentIndex].ToLocal( target );
			if ( relativeTo is not null )
			{
				for ( int bone = 0; bone < frame.Length; bone++ )
				{
					var rest = relativeTo.GetLocalTransform( 0, bone );
					var value = frame[bone];
					frame[bone] = new Transform( value.Position - rest.Position, rest.Rotation.Inverse * value.Rotation, value.Scale - rest.Scale );
				}
			}
			builder.AddFrame( frame );
		}
		addEvents?.Invoke( builder );
		return builder.Create();
	}
}
