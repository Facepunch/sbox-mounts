using System;

namespace EvolutionEngine;

/// <summary>
/// Turns poses of the game's characters into those of a player's body. Bones turn as they do in the game but keep their own lengths,
/// so this suits all bodies that have the engine's usual bones. Places are in the space of the body's model.
/// </summary>
internal sealed class MeleeBody
{
	/// <param name="Joint">What the bone follows.</param>
	/// <param name="Next">The joint after it, for limbs. Those can rest at another angle than in the game.</param>
	readonly record struct Link( string Bone, string Parent, MeleeJoint Joint, MeleeJoint? Next = null, string NextBone = null );

	/// <summary>Parents come before their children.</summary>
	static readonly Link[] Links =
	[
		new( "pelvis", null, MeleeJoint.Hips ),
		new( "spine_0", "pelvis", MeleeJoint.Spine1 ),
		new( "spine_1", "spine_0", MeleeJoint.Spine3 ),
		new( "spine_2", "spine_1", MeleeJoint.Spine5 ),
		new( "neck_0", "spine_2", MeleeJoint.Neck ),
		new( "head", "neck_0", MeleeJoint.Head ),
		new( "clavicle_R", "spine_2", MeleeJoint.ShoulderR ),
		new( "arm_upper_R", "clavicle_R", MeleeJoint.UpperArmR, MeleeJoint.LowerArmR, "arm_lower_R" ),
		new( "arm_lower_R", "arm_upper_R", MeleeJoint.LowerArmR, MeleeJoint.HandR, "hand_R" ),
		new( "hand_R", "arm_lower_R", MeleeJoint.HandR ),
		new( "clavicle_L", "spine_2", MeleeJoint.ShoulderL ),
		new( "arm_upper_L", "clavicle_L", MeleeJoint.UpperArmL, MeleeJoint.LowerArmL, "arm_lower_L" ),
		new( "arm_lower_L", "arm_upper_L", MeleeJoint.LowerArmL, MeleeJoint.HandL, "hand_L" ),
		new( "hand_L", "arm_lower_L", MeleeJoint.HandL ),
		new( "leg_upper_R", "pelvis", MeleeJoint.UpperLegR, MeleeJoint.LowerLegR, "leg_lower_R" ),
		new( "leg_lower_R", "leg_upper_R", MeleeJoint.LowerLegR, MeleeJoint.FootR, "ankle_R" ),
		new( "ankle_R", "leg_lower_R", MeleeJoint.FootR ),
		new( "ball_R", "ankle_R", MeleeJoint.ToesR ),
		new( "leg_upper_L", "pelvis", MeleeJoint.UpperLegL, MeleeJoint.LowerLegL, "leg_lower_L" ),
		new( "leg_lower_L", "leg_upper_L", MeleeJoint.LowerLegL, MeleeJoint.FootL, "ankle_L" ),
		new( "ankle_L", "leg_lower_L", MeleeJoint.FootL ),
		new( "ball_L", "ankle_L", MeleeJoint.ToesL )
	];

	public static readonly int HandR = Find( "hand_R" ), HandL = Find( "hand_L" );
	static readonly int Pelvis = Find( "pelvis" ), FootR = Find( "ankle_R" ), FootL = Find( "ankle_L" ), Torso = Find( "spine_2" ), Head = Find( "head" );

	static int Find( string bone ) => Array.FindIndex( Links, x => x.Bone == bone );

	public Model Model { get; }
	/// <summary>Whether the body has all bones. Other bodies keep their own animations.</summary>
	public bool IsUsable { get; }
	/// <summary>How tall the body is compared to the game's characters.</summary>
	public float Scale { get; }

	readonly BoneCollection.Bone[] _bones;
	readonly int[] _parents;
	readonly Transform[] _bind, _local;
	/// <summary>From the rotation of a joint in the game to that of the bone.</summary>
	readonly Rotation[] _offsets;
	readonly Transform[] _pose;
	readonly float _soles;

	public MeleeBody( Model model, Transform[] rest )
	{
		Model = model;
		_bones = Links.Select( x => model.Bones.GetBone( x.Bone ) ).ToArray();
		IsUsable = _bones.All( x => x is not null );
		if ( !IsUsable ) return;
		_parents = Links.Select( x => x.Parent is null ? -1 : Find( x.Parent ) ).ToArray();
		_bind = Links.Select( x => model.GetBoneTransform( x.Bone ).WithScale( 1 ) ).ToArray();
		_local = _bind.Select( ( x, i ) => _parents[i] < 0 ? x : _bind[_parents[i]].ToLocal( x ) ).ToArray();
		_pose = new Transform[Links.Length];
		_offsets = new Rotation[Links.Length];
		for ( int i = 0; i < Links.Length; i++ )
		{
			var link = Links[i];
			var bone = _bind[i].Rotation;
			if ( link.Next is { } next )
			{
				var own = _bind[Find( link.NextBone )].Position - _bind[i].Position;
				var game = rest[(int)next].Position - rest[(int)link.Joint].Position;
				bone = Rotation.FromToRotation( own.Normal, game.Normal ) * bone;
			}
			_offsets[i] = rest[(int)link.Joint].Rotation.Inverse * bone;
		}
		Scale = _bind[Pelvis].Position.z / rest[(int)MeleeJoint.Hips].Position.z;
		_soles = MathF.Min( rest[(int)MeleeJoint.FootR].Position.z, rest[(int)MeleeJoint.FootL].Position.z ) * Scale - MathF.Min( _bind[FootR].Position.z, _bind[FootL].Position.z );
	}

	public int Count => Links.Length;
	public BoneCollection.Bone BoneAt( int index ) => _bones[index];
	public Transform this[int index] => _pose[index];
	public Transform RightHand => _pose[HandR];
	public Transform LeftHand => _pose[HandL];
	public Vector3 Chest => _pose[Torso].Position;
	/// <summary>The feet and the head, by the numbers that sweeps have for them.</summary>
	public Vector3 Limb( int limb ) => _pose[limb switch { 2 => FootR, 3 => FootL, _ => Head }].Position;
	/// <summary>How far the chest is turned from where it is when the body stands still.</summary>
	public Rotation ChestTurn => _pose[Torso].Rotation * _bind[Torso].Rotation.Inverse;

	/// <summary>Where the game holds the weapons, as the body will hold them.</summary>
	public Transform RightWeapon { get; private set; }
	public Transform LeftWeapon { get; private set; }

	/// <param name="joints">From a <see cref="MeleeClip"/>.</param>
	/// <param name="turn">From where the character faces to where the player looks.</param>
	/// <param name="lean">Turns the upper body up or down, in degrees.</param>
	/// <param name="rightGrip">The weapon's place in the right hand.</param>
	/// <param name="leftGrip">The same for the left hand, or null when it has no weapon of its own.</param>
	/// <param name="onHandle">Where the left hand is on the weapon of the right hand, or null when it does not hold it.</param>
	public void Pose( Transform[] joints, Rotation turn, float lean, Transform rightGrip, Transform? leftGrip, Vector3? onHandle )
	{
		var hips = joints[(int)MeleeJoint.Hips];
		var tilt = turn * Rotation.FromPitch( lean );
		for ( int i = 0; i < Links.Length; i++ )
		{
			var joint = joints[(int)Links[i].Joint];
			var rotation = (IsLeg( i ) ? turn : tilt) * joint.Rotation * _offsets[i];
			// Both sides hold their weapon the same way, so the direction of the weapon tells that of the hand.
			if ( i == HandR ) rotation = tilt * joints[(int)MeleeJoint.WeaponR].Rotation * rightGrip.Rotation.Inverse;
			if ( i == HandL && leftGrip is { } grip ) rotation = tilt * joints[(int)MeleeJoint.WeaponL].Rotation * grip.Rotation.Inverse;
			var position = _parents[i] < 0 ? turn * (hips.Position * Scale) : _pose[_parents[i]].PointToWorld( _local[i].Position );
			_pose[i] = new Transform( position, rotation );
		}

		// Legs can be longer or shorter than in the game. The lowest foot tells how far the body is from the ground.
		float lowest = MathF.Min( joints[(int)MeleeJoint.FootR].Position.z, joints[(int)MeleeJoint.FootL].Position.z ) * Scale - _soles;
		var shift = Vector3.Up * (lowest - MathF.Min( _pose[FootR].Position.z, _pose[FootL].Position.z ));
		for ( int i = 0; i < _pose.Length; i++ ) _pose[i].Position += shift;

		RightWeapon = _pose[HandR].ToWorld( rightGrip );
		if ( leftGrip is { } left ) LeftWeapon = _pose[HandL].ToWorld( left );
		else if ( onHandle is { } place ) Reach( HandL, RightWeapon.PointToWorld( place ) );
	}

	/// <summary>Whether a bone is above the hips.</summary>
	public static bool IsUpper( int index ) => !IsLeg( index );
	static bool IsLeg( int index ) => Links[index].Joint is MeleeJoint.Hips or >= MeleeJoint.UpperLegR;

	/// <summary>Bends an arm so that its hand gets to a point.</summary>
	void Reach( int hand, Vector3 target )
	{
		int lower = _parents[hand], upper = _parents[lower];
		Bend( ref _pose[upper], ref _pose[lower], ref _pose[hand], target );
	}

	static void Bend( ref Transform upper, ref Transform lower, ref Transform hand, Vector3 target )
	{
		var (a, b) = (lower.Position.Distance( upper.Position ), hand.Position.Distance( lower.Position ));
		var to = target - upper.Position;
		float length = Math.Clamp( to.Length, MathF.Abs( a - b ) + 0.1f, (a + b) * 0.999f );
		var direction = to.Normal;
		var side = lower.Position - upper.Position;
		side = (side - direction * Vector3.Dot( side, direction )).Normal;
		if ( side.Length < 0.5f ) side = Vector3.Down;
		float along = (a * a - b * b + length * length) / (2 * length);
		var elbow = upper.Position + direction * along + side * MathF.Sqrt( MathF.Max( a * a - along * along, 0 ) );
		var wrist = upper.Position + direction * length;
		upper.Rotation = Rotation.FromToRotation( (lower.Position - upper.Position).Normal, (elbow - upper.Position).Normal ) * upper.Rotation;
		lower.Rotation = Rotation.FromToRotation( (hand.Position - lower.Position).Normal, (wrist - elbow).Normal ) * lower.Rotation;
		lower.Position = elbow;
		hand.Position = wrist;
	}

	/// <summary>The left hand's version of something in the right hand.</summary>
	public Transform Mirror( Transform inRightHand ) => _bind[HandL].ToLocal( Flip( _bind[HandR].ToWorld( inRightHand ) ) );

	/// <summary>The mirror image on the other side of the body.</summary>
	public static Transform Flip( Transform place )
		=> new( place.Position.WithY( -place.Position.y ), new Rotation( -place.Rotation.x, place.Rotation.y, -place.Rotation.z, place.Rotation.w ) );
}
