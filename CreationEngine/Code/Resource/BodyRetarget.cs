namespace CreationEngine;

/// <param name="Name">What it's called.</param>
/// <param name="Parent">Index of the bone it's attached to, or -1. Those come first.</param>
/// <param name="Rest">Where it is in the model while nothing is animated.</param>
public sealed record BodyBone( string Name, int Parent, Transform Rest );

/// <param name="Name">What it's called.</param>
/// <param name="FrameRate">Frames in a second.</param>
/// <param name="Frames">Where each bone is in the model.</param>
public sealed record BodyClip( string Name, float FrameRate, Transform[][] Frames )
{
	/// <summary>Whether it starts over once it ends.</summary>
	public bool IsLooping { get; init; }

	/// <summary>Whether it can be followed by itself, from its start.</summary>
	public bool IsRepeated { get; init; }
}

/// <summary>
/// How a game has its own bodies use a kind of weapon, in inches and facing forward.
/// </summary>
public sealed class BodySource
{
	public IReadOnlyList<BodyBone> Bones { get; init; }

	/// <summary>The bones that do what those of other bodies do, by the names of the latter.</summary>
	public IReadOnlyDictionary<string, string> Names { get; init; }

	/// <summary>The bones that the weapon is on, and the arrow that's on that, if there's one.</summary>
	public string Weapon { get; init; }
	public string Arrow { get; init; }

	/// <summary>Whether it's the left hand that holds it.</summary>
	public bool IsLeftHanded { get; init; }

	/// <summary>Whether the other hand is on it as well, wherever it gets close to it.</summary>
	public bool IsTwoHanded { get; init; }

	/// <summary>Which way it's long, from the bone that it's on.</summary>
	public Vector3 Along { get; init; } = Vector3.Left;

	/// <summary>
	/// Whether the whole body goes along with what's done, in which case it's kept to what one can do with its legs left
	/// where they are.
	/// </summary>
	public bool IsSwung { get; init; }

	/// <summary>
	/// Whether the chest is turned as far to the right as it can be while aiming ahead, so that the rest of the body has to
	/// turn along to aim any further that way.
	/// </summary>
	public bool IsSideways { get; init; }

	/// <summary>What's animated, starting with what's done while there's nothing else to do.</summary>
	public IReadOnlyList<BodyClip> Clips { get; init; }

	/// <summary>Which of those are for shooting and when things happen in them, or null if it isn't shot.</summary>
	public RangedAttack Timing { get; init; }
}

/// <summary>
/// What's animated on another body, and where that has what it holds.
/// </summary>
public sealed class RetargetedClip
{
	public string Name { get; init; }
	public float FrameRate { get; init; }
	public bool IsLooping { get; init; }
	public bool IsRepeated { get; init; }

	/// <summary>Each bone, from its parent, until there's a clip of it.</summary>
	public Transform[][] Frames { get; set; }

	/// <summary>Where the weapon is, from the hand that holds it.</summary>
	public Transform[] Weapon { get; init; }

	/// <summary>Where the arrow is, from the weapon and from the other hand, or null if there's none.</summary>
	public Transform[] ArrowOnWeapon { get; init; }
	public Transform[] ArrowInHand { get; init; }

	/// <summary>How much the other hand is kept on the weapon, or on its string.</summary>
	public float[] Contact { get; init; }

	public float Duration => (Weapon.Length - 1) / FrameRate;

	public static Transform Sample( Transform[] frames, float cycle )
	{
		float at = Math.Clamp( cycle, 0, 1 ) * (frames.Length - 1);
		int first = Math.Min( (int)at, frames.Length - 1 ), next = Math.Min( first + 1, frames.Length - 1 );
		return new Transform( Vector3.Lerp( frames[first].Position, frames[next].Position, at - first ), Rotation.Slerp( frames[first].Rotation, frames[next].Rotation, at - first ) );
	}

	public float ContactAt( float cycle )
	{
		float at = Math.Clamp( cycle, 0, 1 ) * (Contact.Length - 1);
		int first = Math.Min( (int)at, Contact.Length - 1 );
		return MathX.Lerp( Contact[first], Contact[Math.Min( first + 1, Contact.Length - 1 )], at - first );
	}
}

/// <summary>
/// Has a body do what another one does. Bones are turned as much as the other's are from where they rest, and keep their
/// own lengths, so the hand that doesn't hold the weapon is put back to where it is on that.
/// </summary>
public sealed class BodyRetarget
{
	public const string LeftHand = "hand_L", RightHand = "hand_R";

	/// <summary>How far away from a weapon a hand is that's still on it, and one that isn't anymore.</summary>
	const float GripDistance = 6, FreeDistance = 12;

	/// <summary>
	/// Where hips are turned, how far the chest can be turned from there, and how far it can bend, in degrees. The former
	/// is that of <see cref="BodyAnimator.Stance"/>.
	/// </summary>
	const float HipsYaw = -25, MaxTwist = 75, MaxBend = 60;

	/// <summary>How far heads can be turned from ahead.</summary>
	const float MaxLook = 60;

	/// <summary>What of the other hand is at the string, and what of it is around what's gripped.</summary>
	static readonly string[] pinch = ["finger_index_1", "finger_middle_1"];
	static readonly string[] fist = ["finger_middle_0", "finger_middle_1", "finger_middle_2", "finger_ring_0", "finger_ring_1", "finger_ring_2"];

	static readonly string[] spine = ["spine_0", "spine_1", "spine_2"];
	static readonly string[] fingers = ["thumb", "index", "middle", "ring", "pinky"];

	readonly BodySource source;
	readonly IReadOnlyList<BodyBone> target;
	readonly Dictionary<string, int> sourceIndex, targetIndex;

	/// <summary>The bone that each does what it does like, or -1.</summary>
	readonly int[] mapped;

	/// <summary>How each is turned in the bone that it does what it does like.</summary>
	readonly Rotation[] turned;

	readonly Transform[] restLocal;
	readonly float handScale;

	/// <summary>Whether each is on an arm, whether it's where that's attached to the chest, and whether it's the head or neck.</summary>
	readonly bool[] isArm, isShoulder, isHead;

	/// <summary>The hand that holds the weapon, and the side of the one that doesn't.</summary>
	readonly string hand, otherSide;

	public BodyRetarget( BodySource source, IReadOnlyList<BodyBone> target )
	{
		this.source = source;
		this.target = target;
		sourceIndex = source.Bones.Select( ( x, i ) => (x.Name, i) ).ToDictionary( x => x.Name, x => x.i, StringComparer.OrdinalIgnoreCase );
		targetIndex = target.Select( ( x, i ) => (x.Name, i) ).ToDictionary( x => x.Name, x => x.i );
		mapped = target.Select( x => source.Names.TryGetValue( x.Name, out var name ) ? sourceIndex.GetValueOrDefault( name, -1 ) : -1 ).ToArray();
		restLocal = target.Select( x => x.Parent < 0 ? x.Rest : target[x.Parent].Rest.ToLocal( x.Rest ) ).ToArray();

		var alignment = Align();
		turned = target.Select( ( x, i ) => mapped[i] < 0 ? Rotation.Identity : source.Bones[mapped[i]].Rest.Rotation.Inverse * alignment[i] * x.Rest.Rotation ).ToArray();
		handScale = Between( true, RightHand, "finger_middle_0_R" ).Length / Between( false, RightHand, "finger_middle_0_R" ).Length;

		(hand, otherSide) = source.IsLeftHanded ? (LeftHand, "R") : (RightHand, "L");
		isShoulder = target.Select( x => x.Name is "clavicle_L" or "clavicle_R" ).ToArray();
		isHead = target.Select( x => x.Name is "neck_0" or "head" ).ToArray();
		int left = targetIndex["arm_upper_L"], right = targetIndex["arm_upper_R"];
		isArm = target.Select( ( _, i ) => i == left || i == right || IsBelow( i, left ) || IsBelow( i, right ) ).ToArray();
	}

	/// <summary>The bones that are aligned, which is what can't be done without.</summary>
	static readonly string[] needed = spine.Concat( new[] { "L", "R" }.SelectMany( side =>
		new[] { $"clavicle_{side}", $"arm_upper_{side}", $"arm_lower_{side}", $"hand_{side}" }
			.Concat( fingers.SelectMany( finger => Enumerable.Range( 0, 3 ).Select( joint => $"finger_{finger}_{joint}_{side}" ) ) ) ) ).ToArray();

	/// <summary>Whether a skeleton has everything that's needed.</summary>
	public static bool Supports( IEnumerable<string> bones ) => bones.ToHashSet().IsSupersetOf( needed );

	Vector3 RestOf( bool isTarget, string bone ) => isTarget ? target[targetIndex[bone]].Rest.Position : source.Bones[sourceIndex[source.Names[bone]]].Rest.Position;
	Vector3 Between( bool isTarget, string from, string to ) => RestOf( isTarget, to ) - RestOf( isTarget, from );

	/// <summary>How each bone has to be turned to rest like the other body does.</summary>
	Rotation[] Align()
	{
		var result = new Rotation[target.Count];
		Array.Fill( result, Rotation.Identity );
		foreach ( var side in new[] { "L", "R" } )
		{
			Rotation Towards( Rotation turn, string from, string to ) => Rotation.FromToRotation( (turn * Between( true, from, to )).Normal, Between( false, from, to ).Normal ) * turn;
			void Set( string bone, Rotation turn ) => result[targetIndex[bone]] = turn;

			Set( $"clavicle_{side}", Towards( Rotation.Identity, $"clavicle_{side}", $"arm_upper_{side}" ) );
			Set( $"arm_upper_{side}", Towards( Rotation.Identity, $"arm_upper_{side}", $"arm_lower_{side}" ) );
			Set( $"arm_lower_{side}", Towards( Rotation.Identity, $"arm_lower_{side}", $"hand_{side}" ) );

			Rotation Palm( bool isTarget ) => Rotation.LookAt( Between( isTarget, $"hand_{side}", $"finger_middle_0_{side}" ), Between( isTarget, $"finger_pinky_0_{side}", $"finger_index_0_{side}" ) );
			var hand = Palm( false ) * Palm( true ).Inverse;
			Set( $"hand_{side}", hand );
			foreach ( var finger in fingers )
			{
				var turn = hand;
				for ( int joint = 0; joint < 3; joint++ )
				{
					if ( joint < 2 ) turn = Towards( turn, $"finger_{finger}_{joint}_{side}", $"finger_{finger}_{joint + 1}_{side}" );
					Set( $"finger_{finger}_{joint}_{side}", turn );
				}
			}
		}
		return result;
	}

	/// <param name="clip">What to have it do.</param>
	/// <param name="contact">How much the other hand is kept on the string some time into it, for those that have one.</param>
	public RetargetedClip Retarget( BodyClip clip, Func<float, float> contact )
	{
		int count = clip.Frames.Length, weaponBone = sourceIndex[source.Weapon], arrowBone = source.Arrow is null ? -1 : sourceIndex[source.Arrow];
		var result = new RetargetedClip
		{
			Name = clip.Name,
			FrameRate = clip.FrameRate,
			IsLooping = clip.IsLooping,
			IsRepeated = clip.IsRepeated,
			Frames = new Transform[count][],
			Weapon = new Transform[count],
			ArrowOnWeapon = arrowBone < 0 ? null : new Transform[count],
			ArrowInHand = arrowBone < 0 ? null : new Transform[count],
			Contact = clip.Frames.Select( ( x, i ) => arrowBone >= 0 ? contact( i / clip.FrameRate ) : source.IsTwoHanded ? GripOf( x ) : 0 ).ToArray()
		};

		for ( int i = 0; i < count; i++ )
		{
			var from = clip.Frames[i];
			var weapon = from[weaponBone];
			result.Weapon[i] = OnHand( hand, from, weapon );
			if ( arrowBone >= 0 )
			{
				result.ArrowInHand[i] = OnHand( $"hand_{otherSide}", from, from[arrowBone] );
				result.ArrowOnWeapon[i] = weapon.ToLocal( from[arrowBone] );
			}

			var pose = Pose( from );
			if ( result.Contact[i] > 0 )
				HoldOn( pose, from, weapon, result.Weapon[i], result.Contact[i] );
			Twist( pose, "L" );
			Twist( pose, "R" );
			result.Frames[i] = pose.Select( ( x, bone ) => target[bone].Parent < 0 ? x : pose[target[bone].Parent].ToLocal( x ) ).ToArray();
		}
		return result;
	}

	/// <summary>How much the other hand is on the weapon.</summary>
	float GripOf( Transform[] from )
	{
		Vector3 At( string bone ) => from[mapped[targetIndex[bone]]].Position;
		var palm = from[sourceIndex[source.Weapon]].PointToLocal( (At( $"hand_{otherSide}" ) + At( $"finger_middle_0_{otherSide}" )) / 2 );
		float away = (palm - source.Along * Vector3.Dot( palm, source.Along )).Length;
		return Ease( (FreeDistance - away) / (FreeDistance - GripDistance) );
	}

	public static float Ease( float amount )
	{
		amount = Math.Clamp( amount, 0, 1 );
		return amount * amount * (3 - 2 * amount);
	}

	/// <summary>Where something that's in the model is, from one of the hands.</summary>
	Transform OnHand( string hand, Transform[] from, Transform held )
	{
		int bone = targetIndex[hand];
		var local = from[mapped[bone]].ToLocal( held );
		return new Transform( turned[bone].Inverse * local.Position * handScale, turned[bone].Inverse * local.Rotation );
	}

	Transform[] Pose( Transform[] from )
	{
		var pose = new Transform[target.Count];
		// The hips stay as they are, so what they're turned by is up to all of the spine.
		int chest = targetIndex[spine[^1]];
		var fullTurn = from[mapped[chest]].Rotation * turned[chest] * target[chest].Rest.Rotation.Inverse;
		var (chestTurn, armTurn) = source.IsSwung ? Limit( fullTurn, HipsYaw, MaxTwist ) : (fullTurn, Rotation.Identity);
		var shoulderTurn = source.IsSwung ? chestTurn * fullTurn.Inverse : Rotation.Identity;
		for ( int i = 0; i < pose.Length; i++ )
		{
			var local = restLocal[i];
			pose[i] = target[i].Parent < 0 ? local : pose[target[i].Parent].ToWorld( local );
			int vertebra = Array.IndexOf( spine, target[i].Name );
			if ( vertebra >= 0 )
				pose[i].Rotation = Rotation.Slerp( Rotation.Identity, chestTurn, (vertebra + 1f) / spine.Length ) * target[i].Rest.Rotation;
			else if ( mapped[i] >= 0 )
				pose[i].Rotation = (isArm[i] ? armTurn : isShoulder[i] ? shoulderTurn : Rotation.Identity) * from[mapped[i]].Rotation * turned[i];
			if ( source.IsSwung && isHead[i] )
				pose[i].Rotation = Limit( pose[i].Rotation * target[i].Rest.Rotation.Inverse, 0, MaxLook ).Turn * target[i].Rest.Rotation;
		}
		return pose;
	}

	/// <summary>
	/// Keep the chest to what it can do by itself. Where it's turned to is slowed down the further it is, which hardly
	/// changes when it faces ahead. Arms go along with that, but still reach as far down as they did if it bends less.
	/// </summary>
	/// <param name="turn">How it's turned from how it rests.</param>
	/// <param name="middle">Where it can be turned as far to either side from.</param>
	/// <param name="max">How far that is.</param>
	/// <returns>How it's turned instead, and how arms are turned along with it.</returns>
	static (Rotation Turn, Rotation Arms) Limit( Rotation turn, float middle, float max )
	{
		static float Slow( float angle, float max ) => max * MathF.Tanh( angle / max );

		float yaw = MathX.DeltaDegrees( 0, 2 * MathF.Atan2( turn.z, turn.w ).RadianToDegree() );
		float newYaw = middle + Slow( MathX.DeltaDegrees( middle, yaw ), max );
		var bend = Rotation.FromYaw( yaw ).Inverse * turn;
		float angle = bend.Angle();
		var newBend = angle < 0.1f ? bend : Rotation.Slerp( Rotation.Identity, bend, Slow( angle, MaxBend ) / angle );
		return (Rotation.FromYaw( newYaw ) * newBend, Rotation.FromYaw( newYaw - yaw ));
	}

	/// <summary>
	/// Move the other hand to where the other body's has its fingers, from the weapon.
	/// </summary>
	void HoldOn( Transform[] pose, Transform[] from, Transform sourceWeapon, Transform weaponInHand, float amount )
	{
		var points = (source.Arrow is not null ? pinch : fist).Select( x => targetIndex[$"{x}_{otherSide}"] ).ToArray();
		Vector3 Middle( Func<int, Vector3> position ) => points.Aggregate( Vector3.Zero, ( sum, x ) => sum + position( x ) ) / points.Length;

		int upper = targetIndex[$"arm_upper_{otherSide}"], lower = targetIndex[$"arm_lower_{otherSide}"], hand = targetIndex[$"hand_{otherSide}"];
		var weapon = pose[targetIndex[this.hand]].ToWorld( weaponInHand );
		var held = weapon.PointToWorld( sourceWeapon.PointToLocal( Middle( x => from[mapped[x]].Position ) ) );
		var rotation = weapon.Rotation * sourceWeapon.Rotation.Inverse * from[mapped[hand]].Rotation * turned[hand];
		rotation = Rotation.Slerp( pose[hand].Rotation, rotation, amount );
		var offset = pose[hand].PointToLocal( Middle( x => pose[x].Position ) );
		var goal = Vector3.Lerp( pose[hand].Position, held - rotation * offset, amount );

		var old = pose.ToArray();
		Vector3 shoulder = old[upper].Position, elbow = old[lower].Position, wrist = old[hand].Position;
		float a = shoulder.Distance( elbow ), b = elbow.Distance( wrist );
		var reach = goal - shoulder;
		float length = Math.Clamp( reach.Length, MathF.Abs( a - b ) + 0.1f, a + b - 0.1f );
		var ahead = reach.Normal;
		var bend = elbow - shoulder;
		bend = (bend - ahead * Vector3.Dot( bend, ahead )).Normal;
		float along = (a * a - b * b + length * length) / (2 * length);
		var newElbow = shoulder + ahead * along + bend * MathF.Sqrt( MathF.Max( a * a - along * along, 0 ) );
		var newWrist = shoulder + ahead * length;

		var upperTurn = Rotation.FromToRotation( (elbow - shoulder).Normal, (newElbow - shoulder).Normal );
		var lowerTurn = Rotation.FromToRotation( (upperTurn * (wrist - elbow)).Normal, (newWrist - newElbow).Normal ) * upperTurn;
		pose[upper].Rotation = upperTurn * old[upper].Rotation;
		pose[lower] = new Transform( newElbow, lowerTurn * old[lower].Rotation );
		pose[hand] = new Transform( newWrist, rotation );

		// Everything else on the arm goes along with what it's on.
		for ( int i = 0; i < pose.Length; i++ )
		{
			if ( i != upper && i != lower && i != hand && IsBelow( i, upper ) )
				pose[i] = pose[target[i].Parent].ToWorld( old[target[i].Parent].ToLocal( old[i] ) );
		}
	}

	bool IsBelow( int bone, int ancestor )
	{
		for ( int parent = target[bone].Parent; parent >= 0; parent = target[parent].Parent )
		{
			if ( parent == ancestor ) return true;
		}
		return false;
	}

	/// <summary>Turn the middle of the forearm half as far as the hand is turned around it.</summary>
	void Twist( Transform[] pose, string side )
	{
		if ( !targetIndex.TryGetValue( $"arm_lower_{side}_twist1", out int twist ) )
			return;
		int lower = targetIndex[$"arm_lower_{side}"], hand = targetIndex[$"hand_{side}"];
		var turn = pose[lower].ToLocal( pose[hand] ).Rotation * restLocal[hand].Rotation.Inverse;
		var axis = restLocal[hand].Position.Normal;
		float around = turn.x * axis.x + turn.y * axis.y + turn.z * axis.z;
		float angle = 2 * MathF.Atan2( around, turn.w ).RadianToDegree();
		if ( angle > 180 ) angle -= 360;
		if ( angle < -180 ) angle += 360;
		pose[twist].Rotation = pose[lower].Rotation * Rotation.FromAxis( axis, angle / 2 ) * restLocal[twist].Rotation;
	}
}
