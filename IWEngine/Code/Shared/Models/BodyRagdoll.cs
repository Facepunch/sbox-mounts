
namespace IWEngine;

/// <summary>Gives a character physics bodies for its limbs, joined so that they bend the way people do.</summary>
static class BodyRagdoll
{
	/// <summary>How far a joint goes, in degrees. Hinges turn around the bone's own Z axis, where bending is negative and straight is zero.</summary>
	/// <param name="Rest">Where the limb points in the middle of its reach, for the left side, or null for how it's modelled.</param>
	record struct Joint( bool Hinge, float Swing, float MinTwist, float MaxTwist, Vector3? Rest = null );
	record struct Part( string Bone, string Parent, float Mass, bool Flat, Joint Joint );

	static Joint Ball( float swing, float twist, Vector3? rest = null ) => new( false, swing, -twist, twist, rest );
	static Joint Hinge( float min, float max ) => new( true, 0, min, max );

	/// <summary>Of a person, with parents before their children. Everyone in the game has these bones.</summary>
	static Part[] Parts =>
	[
		new( "j_mainroot", null, 14, true, default ),
		new( "j_spine4", "j_mainroot", 24, true, Ball( 30, 30 ) ),
		new( "j_head", "j_spine4", 5, false, Ball( 40, 45 ) ),
		.. Pair( "j_shoulder", "j_spine4", 3, false, Ball( 75, 45, new( 0.6f, 0.5f, -0.5f ) ) ),
		.. Pair( "j_elbow", "j_shoulder", 2, false, Hinge( -130, -3 ) ),
		.. Pair( "j_wrist", "j_elbow", 1, false, Ball( 40, 30 ) ),
		.. Pair( "j_hip", "j_mainroot", 8, false, Ball( 50, 25, new( 0.4f, 0.12f, -0.9f ) ) ),
		.. Pair( "j_knee", "j_hip", 5, false, Hinge( -130, -3 ) ),
		.. Pair( "j_ankle", "j_knee", 2, true, Ball( 25, 15 ) )
	];

	static Part[] Pair( string bone, string parent, float mass, bool flat, Joint joint ) => new[] { "_le", "_ri" }
		.Select( side => new Part( bone + side, parent is "j_spine4" or "j_mainroot" ? parent : parent + side, mass, flat, joint ) ).ToArray();

	/// <summary>What the same bones are called in the oldest of the games. All but the first three come after "bip01 l" or "bip01 r".</summary>
	static (string New, string Old)[] OldNames => [("j_mainroot", "pelvis"), ("j_spine4", "spine2"), ("j_head", "head"), ("j_shoulder", "upperarm"), ("j_elbow", "forearm"), ("j_wrist", "hand"), ("j_hip", "thigh"), ("j_knee", "calf"), ("j_ankle", "foot")];
	const string OldStart = "bip01 ", OldRight = "bip01 r ";

	static string OldNameOf( string bone )
	{
		if ( bone is null ) return null;
		var side = bone.EndsWith( "_le" ) ? "l " : bone.EndsWith( "_ri" ) ? "r " : "";
		var start = side == "" ? bone : bone[..^3];
		return OldStart + side + OldNames.First( x => x.New == start ).Old;
	}

	/// <summary>How high a person's hips are, to tell how heavy bigger ones should be.</summary>
	const float UsualHips = 37;
	const float LinearDamping = 0.1f, AngularDamping = 0.8f;
	const float ThinnestLimb = 1.2f, UnknownLimb = 6;
	/// <summary>The size of a head that is a model of its own, by the length of its bone.</summary>
	const float HeadWidth = 0.6f;

	/// <summary>The other way around for joints: from the solver's axes, with twist around Z, to a limb along X.</summary>
	static Rotation AlongLimb => Rotation.LookAt( Vector3.Up, Vector3.Forward );

	/// <returns>False if it doesn't have the bones for it.</returns>
	public static bool AddTo( ModelBuilder builder, BoneAt[] bones, IReadOnlyDictionary<string, BBox> limbs, Func<string, bool> gone = null )
	{
		var places = bones.ToDictionary( x => x.Name, x => x.Place, StringComparer.OrdinalIgnoreCase );
		var parts = Parts;
		if ( places.ContainsKey( OldNameOf( parts[0].Bone ) ) ) parts = parts.Select( x => x with { Bone = OldNameOf( x.Bone ), Parent = OldNameOf( x.Parent ) } ).ToArray();
		if ( parts.Any( x => !places.ContainsKey( x.Bone ) ) ) return false;
		var all = parts;
		if ( gone is not null ) parts = parts.Where( x => !gone( x.Bone ) ).ToArray();

		float weight = MathF.Pow( places[all[0].Bone].Position.z / UsualHips, 2 );
		var surface = Surface.FindByName( "flesh" );
		for ( int i = 0; i < parts.Length; i++ )
		{
			var part = parts[i];
			var place = places[part.Bone];
			var body = builder.AddBody( part.Mass * weight, surface, part.Bone ).SetBindPose( place ).SetDamping( LinearDamping, AngularDamping );
			AddShape( body, limbs.TryGetValue( part.Bone, out var box ) ? box : part.Bone == "j_head" ? HeadBox( places ) : BBox.FromPositionAndSize( 0, UnknownLimb ), part.Flat );
			if ( part.Parent is null ) continue;

			int parent = Array.FindIndex( parts, x => x.Bone == part.Parent );
			var joint = part.Joint;
			var next = all.FirstOrDefault( x => x.Parent == part.Bone ).Bone;
			var frame = new Transform( Vector3.Zero, joint.Hinge ? Rotation.Identity : AlongLimb );
			var anchor = place.ToWorld( frame );
			if ( joint.Rest is { } rest )
			{
				if ( part.Bone.EndsWith( "_ri" ) || part.Bone.StartsWith( OldRight ) ) rest.y = -rest.y;
				anchor.Rotation = Rotation.FromToRotation( (places[next].Position - place.Position).Normal, rest.Normal ) * anchor.Rotation;
			}
			anchor = places[part.Parent].ToLocal( anchor );
			if ( joint.Hinge )
			{
				// The solver counts from how it's modelled, which can be bent already
				float bend = Bend( places[part.Parent].Position, place, places[next].Position );
				builder.AddHingeJoint( parent, i, anchor, frame, false ).WithTwistLimit( joint.MinTwist - bend, joint.MaxTwist - bend );
			}
			else builder.AddBallJoint( parent, i, anchor, frame, false ).WithSwingLimit( joint.Swing ).WithTwistLimit( joint.MinTwist, joint.MaxTwist );
		}
		builder.WithMass( parts.Sum( x => x.Mass ) * weight );
		return true;
	}

	static float Bend( Vector3 start, Transform joint, Vector3 end )
	{
		var axis = joint.Rotation.Up;
		var before = (joint.Position - start).SubtractDirection( axis );
		var after = (end - joint.Position).SubtractDirection( axis );
		return MathF.Atan2( before.Cross( after ).Dot( axis ), before.Dot( after ) ).RadianToDegree();
	}

	static BBox HeadBox( Dictionary<string, Transform> places )
	{
		float length = places.TryGetValue( "j_head_end", out var end ) ? end.Position.Distance( places["j_head"].Position ) : 6;
		float width = length * HeadWidth;
		return new( new Vector3( -1, -width, -width ), new Vector3( length * 1.2f, width, width ) );
	}

	static void AddShape( PhysicsBodyBuilder body, BBox box, bool flat )
	{
		var half = Vector3.Max( box.Size / 2, ThinnestLimb );
		if ( flat )
		{
			body.AddBox( half, new Transform( box.Center ) );
			return;
		}
		var axis = half.x >= half.y && half.x >= half.z ? Vector3.Forward : half.y >= half.z ? Vector3.Left : Vector3.Up;
		float length = half.Dot( axis );
		float radius = MathF.Min( (half.x + half.y + half.z - length) / 2, length * 0.95f );
		body.AddCapsule( new Capsule( box.Center - axis * (length - radius), box.Center + axis * (length - radius), radius ) );
	}
}
