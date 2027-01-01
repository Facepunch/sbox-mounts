using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;

namespace Prey;

/// <summary>
/// The player's own arms, which s&amp;box has all of its weapons held by, with a neuromod in the right one. The game has nobody hold
/// one by its handle, so how that's done is put together here: the fingers around it, and the arm by where it's held.
/// </summary>
internal static class OwnHands
{
	/// <summary>Whoever dresses the player's arms goes by this.</summary>
	public const string Arms = "weapons/shared/first_person/v_first_person_arms_human.vmdl";

	internal readonly record struct Bone( string Name, int Parent, Transform Bind );

	static Bone[] bones;

	/// <summary>Their bones, a parent before its children. It's the main thread that has to ask for them first.</summary>
	public static Bone[] Bones => bones ??= Read( Model.Load( Arms ) );

	public static async Task Load()
	{
		if ( bones is null )
			bones = Read( await Model.LoadAsync( Arms ) );
	}

	static Bone[] Read( Model model ) => model is null || model.IsError ? Array.Empty<Bone>() : Enumerable.Range( 0, model.BoneCount ).Select( x => new Bone( model.GetBoneName( x ), model.GetBoneParent( x ), model.GetBoneTransform( x ).WithScale( 1 ) ) ).ToArray();

	/// <summary>How far each joint of a finger is bent, from the knuckle on, in degrees. All of them end on the handle.</summary>
	static readonly (string Finger, float[] Bends)[] fist =
	{
		("index", new[] { 42.5f, 5.5f, 32 }), ("middle", new[] { 40, 24, 23.5f }), ("ring", new[] { 40, 24, 21.5f }), ("pinky", new[] { 26, 26, 35.5f }),
	};

	/// <summary>Where the thing is in the hand, whose own X is along the fingers and Y towards the thumb.</summary>
	public static readonly Transform Grip = new( new Vector3( 2.2676f, -1.7822f, -1.98f ), new Rotation( -0.26489f, -0.65562f, -0.70323f, 0.07391f ) );

	/// <summary>Has the fingers of the right hand around the handle.</summary>
	public static void Close( Transform[] pose, Func<string, int> find )
	{
		void Turn( string bone, Rotation by )
		{
			if ( find( bone ) is >= 0 and var i )
				pose[i].Rotation = pose[i].Rotation * by;
		}
		foreach ( var (finger, bends) in fist )
		{
			for ( int i = 0; i < bends.Length; i++ )
				Turn( $"finger_{finger}_{i}_R", Bend( bends[i] ) );
		}
		// The thumb lies across the side that's towards whoever holds it
		Turn( "finger_thumb_0_R", Rotation.FromAxis( Vector3.Up, 32 ) * Bend( -6.5f ) * Rotation.FromAxis( Vector3.Forward, 4 ) );
		Turn( "finger_thumb_1_R", Bend( 24 ) );
		Turn( "finger_thumb_2_R", Bend( 62 ) );

		static Rotation Bend( float degrees ) => Rotation.FromAxis( Vector3.Left, degrees );
	}

	/// <summary>Has the right arm reach for where the thing is, as seen from the eyes. The elbow goes down and out.</summary>
	/// <param name="bind">All bones as they are at rest, not from their parents but from the eyes.</param>
	public static void Reach( Transform[] pose, Transform[] bind, Func<string, int> find, Transform thing )
	{
		int collar = find( "clavicle_R" ), upper = find( "arm_upper_R" ), lower = find( "arm_lower_R" ), hand = find( "hand_R" );
		if ( collar < 0 || upper < 0 || lower < 0 || hand < 0 )
			return;
		var turned = thing.Rotation * Grip.Rotation.Inverse;
		var wrist = thing.Position - turned * Grip.Position;
		var shoulder = bind[upper].Position;
		float first = pose[lower].Position.Length, second = pose[hand].Position.Length;
		var way = wrist - shoulder;
		float far = MathF.Min( way.Length, (first + second) * 0.998f );
		way = way.Normal;
		var aside = new Vector3( 0.1f, -0.75f, -1 );
		aside = (aside - way * Vector3.Dot( aside, way )).Normal;
		float along = (first * first + far * far - second * second) / (2 * first * far);
		var elbow = shoulder + way * first * along + aside * first * MathF.Sqrt( MathF.Max( 1 - along * along, 0 ) );
		Vector3 x = (elbow - shoulder).Normal, ahead = (wrist - elbow).Normal, hinge = Vector3.Cross( x, ahead ).Normal;

		var above = new Transform( shoulder, Rotation.LookAt( x, hinge ) );
		var below = new Transform( elbow, Rotation.LookAt( ahead, hinge ) );
		pose[upper] = bind[collar].ToLocal( above );
		pose[lower] = above.ToLocal( below );
		pose[hand] = below.ToLocal( new Transform( wrist, turned ) );

		// The skin goes round with the hand, by more the nearer it is to that
		var round = pose[hand].Rotation;
		float twist = MathX.NormalizeDegrees( 2 * MathF.Atan2( round.x, round.w ).RadianToDegree() );
		if ( twist > 180 )
			twist -= 360;
		for ( int i = 0; i < 3; i++ )
		{
			if ( find( $"arm_lower_R_twistctrl{i}" ) is >= 0 and var turns )
				pose[turns].Rotation = Rotation.FromAxis( Vector3.Forward, i == 0 ? 0 : twist / 3 );
			if ( find( $"arm_lower_R_twist{i}" ) is >= 0 and var skin )
				pose[skin].Rotation = Rotation.Identity;
		}
	}

	/// <summary>Where it's held while nothing happens: low and to the right, with what's to be looked into towards the eyes.</summary>
	static readonly Transform held = At( new Vector3( 18, -5.6f, -7.9f ), 172, -8, -6 );
	static readonly Transform away = At( new Vector3( 15.5f, -7, -19 ), 150, 28, -20 );
	static readonly Transform lowered = At( new Vector3( 17.5f, -6.4f, -10.2f ), 158, 9, -13 );

	static Transform At( Vector3 at, float yaw, float pitch, float roll ) => new( at, Rotation.FromAxis( Vector3.Up, yaw ) * Rotation.FromAxis( Vector3.Left, pitch ) * Rotation.FromAxis( Vector3.Forward, roll ) );

	static Transform Moved( Transform from, Vector3 by, float pitch = 0, float roll = 0 ) => new( from.Position + by, Rotation.FromAxis( Vector3.Left, pitch ) * Rotation.FromAxis( Vector3.Forward, roll ) * from.Rotation );

	static float Ease( float x ) => x * x * (3 - 2 * x);

	/// <summary>How long it takes to do something, in seconds.</summary>
	public static float LengthOf( string clip ) => clip switch { ViewSource.Idle => 4, ViewSource.Run => 0.74f, ViewSource.Sprint => 0.62f, "select" => 0.5f, "unselect" => 0.32f, _ => 1 };

	/// <summary>Where it is at some part of that, between 0 and 1. What goes round ends as it began.</summary>
	public static Transform Place( string clip, float part )
	{
		float round = part * MathF.Tau;
		switch ( clip )
		{
			case ViewSource.Idle:
				return Moved( held, new Vector3( 0.05f * MathF.Sin( round ), 0.04f * MathF.Sin( round + 1 ), 0.13f * MathF.Sin( round ) ), 0.5f * MathF.Sin( round - 0.6f ), 0.35f * MathF.Sin( round + 0.5f ) );
			case ViewSource.Run:
				return Moved( held, new Vector3( 0, 0.38f * MathF.Sin( round ), -0.35f + 0.3f * MathF.Cos( round * 2 ) ), 1.2f * MathF.Cos( round * 2 - 0.6f ), 1.6f * MathF.Sin( round ) );
			case ViewSource.Sprint:
				return Moved( lowered, new Vector3( 0.35f * MathF.Cos( round * 2 ), 0.9f * MathF.Sin( round ), 0.55f * MathF.Cos( round * 2 ) ), 3 * MathF.Cos( round * 2 - 0.6f ), 4 * MathF.Sin( round ) );
			case "select":
			{
				float up = 1 - MathF.Pow( 1 - part, 3 );
				return Moved( Transform.Lerp( away, held, up, true ), Vector3.Up * 0.35f * MathF.Sin( part * MathF.PI ) * part );
			}
			case "unselect":
				return Transform.Lerp( held, away, part * part, true );
			default:
				return held;
		}
	}

	/// <summary>Where it is on its way up to the eye.</summary>
	/// <param name="up">How far along that is, from 0 to 1.</param>
	/// <param name="near">How far before the eye what's looked into is then, in inches.</param>
	/// <param name="end">What's looked into, on the thing itself.</param>
	public static Transform Lifted( float up, float near, Vector3 end )
	{
		var turn = Rotation.FromAxis( Vector3.Up, 180 );
		var to = new Transform( Vector3.Forward * near - turn * end, turn );
		// A little lower on the way, and not through whoever holds it
		return Moved( Transform.Lerp( held, to, Ease( up ), true ), new Vector3( 1.5f, 0, -1 ) * MathF.Sin( up * MathF.PI ) );
	}
}
