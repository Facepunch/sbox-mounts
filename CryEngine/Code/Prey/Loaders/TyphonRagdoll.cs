using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Prey;

/// <summary>
/// The solid parts a dead Typhon falls with. They're fitted around its own vertices: from its middle outward, a part for
/// every so much of a limb or a strand, as few as will do.
/// </summary>
internal static class TyphonRagdoll
{
	const int Most = 18;

	sealed record Part( int Bone, Vector3 From, Vector3 To, float Radius )
	{
		public float Length => From.Distance( To );

		public bool Touches( Part other )
		{
			for ( int i = 0; i <= 4; i++ )
			{
				for ( int j = 0; j <= 4; j++ )
				{
					if ( Vector3.Lerp( From, To, i / 4f ).Distance( Vector3.Lerp( other.From, other.To, j / 4f ) ) < Radius + other.Radius )
						return true;
				}
			}
			return false;
		}
	}

	public static void Add( ModelBuilder builder, TyphonSource source )
	{
		var kind = source.Kind;
		if ( kind.Gait == Gait.Still || kind.Bursts )
		{
			// They leave no body
			float radius = kind.Radius * Space.Metre;
			builder.AddCollisionSphere( radius, Vector3.Up * radius );
			builder.WithMass( kind.Mass );
			return;
		}

		if ( kind.Rig.IsPerson && PersonRagdoll.Add( builder, source ) )
			return;

		var rig = source;
		var parts = Fit( source );
		var surface = Surface.FindByName( kind.Rig.IsRobot ? "metal" : "flesh" );
		var bodies = new Dictionary<int, int>();
		float volume = parts.Sum( Volume );
		foreach ( var part in parts )
		{
			var bind = rig.Bind[part.Bone];
			var body = builder.AddBody( 0, surface, rig.Names[part.Bone] );
			body.BindPose = bind;
			Vector3 from = bind.PointToLocal( part.From ), to = bind.PointToLocal( part.To );
			if ( part.Length < 1 )
				body.AddSphere( new Sphere( from, part.Radius ) );
			else
				body.AddCapsule( new Capsule( from, to, part.Radius ) );
			// Nothing so light that what hangs on it would shake it
			body.SetMass( Math.Max( kind.Mass * Volume( part ) / volume, kind.Mass * 0.025f ) );
			body.SetDamping( 0.3f, 2f );
			bodies[part.Bone] = bodies.Count;
		}

		var joined = new HashSet<(int, int)>();
		foreach ( var part in parts )
		{
			int parent = rig.Parents[part.Bone];
			while ( parent >= 0 && !bodies.ContainsKey( parent ) )
				parent = rig.Parents[parent];
			if ( parent < 0 )
			{
				// What starts beside the body rather than from it hangs on the first part
				if ( part == parts[0] )
					continue;
				parent = parts[0].Bone;
			}

			int body = bodies[part.Bone], other = bodies[parent];
			var along = (part.To - part.From).Normal;
			if ( along.IsNearZeroLength )
				along = Vector3.Up;
			var side = MathF.Abs( along.z ) < 0.9f ? Vector3.Up : Vector3.Forward;
			side = (side - along * side.Dot( along )).Normal;
			var frame = new Transform( rig.Bind[part.Bone].Position, Rotation.LookAt( side, along ) );
			builder.AddBallJoint( body, other, rig.Bind[part.Bone].ToLocal( frame ), rig.Bind[parent].ToLocal( frame ) )
				.WithSwingLimit( 45 ).WithTwistLimit( -20, 20 );
			joined.Add( (Math.Min( body, other ), Math.Max( body, other )) );
		}

		// Parts that touch at rest would push each other away
		for ( int i = 0; i < parts.Count; i++ )
		{
			for ( int j = i + 1; j < parts.Count; j++ )
			{
				if ( !joined.Contains( (i, j) ) && parts[i].Touches( parts[j] ) )
					builder.AddCollisionExclusion( i, j );
			}
		}
	}

	static float Volume( Part part ) => part.Radius * part.Radius * (part.Length + part.Radius * 1.33f);

	static List<Part> Fit( TyphonSource source )
	{
		var rig = source;
		int count = rig.Names.Length;
		var own = new List<Vector3>[count];
		for ( int i = 0; i < count; i++ )
			own[i] = new List<Vector3>();
		foreach ( var part in source.Lods[^1].Where( x => x.Choice == 0 ) )
		{
			foreach ( var vertex in part.Vertices )
			{
				int bone = vertex.Bones.r, weight = vertex.Weights.r;
				if ( vertex.Weights.g > weight )
					(bone, weight) = (vertex.Bones.g, vertex.Weights.g);
				if ( vertex.Weights.b > weight )
					(bone, weight) = (vertex.Bones.b, vertex.Weights.b);
				if ( vertex.Weights.a > weight )
					bone = vertex.Bones.a;
				own[bone].Add( vertex.Position );
			}
		}

		// How much hangs on each bone, with all that's further out, and how far out that goes
		var below = own.Select( x => x.Count ).ToArray();
		var reach = new float[count];
		for ( int i = count - 1; i > 0; i-- )
		{
			int parent = rig.Parents[i];
			if ( parent < 0 )
				continue;
			below[parent] += below[i];
			reach[parent] = MathF.Max( reach[parent], reach[i] + rig.Bind[i].Position.Distance( rig.Bind[parent].Position ) );
		}

		int total = below.Max(), first = 0;
		// The middle of it all: the furthest in that has something of its own
		for ( int i = 0; i < count; i++ )
		{
			if ( below[i] > total * 0.7f )
				first = i;
		}

		// A part begins wherever it's far enough from where the last one did
		float size = source.Bounds.Size.Length;
		for ( float least = size * 0.11f; ; least *= 1.2f )
		{
			var chosen = new HashSet<int> { first };
			for ( int i = 0; i < count; i++ )
			{
				if ( i == first || below[i] < total * 0.012f || reach[i] < least * 0.6f || Within( rig, first, i ) )
					continue;
				int last = rig.Parents[i];
				while ( last >= 0 && !chosen.Contains( last ) )
					last = rig.Parents[last];
				var from = rig.Bind[last < 0 ? first : last].Position;
				if ( rig.Bind[i].Position.Distance( from ) >= least )
					chosen.Add( i );
			}

			// Whatever hangs on none of them would stay up there as the rest falls, so the middle is further in then
			while ( rig.Parents[first] >= 0 && Loose( rig, chosen, own ) )
			{
				chosen.Remove( first );
				first = rig.Parents[first];
				chosen.Add( first );
			}

			var parts = Around( source, chosen, own, first );
			if ( parts.Count <= Most )
				return parts;
		}
	}

	/// <summary>Whether something is on a bone that none of the chosen ones carry.</summary>
	static bool Loose( TyphonSource rig, HashSet<int> chosen, List<Vector3>[] own )
	{
		for ( int i = 0; i < own.Length; i++ )
		{
			int owner = own[i].Count > 0 ? i : -1;
			while ( owner >= 0 && !chosen.Contains( owner ) )
				owner = rig.Parents[owner];
			if ( own[i].Count > 0 && owner < 0 )
				return true;
		}
		return false;
	}

	/// <summary>Whether this bone is further in than the middle.</summary>
	static bool Within( TyphonSource rig, int middle, int bone )
	{
		for ( int i = middle; i >= 0; i = rig.Parents[i] )
		{
			if ( i == bone )
				return true;
		}
		return false;
	}

	static List<Part> Around( TyphonSource source, HashSet<int> chosen, List<Vector3>[] own, int first )
	{
		var rig = source;
		var points = chosen.ToDictionary( x => x, _ => new List<Vector3>() );
		for ( int i = 0; i < own.Length; i++ )
		{
			int owner = i;
			while ( owner >= 0 && !chosen.Contains( owner ) )
				owner = rig.Parents[owner];
			points[owner < 0 ? first : owner].AddRange( own[i] );
		}

		var parts = new List<Part>();
		foreach ( int bone in chosen.OrderBy( x => x == first ? -1 : x ) )
		{
			var list = points[bone];
			if ( Capsule( bone, rig.Bind[bone].Position, list, bone == first, source.Bounds.Size.Length ) is { } part )
				parts.Add( part );
		}

		if ( parts.Count == 0 || parts[0].Bone != first )
			parts.Insert( 0, new Part( first, rig.Bind[first].Position, rig.Bind[first].Position, source.Bounds.Size.Length * 0.06f ) );
		return parts;
	}

	static Part Capsule( int bone, Vector3 start, List<Vector3> points, bool middle, float size )
	{
		if ( points.Count < 10 )
			return null;

		var centre = Vector3.Zero;
		foreach ( var point in points )
			centre += point / points.Count;
		float smallest = size * 0.012f, largest = size * 0.12f;
		if ( middle )
		{
			float near = points.Select( x => x.Distance( centre ) ).Order().ElementAt( points.Count * 45 / 100 );
			return new Part( bone, centre, centre, Math.Clamp( near, smallest * 2, largest ) );
		}

		var along = (centre - start).Normal;
		if ( along.IsNearZeroLength )
			return null;
		var lengths = points.Select( x => (x - start).Dot( along ) ).Order().ToArray();
		float length = lengths[lengths.Length * 95 / 100];
		if ( length < size * 0.03f )
			return null;
		var across = points.Select( x => (x - start - along * (x - start).Dot( along )).Length ).Order().ToArray();
		float radius = Math.Min( Math.Clamp( across[across.Length * 4 / 10] * 0.9f, smallest, largest ), length * 0.45f );
		return new Part( bone, start + along * radius, start + along * (length - radius), radius );
	}
}
