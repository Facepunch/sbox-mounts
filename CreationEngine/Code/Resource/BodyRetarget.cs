namespace CreationEngine;

/// <param name="Name">What it's called.</param>
/// <param name="Parent">Index of the bone it's attached to, or -1. Those come first.</param>
/// <param name="Rest">Where it is in the model while nothing is animated.</param>
public sealed record BodyBone( string Name, int Parent, Transform Rest );

/// <param name="FrameRate">Frames in a second.</param>
/// <param name="Frames">Where each bone is in the model.</param>
public sealed record BodyClip( float FrameRate, Transform[][] Frames );

/// <summary>
/// How a game has its own bodies shoot bows, in inches and facing forward.
/// </summary>
public sealed class BodySource
{
	public IReadOnlyList<BodyBone> Bones { get; init; }

	/// <summary>The bones that do what those of other bodies do, by the names of the latter.</summary>
	public IReadOnlyDictionary<string, string> Names { get; init; }

	/// <summary>The bones that the bow and the arrow are on.</summary>
	public string Bow { get; init; }
	public string Arrow { get; init; }

	public BodyClip Idle { get; init; }
	public BodyClip Draw { get; init; }
	public BodyClip Hold { get; init; }
	public BodyClip Release { get; init; }

	/// <summary>When things happen in those.</summary>
	public RangedAttack Timing { get; init; }
}

/// <summary>
/// What's animated on another body, and where that has what it holds.
/// </summary>
public sealed class RetargetedClip
{
	public float FrameRate { get; init; }

	/// <summary>Each bone, from its parent.</summary>
	public Transform[][] Frames { get; init; }

	/// <summary>Where the bow is, from the left hand.</summary>
	public Transform[] Bow { get; init; }

	/// <summary>Where the arrow is, from the bow and from the right hand.</summary>
	public Transform[] ArrowOnBow { get; init; }
	public Transform[] ArrowInHand { get; init; }

	/// <summary>How much the right hand is kept on the string.</summary>
	public float[] Contact { get; init; }

	public float Duration => (Frames.Length - 1) / FrameRate;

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
/// own lengths, so the hand at the string is put back to where that is.
/// </summary>
public sealed class BodyRetarget
{
	const string LeftHand = "hand_L", RightHand = "hand_R";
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
	/// <param name="contact">How much the right hand is kept on the string, some time into it.</param>
	public RetargetedClip Retarget( BodyClip clip, Func<float, float> contact )
	{
		int count = clip.Frames.Length;
		var result = new RetargetedClip
		{
			FrameRate = clip.FrameRate,
			Frames = new Transform[count][],
			Bow = new Transform[count],
			ArrowOnBow = new Transform[count],
			ArrowInHand = new Transform[count],
			Contact = Enumerable.Range( 0, count ).Select( x => contact( x / clip.FrameRate ) ).ToArray()
		};

		for ( int i = 0; i < count; i++ )
		{
			var from = clip.Frames[i];
			var bow = from[sourceIndex[source.Bow]];
			var arrow = from[sourceIndex[source.Arrow]];
			result.Bow[i] = OnHand( LeftHand, from, bow );
			result.ArrowInHand[i] = OnHand( RightHand, from, arrow );
			result.ArrowOnBow[i] = bow.ToLocal( arrow );

			var pose = Pose( from );
			if ( result.Contact[i] > 0 )
				HoldString( pose, from, bow, result.Bow[i], result.Contact[i] );
			Twist( pose, "L" );
			Twist( pose, "R" );
			result.Frames[i] = pose.Select( ( x, bone ) => target[bone].Parent < 0 ? x : pose[target[bone].Parent].ToLocal( x ) ).ToArray();
		}
		return result;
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
		var chestTurn = from[mapped[chest]].Rotation * turned[chest] * target[chest].Rest.Rotation.Inverse;
		for ( int i = 0; i < pose.Length; i++ )
		{
			var local = restLocal[i];
			pose[i] = target[i].Parent < 0 ? local : pose[target[i].Parent].ToWorld( local );
			int vertebra = Array.IndexOf( spine, target[i].Name );
			if ( vertebra >= 0 )
				pose[i].Rotation = Rotation.Slerp( Rotation.Identity, chestTurn, (vertebra + 1f) / spine.Length ) * target[i].Rest.Rotation;
			else if ( mapped[i] >= 0 )
				pose[i].Rotation = from[mapped[i]].Rotation * turned[i];
		}
		return pose;
	}

	/// <summary>
	/// Move the right hand to where the other body's has its fingers, from the bow.
	/// </summary>
	void HoldString( Transform[] pose, Transform[] from, Transform sourceBow, Transform bowInHand, float amount )
	{
		Vector3 SourcePoint( string bone ) => from[mapped[targetIndex[bone]]].Position;
		Vector3 TargetPoint( string bone ) => pose[targetIndex[bone]].Position;

		int upper = targetIndex["arm_upper_R"], lower = targetIndex["arm_lower_R"], hand = targetIndex[RightHand];
		var bow = pose[targetIndex[LeftHand]].ToWorld( bowInHand );
		var pinch = bow.PointToWorld( sourceBow.PointToLocal( (SourcePoint( "finger_index_1_R" ) + SourcePoint( "finger_middle_1_R" )) / 2 ) );
		var rotation = bow.Rotation * sourceBow.Rotation.Inverse * from[mapped[hand]].Rotation * turned[hand];
		rotation = Rotation.Slerp( pose[hand].Rotation, rotation, amount );
		var offset = pose[hand].PointToLocal( (TargetPoint( "finger_index_1_R" ) + TargetPoint( "finger_middle_1_R" )) / 2 );
		var goal = Vector3.Lerp( pose[hand].Position, pinch - rotation * offset, amount );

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
