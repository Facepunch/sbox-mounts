using System;

namespace FromSoftware;

/// <summary>
/// Lets human-shaped characters go limp. The game's own skeletons all name their bones alike, so the bodies
/// and joints follow from those.
/// </summary>
static class Ragdoll
{
	/// <summary>
	/// A body from one bone to the next, hanging off another. <paramref name="Width"/> is relative to its length, and
	/// <paramref name="Swing"/> and <paramref name="Twist"/> are how far it bends and turns, in degrees. The middle of that is
	/// <paramref name="Rest"/> away from how it stands. What only <paramref name="Folds"/> does so towards there, like a knee.
	/// </summary>
	readonly record struct Limb( string Bone, string End, string Parent, float Mass, float Width, float Swing, float Twist, Vector3 Rest = default, Vector3 Folds = default );

	/// <summary>How far knees and elbows go beyond being straight.</summary>
	const float Straight = 3;

	static IEnumerable<Limb> Limbs
	{
		get
		{
			yield return new( "Pelvis", "Spine1", null, 15, 0.55f, 0, 0 );
			yield return new( "Spine1", "Neck", "Pelvis", 25, 0.38f, 35, 25 );
			yield return new( "Head", null, "Spine1", 5, 0, 35, 40 );
			foreach ( var side in new[] { "L_", "R_" } )
			{
				yield return new( $"{side}Thigh", $"{side}Calf", "Pelvis", 9, 0.15f, 55, 15, Rest: Vector3.Forward * 0.7f );
				yield return new( $"{side}Calf", $"{side}Foot", $"{side}Thigh", 5, 0.12f, 130, 0, Folds: Vector3.Backward );
				yield return new( $"{side}UpperArm", $"{side}Forearm", "Spine1", 3, 0.16f, 75, 30, Rest: Vector3.Forward * 0.5f + Vector3.Down * 0.4f );
				yield return new( $"{side}Forearm", $"{side}Hand", $"{side}UpperArm", 2, 0.14f, 135, 0, Folds: Vector3.Forward );
			}
		}
	}

	/// <summary>How much of the way from the pelvis to the head goes up for someone who walks on two legs.</summary>
	const float Upright = 0.75f;

	/// <summary>Gives a model a body that can fall. People have joints as people do, and everything else those that its bones and its shape suggest.</summary>
	public static void Add( ModelBuilder builder, HavokSkeleton skeleton, IEnumerable<ModelVertex[]> meshes )
	{
		var limbs = Limbs.ToArray();
		var rest = CharacterRig.RestPose( skeleton );
		if ( limbs.Any( x => Find( x.Bone ) < 0 || x.End is not null && Find( x.End ) < 0 ) || (rest[Find( "Head" )].Position - rest[Find( "Pelvis" )].Position).Normal.z < Upright )
		{
			AddShaped( builder, skeleton, rest, meshes );
			return;
		}

		// The spine often hangs from the root like the pelvis does. All of it has to fall, not only the end that the arms are on
		var trunk = Find( "Spine1" );
		while ( skeleton.Parents[trunk] is >= 0 and var up && !IsOn( Find( "Pelvis" ), up ) ) trunk = up;

		// Wheels and cloth can hang from the root as well, and would stay in the air
		var bodies = limbs.Select( x => BodyOf( x.Bone ) ).ToArray();
		if ( Shapes.UsedBones( meshes ).Any( x => x < rest.Length && !bodies.Any( y => IsOn( x, y ) ) ) )
		{
			AddShaped( builder, skeleton, rest, meshes );
			return;
		}

		// Giants weigh more than people do
		var size = MathF.Max( 1, rest[Find( "Head" )].Position.z / UsualHead );
		var weight = MathF.Min( HeaviestMass / limbs.Sum( x => x.Mass ), size * size );
		var headSize = rest[Find( "Head" )].Position.Distance( rest[Find( "Spine1" )].Position ) * 0.3f;
		for ( var i = 0; i < limbs.Length; i++ )
		{
			var limb = limbs[i];
			var bone = BodyOf( limb.Bone );
			var pose = rest[bone];
			var end = limb.End is null ? pose.Position + Vector3.Up * headSize : rest[Find( limb.End )].Position;
			var length = pose.Position.Distance( end );
			var radius = MathF.Max( 1, limb.End is null ? headSize : length * limb.Width );

			// The round ends of a capsule stick out, so its middle is shorter than the bone
			var to = pose.PointToLocal( end );
			var inset = to.Normal * MathF.Min( radius, length * 0.45f );
			var body = builder.AddBody( limb.Mass * weight, boneName: skeleton.Names[bone] ).SetBindPose( pose ).SetDamping( 0.2f, 1.5f );
			if ( limb.End is null ) body.AddSphere( new Sphere( to, radius ) );
			else body.AddCapsule( new Capsule( inset, to - inset, radius ) );

			if ( limb.Parent is null ) continue;
			var parent = Array.FindIndex( limbs, x => x.Bone == limb.Parent );

			var before = rest[BodyOf( limb.Parent )];
			if ( limb.Folds != Vector3.Zero )
			{
				// Hinges turn about their Z axis, and count the other way around
				var along = (end - pose.Position).Normal;
				var hinge = new Transform( pose.Position, Rotation.LookAt( along, along.Cross( limb.Folds ).Normal ) );
				builder.AddHingeJoint( i, parent, pose.ToLocal( hinge ), before.ToLocal( hinge ), false ).WithTwistLimit( -limb.Swing, Straight );
				continue;
			}

			// Joints twist about their Z axis, which is along the limb
			var side = MathF.Abs( to.Normal.x ) < 0.9f ? Vector3.Forward : Vector3.Left;
			var joint = new Transform( Vector3.Zero, Rotation.LookAt( to.Normal.Cross( side ).Normal, to.Normal ) );
			var middle = pose.ToWorld( joint );
			if ( limb.Rest != Vector3.Zero ) middle.Rotation = Rotation.FromToRotation( middle.Rotation.Up, (middle.Rotation.Up + limb.Rest).Normal ) * middle.Rotation;
			builder.AddBallJoint( i, parent, joint, before.ToLocal( middle ), false ).WithSwingLimit( limb.Swing ).WithTwistLimit( -limb.Twist, limb.Twist );
		}

		builder.WithMass( limbs.Sum( x => x.Mass ) * weight );

		int BodyOf( string bone ) => bone == "Spine1" ? trunk : Find( bone );

		bool IsOn( int bone, int other )
		{
			while ( bone >= 0 && bone != other ) bone = skeleton.Parents[bone];
			return bone >= 0;
		}

		// L_Thigh for some, and L Thigh for others
		int Find( string bone ) => Array.FindIndex( skeleton.Names, x => x.Replace( ' ', '_' ) == bone );
	}

	/// <summary>A part of a body that is no person's: what follows a bone, as a capsule in the space of that bone.</summary>
	sealed class Part
	{
		public int Bone, Parent = -1;
		public Vector3 From, To;
		public float Radius;
		public float Volume => MathF.PI * Radius * Radius * (From.Distance( To ) + Radius * 4 / 3);
	}

	/// <summary>How many parts there are at most, how large one has to be for the whole of it, and how far joints bend and turn, in degrees.</summary>
	const int MostParts = 20;
	const float SmallestPart = 0.07f, ShapedSwing = 40, ShapedTwist = 20;

	/// <summary>What a person of 72 units weighs, and the most that anything does.</summary>
	const float UsualMass = 72, HeaviestMass = 3000;

	/// <summary>How high up the head of the tallest usual person is.</summary>
	const float UsualHead = 72;

	/// <summary>
	/// For everything with four legs, wings, tails or tentacles. Each bone that enough of the body follows becomes a part, and what is
	/// too small goes with the bone before it.
	/// </summary>
	static void AddShaped( ModelBuilder builder, HavokSkeleton skeleton, Transform[] rest, IEnumerable<ModelVertex[]> meshes )
	{
		var points = Shapes.PointsOf( rest.Length, meshes );
		var all = points.Where( x => x is not null ).SelectMany( x => x ).ToArray();
		if ( all.Length < 8 ) return;
		var whole = BBox.FromPoints( all ).Size.Length;

		// Fewer and larger ones until there are few enough
		var smallest = SmallestPart;
		List<Vector3>[] own;
		do
		{
			own = [.. points.Select( x => x?.ToList() )];
			for ( var i = rest.Length - 1; i > 0; i-- )
				if ( own[i] is { } some && skeleton.Parents[i] is >= 0 and var before && SpanOf( some ) < whole * smallest )
				{
					(own[before] ??= []).AddRange( some );
					own[i] = null;
				}

			smallest *= 1.25f;
		} while ( own.Count( x => x is not null ) > MostParts && smallest < 1 );

		var parts = new List<Part>();
		var partOf = new Dictionary<int, int>();
		for ( var i = 0; i < rest.Length; i++ )
		{
			if ( own[i] is not { Count: >= 4 } some ) continue;
			var part = Fit( [.. some.Select( x => rest[i].PointToLocal( x ) )] );
			part.Bone = i;
			for ( var up = skeleton.Parents[i]; up >= 0 && part.Parent < 0; up = skeleton.Parents[up] ) part.Parent = partOf.GetValueOrDefault( up, -1 );
			partOf[i] = parts.Count;
			parts.Add( part );
		}

		if ( parts.Count == 0 ) return;

		// It all hangs together, also where the bones that would connect it have nothing on them
		var trunk = Enumerable.Range( 0, parts.Count ).Where( x => parts[x].Parent < 0 ).MaxBy( x => parts[x].Volume );
		foreach ( var part in parts.Where( x => x.Parent < 0 && x != parts[trunk] ) ) part.Parent = trunk;

		// Parts that are in each other from the start would fly apart
		for ( var i = 0; i < parts.Count; i++ )
			for ( var j = i + 1; j < parts.Count; j++ )
			{
				var (a, b) = (parts[i], parts[j]);
				if ( a.Parent == j || b.Parent == i ) continue;
				var gap = Gap( rest[a.Bone].PointToWorld( a.From ), rest[a.Bone].PointToWorld( a.To ), rest[b.Bone].PointToWorld( b.From ), rest[b.Bone].PointToWorld( b.To ) );
				if ( gap >= a.Radius + b.Radius ) continue;
				var share = (gap / (a.Radius + b.Radius)).Clamp( 0.3f, 1 );
				(a.Radius, b.Radius) = (MathF.Max( 0.8f, a.Radius * share ), MathF.Max( 0.8f, b.Radius * share ));
			}

		var tallness = BBox.FromPoints( all ).Size.z / 72;
		var mass = MathF.Min( HeaviestMass, UsualMass * MathF.Max( 0.05f, tallness * tallness ) );
		var volume = parts.Sum( x => x.Volume );

		// The long tails of the largest would whip about for a long time
		var calm = (tallness / 2).Clamp( 1, 3.5f );
		foreach ( var part in parts )
		{
			var body = builder.AddBody( MathF.Max( 0.5f, mass * part.Volume / volume ), boneName: skeleton.Names[part.Bone] ).SetBindPose( rest[part.Bone] ).SetDamping( 0.2f * calm, 1.5f * calm );
			if ( part.From.Distance( part.To ) < 0.5f ) body.AddSphere( new Sphere( (part.From + part.To) / 2, part.Radius ) );
			else body.AddCapsule( new Capsule( part.From, part.To, part.Radius ) );
		}

		for ( var i = 0; i < parts.Count; i++ )
		{
			if ( parts[i].Parent is not (>= 0 and var parent) ) continue;
			var pose = rest[parts[i].Bone];
			var along = ((parts[i].From + parts[i].To) / 2) is { Length: > 0.1f } middle ? middle.Normal : Vector3.Forward;
			var side = MathF.Abs( along.x ) < 0.9f ? Vector3.Forward : Vector3.Left;
			var joint = new Transform( Vector3.Zero, Rotation.LookAt( along.Cross( side ).Normal, along ) );
			builder.AddBallJoint( i, parent, joint, rest[parts[parent].Bone].ToLocal( pose.ToWorld( joint ) ), false ).WithSwingLimit( ShapedSwing ).WithTwistLimit( -ShapedTwist, ShapedTwist );
		}

		builder.WithMass( mass );

		static float SpanOf( List<Vector3> points ) => points.Count < 4 ? 0 : BBox.FromPoints( points ).Size.Length;
	}

	/// <summary>The capsule along the longest side of some points. Spikes and single hairs do not count.</summary>
	static Part Fit( Vector3[] points )
	{
		var (low, high) = (Vector3.Zero, Vector3.Zero);
		for ( var axis = 0; axis < 3; axis++ )
		{
			var sorted = points.Select( x => x[axis] ).Order().ToArray();
			(low[axis], high[axis]) = (sorted[(int)(sorted.Length * 0.05f)], sorted[(int)((sorted.Length - 1) * 0.95f)]);
		}

		var (size, center) = (high - low, (high + low) / 2);
		var longest = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
		var radius = MathF.Max( 0.8f, (size.x + size.y + size.z - size[longest]) / 4 * 0.9f );
		var reach = Vector3.Zero;
		reach[longest] = MathF.Max( 0, size[longest] / 2 - radius );
		return new() { From = center - reach, To = center + reach, Radius = radius };
	}

	/// <summary>How far two lines are apart, closely enough.</summary>
	static float Gap( Vector3 a, Vector3 b, Vector3 c, Vector3 d )
	{
		var least = float.MaxValue;
		for ( var i = 0; i <= 8; i++ )
			for ( var j = 0; j <= 8; j++ ) least = MathF.Min( least, Vector3.Lerp( a, b, i / 8f ).Distance( Vector3.Lerp( c, d, j / 8f ) ) );
		return least;
	}
}
