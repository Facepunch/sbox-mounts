using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Prey;

/// <summary>
/// What people fall with. They're all of the same bones, and unlike a Typhon's strands theirs only bend where, and the way,
/// a person's do.
/// </summary>
internal static class PersonRagdoll
{
	/// <summary>A part from its bone to another, with its share of the weight.</summary>
	/// <param name="Bends">How far, in degrees, from where <paramref name="Leans"/> has it lean forward at the middle of that.</param>
	/// <param name="Hinge">1 for a knee, 2 for an elbow, which go one way only.</param>
	sealed record Limb( string Bone, string On, string From, string To, float Radius, float Weight, float Bends = 0, float Leans = 0, float Turns = 15, int Hinge = 0 );

	static readonly Limb[] limbs = Both(
		new( "cog_jnt", null, "l_upperLeg_jnt", "r_upperLeg_jnt", 4.6f, 0.2f ),
		new( "spine2_jnt", "cog_jnt", "spine2_jnt", "spine4_jnt", 5.2f, 0.28f, 32, 14, 20 ),
		new( "neck_jnt", "spine2_jnt", "head_jnt", "headEnd_jnt", 3.6f, 0.07f, 38, 8, 35 ),
		new( "l_upperArm_jnt", "spine2_jnt", "l_upperArm_jnt", "l_lowerArm_jnt", 1.9f, 0.035f, 70, 10, 30 ),
		new( "l_lowerArm_jnt", "l_upperArm_jnt", "l_lowerArm_jnt", "l_handProp_jnt", 1.5f, 0.03f, Hinge: 2 ),
		new( "l_upperLeg_jnt", "cog_jnt", "l_upperLeg_jnt", "l_lowerLeg_jnt", 2.8f, 0.1f, 50, 34, 15 ),
		new( "l_lowerLeg_jnt", "l_upperLeg_jnt", "l_lowerLeg_jnt", "l_foot_jnt", 2, 0.055f, Hinge: 1 ),
		new( "l_foot_jnt", "l_lowerLeg_jnt", "l_heel_jnt", "l_toe_jnt", 1.4f, 0.02f, 25, 0, 10 ) );

	static Limb[] Both( params Limb[] left )
	{
		static string Right( string name ) => name?.StartsWith( "l_" ) == true ? "r_" + name[2..] : name;
		return left.Concat( left.Where( x => x.Bone.StartsWith( "l_" ) ).Select( x => x with { Bone = Right( x.Bone ), On = Right( x.On ), From = Right( x.From ), To = Right( x.To ) } ) ).ToArray();
	}

	/// <summary>Whether it's somebody with all of the bones for it.</summary>
	public static bool Add( ModelBuilder builder, TyphonSource source )
	{
		var bones = new Dictionary<string, int>();
		foreach ( var name in limbs.SelectMany( x => new[] { x.Bone, x.From, x.To } ).Distinct() )
		{
			int bone = Array.FindIndex( source.Names, x => x.Equals( name, StringComparison.OrdinalIgnoreCase ) );
			if ( bone < 0 )
				return false;
			bones[name] = bone;
		}

		var bind = source.Bind;
		Vector3 At( string name ) => bind[bones[name]].Position;
		float size = Math.Clamp( At( "headEnd_jnt" ).z / 72, 0.7f, 1.4f );
		var surface = Surface.FindByName( "flesh" );
		var order = new Dictionary<string, int>();
		foreach ( var limb in limbs )
		{
			var its = bind[bones[limb.Bone]];
			float radius = limb.Radius * size;
			Vector3 from = At( limb.From ), to = At( limb.To );
			var along = (to - from).Normal;
			// The ends are round, and don't reach past where it begins and stops
			float inset = MathF.Min( radius * (limb.Hinge > 0 || limb.Bends >= 50 ? 0.6f : 0), from.Distance( to ) * 0.4f );
			if ( limb.Bone.EndsWith( "foot_jnt" ) )
				(from, to) = (from + Vector3.Up * radius, to + Vector3.Up * radius);
			var body = builder.AddBody( 0, surface, source.Names[bones[limb.Bone]] );
			body.BindPose = its;
			body.AddCapsule( new Capsule( its.PointToLocal( from + along * inset ), its.PointToLocal( to - along * inset ), radius ) );
			body.SetMass( source.Kind.Mass * limb.Weight );
			body.SetDamping( 0.05f, 1.2f );
			order[limb.Bone] = order.Count;
		}

		foreach ( var limb in limbs.Where( x => x.On is not null ) )
		{
			Transform its = bind[bones[limb.Bone]], on = bind[bones[limb.On]];
			var along = (At( limb.To ) - its.Position).Normal;
			if ( limb.Hinge > 0 )
			{
				// About this, a knee goes back and an elbow forward
				var axis = limb.Hinge == 1 ? Vector3.Left : along.Cross( Vector3.Forward ).Normal;
				var frame = new Transform( its.Position, Rotation.LookAt( along - axis * along.Dot( axis ), axis ) );
				var (least, most) = limb.Hinge == 1 ? (-4f, 125f) : (-28f, 100f);
				builder.AddHingeJoint( order[limb.Bone], order[limb.On], its.ToLocal( frame ), on.ToLocal( frame ) ).WithTwistLimit( Backward ? -most : least, Backward ? -least : most );
				continue;
			}
			var side = MathF.Abs( along.z ) < 0.9f ? Vector3.Up : Vector3.Forward;
			side = (side - along * side.Dot( along )).Normal;
			var rests = Rotation.LookAt( side, along );
			// Forward from hanging down is the other way around than from standing up
			var leans = Rotation.FromAxis( Vector3.Left, along.z < 0 ? -limb.Leans : limb.Leans ) * rests;
			builder.AddBallJoint( order[limb.Bone], order[limb.On], its.ToLocal( new Transform( its.Position, rests ) ), on.ToLocal( new Transform( its.Position, leans ) ) )
				.WithSwingLimit( limb.Bends ).WithTwistLimit( -limb.Turns, limb.Turns );
		}

		// The arms may lie against the body, and the legs against each other, but not push away from where they hang
		int Of( string name ) => order[name];
		foreach ( var s in new[] { "l", "r" } )
		{
			builder.AddCollisionExclusion( Of( $"{s}_upperArm_jnt" ), Of( "cog_jnt" ) );
			builder.AddCollisionExclusion( Of( $"{s}_upperLeg_jnt" ), Of( "spine2_jnt" ) );
			builder.AddCollisionExclusion( Of( $"{s}_upperArm_jnt" ), Of( "neck_jnt" ) );
			builder.AddCollisionExclusion( Of( $"{s}_foot_jnt" ), Of( $"{s}_upperLeg_jnt" ) );
		}
		builder.AddCollisionExclusion( Of( "l_upperLeg_jnt" ), Of( "r_upperLeg_jnt" ) );
		return true;
	}

	/// <summary>The engine counts a hinge's angle from the first of the two, which is the outer one.</summary>
	const bool Backward = true;
}
