namespace CreationEngine.Formats;

/// <summary>
/// Has the right hand take hold of what it's animated with. The game's own hands go through some of it, or around it
/// without touching it.
/// </summary>
public sealed class SkyrimGrip
{
	public const string Hand = "NPC R Hand [RHnd]", Held = "WEAPON";

	const int Fingers = 5, Joints = 3, Thumb = 0, Pinky = 4;
	const float TipLength = 1.7f;

	/// <summary>How far past being open fingers can go, and past a fist. Thumbs have nothing more to close around.</summary>
	const float MinCurl = -0.3f, MaxCurl = 1.6f, MaxThumbCurl = 1.15f;

	/// <summary>How far skin gives way.</summary>
	const float Softness = 0.15f;

	/// <summary>How much of the way that something is turned in the hand the wrist makes up for.</summary>
	const float WristTurn = 0.5f;

	/// <summary>How far from the tip of an arrow it's pinched, which is just before its nock.</summary>
	const float PinchedLength = 56;

	(float Curl, float ThumbCurl, Vector3 Middle)? pinch;

	readonly Transform[,] open = new Transform[Fingers, Joints], fist = new Transform[Fingers, Joints];

	/// <summary>The points of the hand itself, where the hand is.</summary>
	readonly Vector3[] palm;

	/// <summary>
	/// The points of each finger, and how much each of its joints moves them. They're where those joints are, and what's
	/// left of them is where the hand is.
	/// </summary>
	readonly FingerPoint[][] skin = new FingerPoint[Fingers][];

	sealed record FingerPoint( int Joint, Vector3 OnHand, float HandWeight, Vector3[] OnJoints, float[] Weights );

	/// <summary>How something long is held.</summary>
	/// <param name="Held">Where it is in the hand.</param>
	/// <param name="Fingers">The fingers around it.</param>
	/// <param name="Rotation">How it was turned in the hand to begin with.</param>
	public sealed record Shaft( Transform Held, Transform[,] Fingers, Rotation Rotation );

	/// <summary>The track that moves a bone, or -1.</summary>
	static int TrackOf( string[] bones, string name ) => Array.FindIndex( bones, x => string.Equals( x, name, StringComparison.OrdinalIgnoreCase ) );

	static string FingerBone( int finger, int joint ) => $"NPC R Finger{finger}{joint} [RF{finger}{joint}]";

	/// <param name="skeleton">The skeleton of the hand, which is open.</param>
	/// <param name="fistBones">The bones that each track of an animation of a fist moves.</param>
	/// <param name="fistFrame">What that looks like.</param>
	/// <param name="shapes">What the hand looks like, read with the skeleton.</param>
	public SkyrimGrip( NifSkeleton skeleton, string[] fistBones, BonePose[] fistFrame, IEnumerable<NifShape> shapes )
	{
		var joints = new int[Fingers, Joints];
		for ( int finger = 0; finger < Fingers; finger++ )
		{
			for ( int joint = 0; joint < Joints; joint++ )
			{
				int bone = joints[finger, joint] = skeleton.IndexOf( FingerBone( finger, joint ) );
				if ( bone < 0 )
					throw new InvalidDataException( "Hand has too few fingers." );
				open[finger, joint] = ToTransform( skeleton.Bones[skeleton.Bones[bone].Parent].World ).ToLocal( ToTransform( skeleton.Bones[bone].World ) );
				fist[finger, joint] = ToTransform( fistFrame[TrackOf( fistBones, FingerBone( finger, joint ) )] );
			}
		}

		int hand = skeleton.IndexOf( Hand );
		var handWorld = ToTransform( skeleton.Bones[hand].World );
		var palm = new List<Vector3>();
		var points = Enumerable.Range( 0, Fingers ).Select( _ => new List<FingerPoint>() ).ToArray();
		foreach ( var shape in shapes )
		{
			foreach ( var corners in Points( shape ) )
			{
				var position = corners.Aggregate( Vector3.Zero, ( sum, x ) => sum + shape.Positions[x] ) / corners.Length;
				var weights = corners.SelectMany( x => shape.Weights[x] ).GroupBy( x => x.Bone ).ToDictionary( x => x.Key, x => x.Sum( y => y.Weight ) / corners.Length );
				float most = weights.Values.Max();
				int heaviest = weights.First( x => x.Value == most ).Key;
				if ( heaviest == hand )
					palm.Add( handWorld.PointToLocal( position ) );
				for ( int finger = 0; finger < Fingers; finger++ )
				{
					int joint = Enumerable.Range( 0, Joints ).FirstOrDefault( x => joints[finger, x] == heaviest, -1 );
					if ( joint < 0 )
						continue;
					var amounts = Enumerable.Range( 0, Joints ).Select( x => weights.GetValueOrDefault( joints[finger, x] ) ).ToArray();
					var onJoints = Enumerable.Range( 0, Joints ).Select( x => ToTransform( skeleton.Bones[joints[finger, x]].World ).PointToLocal( position ) ).ToArray();
					points[finger].Add( new FingerPoint( joint, handWorld.PointToLocal( position ), 1 - amounts.Sum(), onJoints, amounts ) );
				}
			}
		}
		this.palm = palm.ToArray();
		for ( int finger = 0; finger < Fingers; finger++ )
			skin[finger] = points[finger].ToArray();
	}

	/// <summary>The corners of what makes up a shape, along with what's in between them.</summary>
	static IEnumerable<int[]> Points( NifShape shape )
	{
		var seen = new HashSet<(int, int)>();
		for ( int i = 0; i + 2 < shape.Indices.Length; i += 3 )
		{
			int a = shape.Indices[i], b = shape.Indices[i + 1], c = shape.Indices[i + 2];
			yield return [a, b, c];
			foreach ( var (from, to) in ((int, int)[])[(a, a), (b, b), (c, c), (a, b), (b, c), (c, a)] )
			{
				if ( seen.Add( (Math.Min( from, to ), Math.Max( from, to )) ) )
					yield return [from, to];
			}
		}
	}

	static Transform ToTransform( NifTransform t )
	{
		// The rotation whose axes these are.
		Vector3 x = t.X.Normal, y = t.Y.Normal, z = t.Z.Normal;
		var rotation = new Rotation(
			MathF.CopySign( MathF.Sqrt( MathF.Max( 1 + x.x - y.y - z.z, 0 ) ) / 2, y.z - z.y ),
			MathF.CopySign( MathF.Sqrt( MathF.Max( 1 - x.x + y.y - z.z, 0 ) ) / 2, z.x - x.z ),
			MathF.CopySign( MathF.Sqrt( MathF.Max( 1 - x.x - y.y + z.z, 0 ) ) / 2, x.y - y.x ),
			MathF.Sqrt( MathF.Max( 1 + x.x + y.y + z.z, 0 ) ) / 2 );
		return new Transform( t.Translation, rotation.Normal );
	}

	static Transform ToTransform( BonePose pose ) => new( pose.Position, new Rotation( pose.Rotation.x, pose.Rotation.y, pose.Rotation.z, pose.Rotation.w ) );

	static BonePose ToPose( Transform transform, BonePose old ) => old with
	{
		Position = transform.Position,
		Rotation = new Vector4( transform.Rotation.x, transform.Rotation.y, transform.Rotation.z, transform.Rotation.w )
	};

	/// <summary>
	/// Find out how to hold something long, or null if a frame isn't of a hand with something in it.
	/// </summary>
	/// <param name="bones">The bones that an animation's tracks move.</param>
	/// <param name="frame">A frame of it, in which it's held about like it should be.</param>
	/// <param name="shaft">What's held.</param>
	public Shaft FindShaft( string[] bones, BonePose[] frame, SkyrimShaft shaft )
	{
		const float MaxAngle = 15, MaxTilt = 24, TiltStep = 2, TiltWeight = 0.005f, MinDepth = 0.05f;
		const int MaxAttempts = 4;

		int track = TrackOf( bones, Held );
		if ( track < 0 || !TryReadFingers( bones, frame, out var fingers ) )
			return null;

		var authored = ToTransform( frame[track] );
		var axis = authored.Rotation * Vector3.Left;
		var normal = PalmNormal( fingers );
		var knuckles = (fingers[1, 0].Position - fingers[Pinky, 0].Position).Normal;

		// The index finger can't get around it unless it's about along the knuckles.
		float angle = Vector3.GetAngle( axis - normal * Vector3.Dot( axis, normal ), knuckles );
		var toKnuckles = Rotation.FromToRotation( (axis - normal * Vector3.Dot( axis, normal )).Normal, knuckles );
		authored.Rotation = Rotation.Slerp( Rotation.Identity, toKnuckles, MathF.Max( 1 - MaxAngle / MathF.Max( angle, MaxAngle ), 0 ) ) * authored.Rotation;
		axis = authored.Rotation * Vector3.Left;
		var flat = Rotation.FromToRotation( axis, (axis - normal * Vector3.Dot( axis, normal )).Normal );
		var across = Vector3.Cross( normal, flat * axis ).Normal;

		// It's turned about the middle of the fist, to where it's closest to the palm.
		float length = Vector3.Dot( (fingers[1, 0].Position + fingers[Pinky, 0].Position) / 2 - authored.Position, axis );
		var pivot = authored.Position + axis * length;
		Transform held = default;
		float best = float.MaxValue;
		for ( float tilt = -MaxTilt; tilt <= MaxTilt; tilt += TiltStep )
		{
			var rotation = Rotation.FromAxis( across, tilt ) * flat * authored.Rotation;
			var at = new Transform( pivot - rotation * (Vector3.Left * length + shaft.Middle), rotation );
			float depth = Clear( at, normal, shaft );
			if ( depth + MathF.Abs( tilt ) * TiltWeight < best )
				(best, held) = (depth + MathF.Abs( tilt ) * TiltWeight, at.WithPosition( at.Position + normal * depth ));
		}

		// Fingers can be in the way however they're held, as they start out close to it.
		var closed = new Transform[Fingers, Joints];
		for ( int attempt = 0; attempt < MaxAttempts; attempt++ )
		{
			float left = 0;
			for ( int finger = 0; finger < Fingers; finger++ )
			{
				var (curls, depth) = Close( finger, fingers, point => shaft.Distance( held.PointToLocal( point ) ) );
				left = MathF.Max( left, depth );
				for ( int joint = 0; joint < Joints; joint++ )
					closed[finger, joint] = Pose( finger, joint, fingers, curls[joint] );
			}
			if ( left < MinDepth || attempt == MaxAttempts - 1 )
				break;
			held = held.WithPosition( held.Position + normal * left );
		}
		return new Shaft( held, closed, authored.Rotation );
	}

	/// <summary>How far out of the palm something has to be moved not to go through it.</summary>
	float Clear( Transform held, Vector3 normal, SkyrimShaft shaft )
	{
		const float Min = -4, Max = 6;
		const int Steps = 12;

		float low = Min, high = Max;
		for ( int i = 0; i < Steps; i++ )
		{
			float depth = (low + high) / 2;
			var moved = held.WithPosition( held.Position + normal * depth );
			if ( palm.Any( x => shaft.Distance( moved.PointToLocal( x ) ) < -Softness && MathF.Abs( moved.PointToLocal( x ).y ) < SkyrimShaft.Reach ) )
				low = depth;
			else
				high = depth;
		}
		return high;
	}

	/// <summary>
	/// Close a finger around something, as far as it goes without going through it.
	/// </summary>
	/// <param name="finger">The finger.</param>
	/// <param name="fingers">Where all of them are.</param>
	/// <param name="distance">How far away from what's held a point is.</param>
	/// <returns>How far each joint is closed, and how far the finger still goes through it.</returns>
	(float[] Curls, float Depth) Close( int finger, Transform[,] fingers, Func<Vector3, float> distance )
	{
		const int Steps = 8, Refinements = 2;
		const float DepthWeight = 30, PalmWeight = 5, BendWeight = 0.6f, MaxGap = 3, MinPalmDistance = 1.2f;

		float max = finger == Thumb ? MaxThumbCurl : MaxCurl;
		var normal = PalmNormal( fingers );
		var points = skin[finger];
		var poses = new Transform[Joints];
		var gaps = new float[Joints];
		(float Score, float Depth) Try( float a, float b, float c )
		{
			poses[0] = Pose( finger, 0, fingers, a );
			poses[1] = poses[0].ToWorld( Pose( finger, 1, fingers, b ) );
			poses[2] = poses[1].ToWorld( Pose( finger, 2, fingers, c ) );
			Array.Fill( gaps, MaxGap );
			float depth = 0, inPalm = 0;
			foreach ( var point in points )
			{
				var position = point.OnHand * point.HandWeight;
				for ( int joint = 0; joint < Joints; joint++ )
				{
					if ( point.Weights[joint] > 0 )
						position += poses[joint].PointToWorld( point.OnJoints[joint] ) * point.Weights[joint];
				}
				float gap = distance( position );
				gaps[point.Joint] = MathF.Min( gaps[point.Joint], MathF.Max( gap, 0 ) );
				depth = MathF.Max( depth, -gap - Softness );
				// Nor do tips go into the palm.
				if ( point.Joint == Joints - 1 )
					inPalm = MathF.Max( inPalm, MinPalmDistance - Vector3.Dot( position - fingers[finger, 0].Position, normal ) );
			}
			return (gaps.Sum() + depth * DepthWeight + inPalm * PalmWeight + (MathF.Abs( a - b ) + MathF.Abs( b - c )) * BendWeight, depth);
		}

		float[] best = [0, 0, 0];
		float bestScore = float.MaxValue, bestDepth = 0, step = (max - MinCurl) / Steps;
		float[] low = [MinCurl, MinCurl, MinCurl], high = [max, max, max];
		for ( int pass = 0; pass <= Refinements; pass++ )
		{
			for ( float a = low[0]; a <= high[0]; a += step )
			{
				for ( float b = low[1]; b <= high[1]; b += step )
				{
					for ( float c = low[2]; c <= high[2]; c += step )
					{
						var (score, depth) = Try( a, b, c );
						if ( score < bestScore )
							(bestScore, bestDepth, best) = (score, depth, [a, b, c]);
					}
				}
			}
			for ( int joint = 0; joint < Joints; joint++ )
			{
				low[joint] = MathF.Max( best[joint] - step, MinCurl );
				high[joint] = MathF.Min( best[joint] + step, max );
			}
			step /= 4;
		}
		return (best, bestDepth);
	}

	/// <summary>
	/// Have a frame of an animation hold something long.
	/// </summary>
	/// <param name="bones">The bones that its tracks move.</param>
	/// <param name="frame">What it looks like.</param>
	/// <param name="shaft">How it's held.</param>
	public BonePose[] HoldShaft( string[] bones, BonePose[] frame, Shaft shaft )
	{
		int track = TrackOf( bones, Held ), hand = TrackOf( bones, Hand );
		if ( track < 0 || hand < 0 || !TryReadFingers( bones, frame, out _ ) )
			return frame;

		// It's turned back and forth in the hand by the game, which the wrist can't do all of.
		var turn = ToTransform( frame[track] ).Rotation * shaft.Rotation.Inverse;
		var wrist = ToTransform( frame[hand] );
		var result = frame.ToArray();
		result[hand] = ToPose( wrist.WithRotation( wrist.Rotation * Rotation.Slerp( Rotation.Identity, turn, WristTurn ) ), frame[hand] );
		result[track] = ToPose( shaft.Held, frame[track] );
		for ( int finger = 0; finger < Fingers; finger++ )
		{
			for ( int joint = 0; joint < Joints; joint++ )
			{
				int bone = TrackOf( bones, FingerBone( finger, joint ) );
				result[bone] = ToPose( shaft.Fingers[finger, joint], frame[bone] );
			}
		}
		return result;
	}

	/// <summary>
	/// Have a frame of an animation pinch an arrow by its end.
	/// </summary>
	/// <param name="bones">The bones that its tracks move.</param>
	/// <param name="frame">What it looks like.</param>
	/// <param name="amount">How much of a hold it has.</param>
	public BonePose[] HoldArrow( string[] bones, BonePose[] frame, float amount )
	{
		int track = TrackOf( bones, Held );
		if ( amount <= 0 || track < 0 || !TryReadFingers( bones, frame, out var fingers ) )
			return frame;

		pinch ??= FindPinch( fingers );
		var (curl, thumbCurl, middle) = pinch.Value;

		var held = ToTransform( frame[track] );
		var pinched = held.Position + held.Rotation * Vector3.Right * PinchedLength;
		var result = frame.ToArray();
		result[track] = ToPose( held.WithPosition( held.Position + (middle - pinched) * amount ), frame[track] );
		for ( int finger = 0; finger < Fingers; finger++ )
		{
			for ( int joint = 0; joint < Joints; joint++ )
			{
				int bone = TrackOf( bones, FingerBone( finger, joint ) );
				var from = fingers[finger, joint];
				var to = Pose( finger, joint, fingers, finger == Thumb ? thumbCurl : curl );
				result[bone] = ToPose( from.WithRotation( Rotation.Slerp( from.Rotation, to.Rotation, amount ) ), frame[bone] );
			}
		}
		return result;
	}

	/// <summary>How far the fingers and the thumb are closed to hold something thin between their tips, and where that is.</summary>
	(float Curl, float ThumbCurl, Vector3 Middle) FindPinch( Transform[,] fingers )
	{
		const float Gap = 1.9f, Step = 0.05f, NaturalCurl = 0.5f, CurlWeight = 0.5f;

		(float, float, Vector3) best = default;
		float bestScore = float.MaxValue;
		for ( float curl = 0; curl <= 1; curl += Step )
		{
			Vector3 TipOf( int finger, float amount ) => Positions( [Pose( finger, 0, fingers, amount ), Pose( finger, 1, fingers, amount ), Pose( finger, 2, fingers, amount )] )[3];

			var tips = (TipOf( 1, curl ) + TipOf( 2, curl )) / 2;
			for ( float thumbCurl = MinCurl; thumbCurl <= MaxThumbCurl; thumbCurl += Step )
			{
				var thumb = TipOf( Thumb, thumbCurl );
				float score = MathF.Abs( tips.Distance( thumb ) - Gap ) + MathF.Abs( curl - NaturalCurl ) * CurlWeight;
				if ( score < bestScore )
					(bestScore, best) = (score, (curl, thumbCurl, (tips + thumb) / 2));
			}
		}
		return best;
	}

	static bool TryReadFingers( string[] bones, BonePose[] frame, out Transform[,] fingers )
	{
		fingers = new Transform[Fingers, Joints];
		for ( int finger = 0; finger < Fingers; finger++ )
		{
			for ( int joint = 0; joint < Joints; joint++ )
			{
				int track = TrackOf( bones, FingerBone( finger, joint ) );
				if ( track < 0 )
					return false;
				fingers[finger, joint] = ToTransform( frame[track] );
			}
		}
		return true;
	}

	/// <summary>The way that the palm faces.</summary>
	Vector3 PalmNormal( Transform[,] fingers )
	{
		Vector3 index = fingers[1, 0].Position, pinky = fingers[Pinky, 0].Position;
		var normal = Vector3.Cross( index, pinky ).Normal;

		// Fists close on that side.
		var middle = Positions( [fist[2, 0], fist[2, 1], fist[2, 2]] );
		return Vector3.Dot( middle[2] - middle[0], normal ) < 0 ? -normal : normal;
	}

	/// <summary>Where a finger's joints are, along with its tip.</summary>
	static Vector3[] Positions( Transform[] joints )
	{
		var first = joints[0];
		var second = first.ToWorld( joints[1] );
		var third = second.ToWorld( joints[2] );
		return [first.Position, second.Position, third.Position, third.Position + (third.Position - second.Position).Normal * TipLength];
	}

	/// <summary>Where a joint is, from an open hand at zero to a fist at one.</summary>
	Transform Pose( int finger, int joint, Transform[,] fingers, float curl ) =>
		fingers[finger, joint].WithRotation( Rotation.Slerp( open[finger, joint].Rotation, fist[finger, joint].Rotation, curl, clamp: false ) );
}
