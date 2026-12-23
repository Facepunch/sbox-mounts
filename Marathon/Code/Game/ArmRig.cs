using Marathon.Formats;

namespace Marathon.Game;

/// <summary>
/// Puts the runner's arms where a first-person clip says. The clip gives the hands relative to
/// the camera, the shoulders relative to the runner and every finger joint; the elbows aren't
/// stored, so they are solved from the bone lengths (in the game's own poses the solution lands
/// on the forearm's exact length).
/// </summary>
internal static class ArmRig
{
	internal const int LeftClavicle = 13, LeftUpper = 16, LeftFore = 20, LeftWrist = 22, LeftHand = 24;
	internal const int RightClavicle = 15, RightUpper = 18, RightFore = 21, RightWrist = 23, RightHand = 25;

	/// <summary>First-person clip slot -> runner bone, for slots 11 to 44: the finger joints.</summary>
	static readonly int[] FingerBones =
	{
		55, 49, 54, 48, 50, 61, 71, 56, 66, 76, 45, 57, 67, 51, 62, 72, 47,
		58, 68, 53, 63, 73, 60, 70, 78, 65, 75, 80, 59, 69, 77, 64, 74, 79,
	};

	internal const int SlotCount = 45;
	const int Camera = 1, RightHandSlot = 3, LeftHandSlot = 4;

	/// <summary>The slots of a clip at a frame, as transforms in metres.</summary>
	internal static void Read( TigerClip clip, float frame, Transform[] slots )
	{
		for ( int i = 0; i < SlotCount; i++ )
			slots[i] = new Transform( clip.PositionAt( i, frame ), clip.RotationAt( i, frame ) );
	}

	/// <summary>
	/// Whether a clip stores changes to a pose (positions along the camera's axes, turns about the
	/// joint's own) instead of a pose. A pose has its shoulders well over a metre above the
	/// runner's feet; a change starts from nothing.
	/// </summary>
	internal static bool IsAdditive( TigerClip clip ) => clip.PositionAt( 5, 0 ).Length < 0.5f;

	/// <summary>
	/// Builds the runner's bones in camera space (metres) from a pose. Bones that aren't part of
	/// the arms keep their rest pose under their parent.
	/// </summary>
	internal static void Solve( TigerSkeleton s, Transform[] slots, Transform[] bones )
	{
		var toCamera = new Transform( Vector3.Zero, slots[Camera].Rotation.Inverse );
		Transform FromRoot( int slot ) => toCamera.ToWorld( new Transform( slots[slot].Position - slots[Camera].Position, slots[slot].Rotation ) );

		for ( int i = 0; i < s.Count; i++ )
		{
			int p = s.Parent[i];
			var local = new Transform( s.LocalPosition[i], s.LocalRotation[i] );
			bones[i] = p >= 0 && p < i ? bones[p].ToWorld( local ) : local;
			switch ( i )
			{
				case LeftClavicle: bones[i] = FromRoot( 5 ); break;
				case RightClavicle: bones[i] = FromRoot( 7 ); break;
				case LeftUpper: Arm( s, bones, FromRoot( 6 ), LeftUpper, LeftFore, LeftWrist, LeftHand, slots[LeftHandSlot], slots[9] ); break;
				case RightUpper: Arm( s, bones, FromRoot( 8 ), RightUpper, RightFore, RightWrist, RightHand, slots[RightHandSlot], slots[10] ); break;
				case LeftFore or RightFore or LeftWrist or RightWrist or LeftHand or RightHand:
					bones[i] = solved[i]; break;
			}
			if ( fingerSlot[i] is int f ) bones[i] = bones[p].ToWorld( slots[f] );
			if ( twist.TryGetValue( i, out var t ) ) bones[i] = Twist( s, bones, i, t.Fore, t.Wrist, t.Share );
		}
	}

	/// <summary>Forearm bones that turn with the wrist: which forearm and wrist, and how much of the turn.</summary>
	static readonly Dictionary<int, (int Fore, int Wrist, float Share)> twist = new()
	{
		[35] = (LeftFore, LeftWrist, 0.5f),
		[38] = (LeftFore, LeftWrist, 1f),
		[41] = (RightFore, RightWrist, 0.5f),
		[44] = (RightFore, RightWrist, 1f),
	};

	static readonly int?[] fingerSlot = BuildFingerSlots();
	static readonly Transform[] solved = new Transform[256];

	static int?[] BuildFingerSlots()
	{
		var r = new int?[256];
		for ( int i = 0; i < FingerBones.Length; i++ ) r[FingerBones[i]] = 11 + i;
		return r;
	}

	static void Arm( TigerSkeleton s, Transform[] bones, Transform upper, int upperBone, int foreBone, int wristBone, int handBone, Transform hand, Transform wristInHand )
	{
		var wrist = hand.ToWorld( wristInHand );
		var toElbow = s.LocalPosition[foreBone];
		float upperLength = toElbow.Length, foreLength = s.LocalPosition[wristBone].Length;
		// The bones run along X, towards the elbow on the right arm and away from it on the left.
		float side = MathF.Sign( toElbow.x );

		var shoulder = upper.Position;
		var reach = wrist.Position - shoulder;
		float distance = Math.Clamp( reach.Length, MathF.Abs( upperLength - foreLength ) + 0.001f, upperLength + foreLength - 0.001f );
		var axis = reach.Normal;
		// Bend towards where the clip's own upper arm puts the elbow.
		var hint = upper.PointToWorld( toElbow ) - shoulder;
		var out_ = (hint - axis * Vector3.Dot( hint, axis )).Normal;
		float along = (upperLength * upperLength - foreLength * foreLength + distance * distance) / (2 * distance);
		float away = MathF.Sqrt( MathF.Max( 0, upperLength * upperLength - along * along ) );
		var elbow = shoulder + axis * along + out_ * away;

		var turn = Rotation.FromToRotation( hint.Normal, (elbow - shoulder).Normal );
		bones[upperBone] = new Transform( shoulder, turn * upper.Rotation );
		// The elbow hinges about the upper arm's Z.
		var hinge = bones[upperBone].Rotation * Vector3.Up;
		solved[foreBone] = new Transform( elbow, Rotation.LookAt( (wrist.Position - elbow).Normal * side, hinge ) );
		solved[wristBone] = wrist;
		solved[handBone] = hand;
	}

	static Transform Twist( TigerSkeleton s, Transform[] bones, int bone, int fore, int wrist, float share )
	{
		var rest = bones[fore].ToWorld( new Transform( s.LocalPosition[bone], s.LocalRotation[bone] ) );
		var wristRest = bones[fore].Rotation * s.LocalRotation[wrist];
		var turned = bones[fore].Rotation.Inverse * (bones[wrist].Rotation * wristRest.Inverse) * bones[fore].Rotation;
		float angle = 2 * MathF.Atan2( turned.x, turned.w );
		if ( angle > MathF.PI ) angle -= 2 * MathF.PI;
		if ( angle < -MathF.PI ) angle += 2 * MathF.PI;
		var about = Rotation.FromAxis( Vector3.Forward, (angle * share).RadianToDegree() );
		return new Transform( rest.Position, bones[fore].Rotation * about * s.LocalRotation[bone] );
	}
}
