using System;

namespace EvolutionEngine;

/// <summary>
/// Gives the model of an enemy bodies and joints, so that it can lie around as a ragdoll. The game keeps its own in physics files,
/// so these follow from the vertices and the names of the bones, which are alike for everything that walks.
/// </summary>
internal static class NpcRagdoll
{
	/// <summary>How much harder joints are to turn for heavier and longer parts. Less than for the engine's human, which has fewer and lighter parts.</summary>
	const float Stiffness = 25;

	enum Kind { Torso, Limb, End }

	sealed class Part
	{
		public int Bone, Parent = -1, Body;
		public Kind Kind;
		public Transform Place;
		public List<Vector3> Points = [];
	}

	/// <param name="isMetal">Whether it is a robot.</param>
	public static void Add( ModelBuilder builder, NpcRig rig, NpcPiece weapon, bool isMetal )
	{
		var places = rig.BindPose.Select( NpcModelLoader.ToTransform ).ToArray();
		var groups = rig.HitboxPoints( weapon ).Select( x => (x.Bone, x.IsHead, Points: x.Points.Select( NpcModelLoader.ToWorld ).ToList()) ).ToList();
		var parts = Split( rig, places, groups );
		if ( parts.Count < 2 ) return;

		var shapes = new List<(Capsule? Capsule, Vector3[] Hull, float Length, float Weight)>();
		foreach ( var part in parts )
		{
			var points = part.Points.Select( x => part.Place.PointToLocal( x ) ).ToList();
			var limb = part.Kind == Kind.Limb ? ToCapsule( points, NextJoint( part ) ) : null;
			var hull = limb is null ? Shrink( points ) : null;
			var size = limb is { } round ? new( round.CenterA.Distance( round.CenterB ) + round.Radius * 2, round.Radius * 2, round.Radius * 2 ) : BBox.FromPoints( hull ).Size;
			// Less than by volume, because light parts that carry heavy ones shake.
			shapes.Add( (limb, hull, size.Length, MathF.Pow( size.x * size.y * size.z, 0.45f )) );
		}

		// About 90 kilograms for the size of a human.
		float height = HeightOf( groups ), total = 90 * MathF.Pow( height / 75, 2 ) * (isMetal ? 1.5f : 1), weight = shapes.Sum( x => x.Weight );
		var surface = Surface.FindByName( isMetal ? "metal" : "flesh" );
		for ( int i = 0; i < parts.Count; i++ )
		{
			var shape = shapes[i];
			float mass = total * shape.Weight / weight;
			var body = builder.AddBody( mass, surface, rig.Bones[parts[i].Bone].Name ).SetBindPose( parts[i].Place ).SetDamping( 0.1f, 1 );
			if ( shape.Capsule is { } capsule ) body.AddCapsule( capsule );
			else body.AddHull( shape.Hull );
			if ( parts[i].Parent >= 0 ) AddJoint( builder, rig, parts, parts[i], mass * shape.Length * Stiffness );
		}

		Vector3 NextJoint( Part part )
		{
			var next = parts.FirstOrDefault( x => x.Parent == part.Body );
			return next is null ? default : part.Place.PointToLocal( next.Place.Position );
		}
	}

	static float HeightOf( List<(int Bone, bool IsHead, List<Vector3> Points)> groups )
	{
		var size = BBox.FromPoints( groups.SelectMany( x => x.Points ) ).Size;
		return Math.Max( size.z, size.x );
	}

	/// <summary>Divides the vertices over the bones that get a body. The others move along with the closest one above them.</summary>
	static List<Part> Split( NpcRig rig, Transform[] places, List<(int Bone, bool IsHead, List<Vector3> Points)> groups )
	{
		var points = new List<Vector3>[rig.Bones.Count];
		foreach ( var group in groups ) (points[group.Bone] ??= []).AddRange( group.Points );
		int hip = rig.Bones.FindIndex( x => x.Name.StartsWith( "GAME_C1_HIP", StringComparison.OrdinalIgnoreCase ) );
		// A helmet that is fixed to the chest keeps the head still. Some heads only have vertices on the neck.
		int head = groups.Where( x => x.IsHead ).Select( x => x.Bone ).DefaultIfEmpty( -1 ).Min();
		if ( head >= 0 && !Has( head, "HEAD" ) && !Has( head, "NECK" ) ) head = -1;

		var kinds = new Kind?[rig.Bones.Count];
		for ( int i = 0; i < kinds.Length; i++ ) kinds[i] = i == hip ? Kind.Torso : i == head ? Kind.End : KindOf( rig.Bones[i].Name );

		// From the ends inwards, so that what is too small to be a body of its own is added to the next.
		float height = HeightOf( groups );
		var carries = new bool[kinds.Length];
		for ( int i = kinds.Length - 1; i > 0; i-- )
		{
			if ( i == hip ) continue;
			// What is above the hip still belongs to it.
			int parent = i < hip ? hip : rig.Bones[i].Parent;
			// Toes are part of a foot, but some feet are far from the last joint of the leg.
			bool isToe = Has( i, "LEG4" ) && places[i].Position.Distance( places[parent].Position ) < height * 0.09f;
			// A limb without vertices of its own still holds up what comes after it.
			bool isBody = kinds[i] is not null && !isToe && (carries[i] && kinds[i] == Kind.Limb || points[i] is { Count: >= 8 } some && Middle( some ) >= height * 0.02f);
			if ( isBody || carries[i] ) carries[parent] = true;
			if ( isBody )
			{
				if ( carries[i] && Has( i, "LEG3" ) ) kinds[i] = Kind.Limb;
				points[i] ??= [];
				continue;
			}
			kinds[i] = null;
			if ( points[i] is { } own ) (points[parent] ??= []).AddRange( own );
			points[i] = null;
		}
		if ( points[0] is { } rest && hip > 0 ) (points[hip] ??= []).AddRange( rest );

		var parts = new List<Part>();
		var parents = new Dictionary<int, Part>();
		for ( int i = 0; i < kinds.Length; i++ )
		{
			if ( kinds[i] is not { } kind || points[i] is not { } own || kind != Kind.Limb && own.Count < 8 ) continue;
			int above = rig.Bones[i].Parent;
			while ( above >= 0 && !parents.ContainsKey( above ) ) above = rig.Bones[above].Parent;
			// Everything has to hang from the first.
			if ( above < 0 && parts.Count > 0 ) above = parts[0].Bone;
			var part = parents[i] = new() { Bone = i, Parent = above < 0 ? -1 : parents[above].Body, Body = parts.Count, Kind = kind, Place = places[i], Points = own };
			parts.Add( part );
		}
		return parts;

		bool Has( int bone, string text ) => rig.Bones[bone].Name.Contains( text, StringComparison.OrdinalIgnoreCase );
	}

	static Kind? KindOf( string bone ) => bone.ToUpperInvariant().Split( '_' ).Last() switch
	{
		"SPINE2" => Kind.Torso,
		"ARM1" or "ARM2" or "LEG1" or "LEG2" => Kind.Limb,
		"ARM3" or "LEG3" or "LEG4" => Kind.End,
		"SARM1" or "SARM3" or "SARM5" or "SARM7" or "SARM10" or "TAIL1" or "TAIL3" => Kind.Limb,
		"SARM13" => Kind.End,
		_ => null
	};

	static float Middle( List<Vector3> points )
	{
		var size = BBox.FromPoints( points ).Size;
		return size.x + size.y + size.z - Math.Max( size.x, Math.Max( size.y, size.z ) ) - Math.Min( size.x, Math.Min( size.y, size.z ) );
	}

	/// <summary>A capsule from a joint to the next one. Clothes and armour make it no thicker than most of the limb is.</summary>
	/// <param name="next">In the space of the bone, or zero for the last part.</param>
	static Capsule? ToCapsule( List<Vector3> points, Vector3 next )
	{
		var end = next.Length > 0.5f ? next : BBox.FromPoints( points ).Center * 2;
		if ( end.Length < 0.5f ) return points.Count < 8 ? new( default, Vector3.Up * 0.1f, 0.5f ) : null;
		var direction = end.Normal;
		// More than this would touch the other leg.
		const float thickest = 0.23f;
		if ( points.Count < 8 ) return new( direction * end.Length * thickest, end - direction * end.Length * thickest, end.Length * thickest * 0.7f );
		var middle = BBox.FromPoints( points ).Center;
		middle -= direction * middle.Dot( direction );
		var distances = points.Select( x => (x - middle - direction * x.Dot( direction )).Length ).Order().ToList();
		float radius = Math.Min( distances[distances.Count / 2], end.Length * thickest );
		// The rest of the thickness is on one side, like that of a shoulder plate.
		middle *= 0.5f;
		return new( middle + direction * radius * 0.8f, middle + direction * Math.Max( end.Length - radius * 0.8f, radius * 0.8f + 0.1f ), radius );
	}

	/// <summary>
	/// The corners of a shape around the points. It leaves some room, because the skin of two parts overlaps where they meet, and
	/// ignores spikes and antennas. The engine makes nothing at all of too many points, so these are the furthest ones in some directions.
	/// </summary>
	static Vector3[] Shrink( List<Vector3> points )
	{
		const int directions = 32;
		var center = points.Aggregate( Vector3.Zero, ( x, y ) => x + y ) / points.Count;
		var most = points.OrderBy( x => x.Distance( center ) ).Take( Math.Max( points.Count * 9 / 10, 8 ) ).ToList();
		var corners = new HashSet<Vector3>();
		for ( int i = 0; i < directions; i++ )
		{
			// Spread evenly over a sphere.
			float z = 1 - (i + 0.5f) * 2 / directions, turn = i * 2.4f, flat = MathF.Sqrt( 1 - z * z );
			var direction = new Vector3( MathF.Cos( turn ) * flat, MathF.Sin( turn ) * flat, z );
			corners.Add( most.MaxBy( x => x.Dot( direction ) ) );
		}
		return corners.Select( x => center + (x - center) * 0.85f ).ToArray();
	}

	static void AddJoint( ModelBuilder builder, NpcRig rig, List<Part> parts, Part part, float torque )
	{
		var parent = parts[part.Parent];
		var name = rig.Bones[part.Bone].Name.ToUpperInvariant();
		var next = parts.FirstOrDefault( x => x.Parent == part.Body );
		var along = ((next?.Place.Position ?? (part.Points.Count > 0 ? BBox.FromPoints( part.Points ).Center : part.Place.Position)) - part.Place.Position).Normal;
		var before = (part.Place.Position - parent.Place.Position).Normal;
		if ( along.Length < 0.5f ) along = before.Length < 0.5f ? Vector3.Up : before;

		// Knees and elbows bend one way, which is the way they are bent already.
		if ( name.EndsWith( "ARM2" ) && !name.Contains( "SARM" ) || name.EndsWith( "LEG2" ) || name.EndsWith( "LEG3" ) && next is not null )
		{
			float bend = before.Angle( along );
			var axis = bend > 4 ? before.Cross( along ).Normal : name.Contains( "LEG" ) ? Vector3.Left : before.Cross( Vector3.Forward ).Normal;
			var (hinge1, hinge2) = Frames( Rotation.LookAt( axis.Cross( along ).Normal, axis ) );
			builder.AddHingeJoint( parent.Body, part.Body, hinge1, hinge2, false ).WithTwistLimit( -bend, Math.Max( 130 - bend, 20 ) ).WithTargetVelocity( default ).WithMaxTorque( torque );
			return;
		}

		var (swing, twist) = name.Split( '_' ).Last() switch
		{
			"ARM1" => (70f, 40f),
			"LEG1" => (55f, 25f),
			"ARM3" => (55f, 45f),
			"SPINE2" => (30f, 25f),
			"LEG3" or "LEG4" => (40f, 25f),
			var x when x.Contains( "SARM" ) || x.Contains( "TAIL" ) => (45f, 25f),
			_ => (35f, 30f)
		};
		var side = Math.Abs( along.Dot( Vector3.Forward ) ) > 0.9f ? Vector3.Up : Vector3.Forward;
		var (frame1, frame2) = Frames( Rotation.LookAt( side - along * side.Dot( along ), along ) );
		builder.AddBallJoint( parent.Body, part.Body, frame1, frame2, false ).WithSwingLimit( swing ).WithTwistLimit( -twist, twist ).WithTargetVelocity( default ).WithMaxTorque( torque );

		// Both are at the bone, as seen from either body.
		(Transform, Transform) Frames( Rotation rotation )
		{
			var place = new Transform( part.Place.Position, rotation );
			return (parent.Place.ToLocal( place ), part.Place.ToLocal( place ));
		}
	}
}
