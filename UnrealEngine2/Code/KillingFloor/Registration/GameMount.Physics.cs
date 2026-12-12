using Sandbox;
using System;
using System.Collections.Generic;

namespace UnrealEngine2.KillingFloor;

public sealed partial class GameMount
{
	/// <summary>
	/// One ragdoll body / hitbox: a capsule from <see cref="Bone"/> towards <see cref="End"/>, jointed to the nearest
	/// ancestor body. Killing Floor's characters and Zeds all share this "CHR_" biped core, whatever extra bones they carry.
	/// </summary>
	/// <remarks>
	/// <see cref="Bend"/> makes the joint a hinge, as the s&amp;box citizen's elbows and knees are: it folds one way only,
	/// up to that many degrees, forward for an elbow or back for a knee (<see cref="BendsBack"/>).
	/// <para><see cref="Lean"/> moves the centre of a ball joint's cone away from the bind pose, as the citizen's
	/// <c>anchor_angles</c> do, so the limb's natural rest is inside it (see <see cref="ConeLean"/>).</para>
	/// </remarks>
	readonly record struct BodyPart( string Bone, string End, float Radius, float Mass, string Hitbox, float Swing = 45, float Twist = 20, float Bend = 0, bool BendsBack = false, ConeLean Lean = ConeLean.None );

	/// <summary>Where a ball joint's cone is centred.</summary>
	enum ConeLean
	{
		/// <summary>On the bind pose.</summary>
		None,
		/// <summary>
		/// Tilted <see cref="AnkleLean"/> degrees toward pointed toes, as the citizen's ankle cone is. A cone around KF's
		/// flat-footed bind pose let the toes point down only 30 degrees, so feet stayed cocked up.
		/// </summary>
		Point,
	}

	/// <summary>
	/// How far an ankle's cone leans toward pointed toes, in degrees. With the feet's 35 degree swing, a foot points up
	/// to 50 degrees from flat and lifts up to 20, a real ankle's range.
	/// </summary>
	const float AnkleLean = 15;

	// Radii are fractions of the bone length, so they scale with each Zed's proportions.
	static readonly BodyPart[] Biped =
	[
		new( "CHR_Pelvis", "CHR_Spine2", 0.9f, 12, "pelvis", 20, 10 ),
		new( "CHR_Spine2", "CHR_Ribcage", 1.1f, 10, "stomach", 25, 15 ),
		new( "CHR_Ribcage", "CHR_Neck", 0.75f, 14, "chest", 20, 15 ),
		new( "CHR_Head", null, 0.55f, 5, "head", 40, 40 ),
		new( "CHR_LArmUpper", "CHR_LArmForeArm", 0.22f, 3, "left_upper_arm", 60, 19 ),
		new( "CHR_LArmForeArm", "CHR_LArmPalm", 0.2f, 2, "left_forearm", Bend: 140 ),
		new( "CHR_LArmPalm", null, 0.35f, 1, "left_hand", 40, 20 ),
		new( "CHR_RArmUpper", "CHR_RArmForeArm", 0.22f, 3, "right_upper_arm", 60, 19 ),
		new( "CHR_RArmForeArm", "CHR_RArmPalm", 0.2f, 2, "right_forearm", Bend: 140 ),
		new( "CHR_RArmPalm", null, 0.35f, 1, "right_hand", 40, 20 ),
		new( "CHR_LThigh", "CHR_LCalf", 0.2f, 6, "left_thigh", 75, 25 ),
		new( "CHR_LCalf", "CHR_LAnkle", 0.17f, 4, "left_calf", Bend: 120, BendsBack: true ),
		new( "CHR_LAnkle", "CHR_LToe1", 0.4f, 1, "left_foot", 35, 18, Lean: ConeLean.Point ),
		new( "CHR_RThigh", "CHR_RCalf", 0.2f, 6, "right_thigh", 75, 25 ),
		new( "CHR_RCalf", "CHR_RAnkle", 0.17f, 4, "right_calf", Bend: 120, BendsBack: true ),
		new( "CHR_RAnkle", "CHR_RToe1", 0.4f, 1, "right_foot", 35, 18, Lean: ConeLean.Point ),
	];

	private protected override void AddSkeletalPhysics( ModelBuilder builder, string path, string[] bones, Transform[] bindPose, int[] parents )
	{
		var index = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < bones.Length; i++ ) index.TryAdd( bones[i], i );
		// Only full character skeletons get a ragdoll. Weapons, gibs and props keep their plain models.
		if ( !index.ContainsKey( "CHR_Pelvis" ) || !index.ContainsKey( "CHR_Head" ) || !index.ContainsKey( "CHR_RThigh" ) ) return;

		var hitboxes = builder.AddHitboxSet();
		// Characters are flesh, as the engine's citizens are: shots spray blood and play flesh impacts, and the ragdoll
		// thuds like a body.
		var flesh = Surface.FindByName( "flesh" );
		var bodyOf = new Dictionary<int, int>();
		// Each body's bone, and the bone's direction (start to end) in its own space for the joint frame.
		var parts = new List<(BodyPart Part, int Bone, Vector3 Along)>();
		// Each body's capsule in model space, to find the bodies that overlap in the bind pose.
		var shapes = new List<Capsule>();
		foreach ( var part in Biped )
		{
			if ( !index.TryGetValue( part.Bone, out int bone ) ) continue;
			var start = bindPose[bone].Position;
			// Bones without a named end (head, hands) extend along their parent's direction by a scaled default.
			var end = part.End is not null && index.TryGetValue( part.End, out int endBone )
				? bindPose[endBone].Position
				: start + (start - bindPose[Math.Max( parents[bone], 0 )].Position).Normal * DefaultLength( part, bindPose, index );
			float length = MathF.Max( (end - start).Length, 1f );
			float radius = Math.Clamp( length * part.Radius, 1f, 14f );
			var pose = bindPose[bone];
			// Shrink the capsule's segment by its radius so it spans the bone rather than overshooting.
			var a = pose.PointToLocal( Vector3.Lerp( start, end, MathF.Min( radius / length, 0.45f ) ) );
			var b = pose.PointToLocal( Vector3.Lerp( end, start, MathF.Min( radius / length, 0.45f ) ) );
			var capsule = new Capsule( a, b, radius );

			var body = builder.AddBody( part.Mass, flesh, bones[bone] ).SetBindPose( pose ).SetDamping( 0.1f, 0.6f );
			body.AddCapsule( capsule );
			bodyOf[bone] = parts.Count;
			parts.Add( (part, bone, pose.Rotation.Inverse * (end - start).Normal) );
			shapes.Add( new Capsule( pose.PointToWorld( a ), pose.PointToWorld( b ), radius ) );
			var hitbox = hitboxes.AddCapsule( part.Hitbox, bones[bone], capsule );
			// The surface's name ("flesh"), as the citizen's hitboxes have: a trace doesn't resolve a resource path
			// ("surfaces/flesh.surface") and reports the default surface, so shots made no blood.
			if ( flesh is not null ) hitbox.WithSurface( flesh.ResourceName );
			// The Sandbox game doubles damage on hitboxes tagged "head".
			if ( part.Hitbox == "head" ) hitbox.AddTag( "head" );
		}

		// The character's forward, from its bind pose: left is the left hip's side, up runs from the pelvis to the neck.
		var left = (bindPose[index["CHR_LThigh"]].Position - bindPose[index["CHR_RThigh"]].Position).Normal;
		var up = index.TryGetValue( "CHR_Neck", out int neckBone ) ? (bindPose[neckBone].Position - bindPose[index["CHR_Pelvis"]].Position).Normal : Vector3.Up;
		var forward = Vector3.Cross( left, up ).Normal;

		// Every Zed gets loose arms, the Siren too. KF's own Siren_Trip ragdoll (KarmaData/KF_Characters_Trip.ka) locks her
		// arms and spine within a degree of the bind pose; welding them the same way left her arms stuck up in the air.
		var jointed = new HashSet<(int, int)>();
		for ( int i = 0; i < parts.Count; i++ )
		{
			var (part, bone, along) = parts[i];
			int ancestor = parents[bone];
			while ( ancestor >= 0 && !bodyOf.ContainsKey( ancestor ) ) ancestor = parents[ancestor];
			if ( ancestor < 0 ) continue;
			int parentBody = bodyOf[ancestor];
			jointed.Add( (Math.Min( i, parentBody ), Math.Max( i, parentBody )) );
			// The solver twists about the joint frame's Z axis (see the GoldSrc mount's NpcRagdoll), so the frame's Z
			// runs down the bone. Using the bone's own axes put the twist limit across the bone instead, and arms and
			// legs bent 90 degrees off: KF's CHR_ bones point down X.
			var frame = new Transform( Vector3.Zero, LimbRotation( along ) );
			var world = bindPose[bone].ToWorld( frame );
			var limbDir = bindPose[bone].Rotation * along;
			// The parent's frame is the cone's centre. Leaning it turns the cone away from the bind pose.
			var lean = part.Lean switch
			{
				ConeLean.Point => LeanToward( limbDir, (bindPose[bone].Position - bindPose[ancestor].Position).Normal, AnkleLean ),
				_ => Rotation.Identity,
			};
			var anchor = bindPose[ancestor].ToLocal( world.WithRotation( lean * world.Rotation ) );
			if ( part.Bend > 0 && HingeAxis( bindPose[bone].Rotation * along, part.BendsBack ? -forward : forward ) is { } axis )
			{
				// A hinge turns about its frame's Z: across the limb, square to the way it folds. Its angle is zero in
				// the bind pose, where KF's knees and elbows are already a little bent, and the solver counts folding
				// as negative. So the limit runs from the rest of the fold (Bend less the bind pose's) to just past
				// straight.
				var limb = bindPose[bone].Rotation * along;
				var upper = (bindPose[bone].Position - bindPose[ancestor].Position).Normal;
				float rest = MathF.Atan2( Vector3.Dot( Vector3.Cross( upper, limb ), axis ), Vector3.Dot( upper, limb ) ).RadianToDegree();
				var hinge = new Transform( Vector3.Zero, LimbRotation( bindPose[bone].Rotation.Inverse * axis ) );
				var hingeAnchor = bindPose[ancestor].ToLocal( bindPose[bone].ToWorld( hinge ) );
				builder.AddHingeJoint( i, parentBody, hinge, hingeAnchor, false ).WithTwistLimit( -(part.Bend - rest), rest + HingeStraighten );
			}
			else
				builder.AddBallJoint( i, parentBody, frame, anchor, false ).WithSwingLimit( part.Swing ).WithTwistLimit( -part.Twist, part.Twist );
		}

		// Joined bodies never collide. Others that already overlap in the bind pose (the pelvis and chest round the
		// stomach, a thigh and the stomach) would wedge against each other and lock the torso into one piece, so they
		// don't collide either. KF's ragdolls turn off all self-collision; the rest of these still
		// collide, so a forearm can't pass through a thigh.
		for ( int i = 0; i < shapes.Count; i++ )
			for ( int j = i + 1; j < shapes.Count; j++ )
				if ( !jointed.Contains( (i, j) ) && SegmentDistance( shapes[i].CenterA, shapes[i].CenterB, shapes[j].CenterA, shapes[j].CenterB ) < shapes[i].Radius + shapes[j].Radius + OverlapMargin )
					builder.AddCollisionExclusion( i, j );
	}

	/// <summary>How close two capsules may be in the bind pose, in inches, before they stop colliding.</summary>
	const float OverlapMargin = 1;

	/// <summary>
	/// A turn of <paramref name="degrees"/> about the axis that swings <paramref name="limb"/> toward
	/// <paramref name="toward"/>, never past it; identity when they're parallel.
	/// </summary>
	static Rotation LeanToward( Vector3 limb, Vector3 toward, float degrees )
	{
		var axis = Vector3.Cross( limb, toward );
		if ( axis.LengthSquared < 0.0001f ) return Rotation.Identity;
		float angle = MathF.Acos( Math.Clamp( Vector3.Dot( limb.Normal, toward.Normal ), -1f, 1f ) ).RadianToDegree();
		return Rotation.FromAxis( axis.Normal, MathF.Min( degrees, angle ) );
	}

	/// <summary>The shortest distance between segments <paramref name="p1"/>-<paramref name="q1"/> and <paramref name="p2"/>-<paramref name="q2"/>.</summary>
	static float SegmentDistance( Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2 )
	{
		// Ericson, Real-Time Collision Detection, 5.1.9.
		Vector3 d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
		float a = d1.LengthSquared, e = d2.LengthSquared, f = Vector3.Dot( d2, r );
		float s, t;
		if ( a < 1e-6f && e < 1e-6f ) return r.Length;
		if ( a < 1e-6f ) { s = 0; t = Math.Clamp( f / e, 0, 1 ); }
		else
		{
			float c = Vector3.Dot( d1, r );
			if ( e < 1e-6f ) { t = 0; s = Math.Clamp( -c / a, 0, 1 ); }
			else
			{
				float b = Vector3.Dot( d1, d2 ), denom = a * e - b * b;
				s = denom > 1e-6f ? Math.Clamp( (b * f - c * e) / denom, 0, 1 ) : 0;
				t = (b * s + f) / e;
				if ( t < 0 ) { t = 0; s = Math.Clamp( -c / a, 0, 1 ); }
				else if ( t > 1 ) { t = 1; s = Math.Clamp( (b - c) / a, 0, 1 ); }
			}
		}
		return ((p1 + d1 * s) - (p2 + d2 * t)).Length;
	}

	/// <summary>How far past straight an elbow or knee can go, in degrees.</summary>
	const float HingeStraighten = 5;

	/// <summary>
	/// The axis a limb (pointing <paramref name="limb"/>) folds about so it swings toward <paramref name="fold"/>, both in
	/// model space: by the right-hand rule, turning about it by a positive angle moves the limb toward the fold. Null
	/// when they're parallel.
	/// </summary>
	static Vector3? HingeAxis( Vector3 limb, Vector3 fold )
	{
		var axis = Vector3.Cross( limb, fold );
		return axis.LengthSquared < 0.01f ? null : axis.Normal;
	}

	/// <summary>A rotation whose Z axis is <paramref name="along"/> (a bone's direction in its own space).</summary>
	static Rotation LimbRotation( Vector3 along )
	{
		if ( along.LengthSquared < 0.0001f ) return Rotation.LookAt( Vector3.Up, Vector3.Forward );
		var reference = MathF.Abs( Vector3.Dot( along, Vector3.Up ) ) > 0.9f ? Vector3.Forward : Vector3.Up;
		var x = (reference - along * Vector3.Dot( reference, along )).Normal;
		return Rotation.LookAt( x, along );
	}

	static float DefaultLength( BodyPart part, Transform[] bindPose, Dictionary<string, int> index )
	{
		// Scale extremities by the torso so giants (Fleshpound, Patriarch) get proportionate heads and hands.
		float torso = index.TryGetValue( "CHR_Pelvis", out int pelvis ) && index.TryGetValue( "CHR_Neck", out int neck )
			? (bindPose[neck].Position - bindPose[pelvis].Position).Length : 20f;
		return part.Hitbox == "head" ? torso * 0.45f : torso * 0.22f;
	}
}
