using System;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>The joints of the game's characters that a player's body also has, and the places of what is in the hands.</summary>
internal enum MeleeJoint
{
	Hips, Spine1, Spine3, Spine5, Neck, Head,
	ShoulderR, UpperArmR, LowerArmR, HandR, WeaponR,
	ShoulderL, UpperArmL, LowerArmL, HandL, WeaponL,
	UpperLegR, LowerLegR, FootR, ToesR,
	UpperLegL, LowerLegL, FootL, ToesL
}

/// <summary>An attack animation as the places of the joints, in the engine's space and inches, with the character facing x.</summary>
internal sealed class MeleeClip
{
	static readonly string[] Bones =
	[
		"GAME_C1_HIP1", "GAME_C1_SPINE1", "GAME_C1_SPINE3", "GAME_C1_SPINE5", "GAME_C1_NECK1", "GAME_C1_HEAD1",
		"GAME_R1_CLAV1", "GAME_R1_ARM1", "GAME_R1_ARM2", "GAME_R1_ARM3", "GAME_R1_WEAPON1",
		"GAME_L1_CLAV1", "GAME_L1_ARM1", "GAME_L1_ARM2", "GAME_L1_ARM3", "GAME_L1_WEAPON1",
		"GAME_R1_LEG1", "GAME_R1_LEG2", "GAME_R1_LEG3", "GAME_R1_LEG4",
		"GAME_L1_LEG1", "GAME_L1_LEG2", "GAME_L1_LEG3", "GAME_L1_LEG4"
	];
	/// <summary>All weapons use the animations of the game's player characters, which share this skeleton.</summary>
	const string RestModel = "/Lotus/Characters/Tenno/Excalibur/ExcaliburBody_skel.fbx";

	public static int JointCount => Bones.Length;

	Transform[][] _frames;
	Vector3[] _root;

	/// <summary>In seconds.</summary>
	public float Duration { get; private init; }

	/// <summary>The joints when the character stands with the arms down at an angle, like the player's model does.</summary>
	public static Transform[] ReadRest( WarframeMount mount )
	{
		var skin = SkinnedModelData.Read( mount.ModelHeaders.Read( RestModel ), mount.ModelBodies.Read( RestModel ), mount.ModelDetails.Read( RestModel ) );
		var places = new Transform[skin.Bones.Count];
		for ( int i = 0; i < places.Length; i++ )
		{
			var bone = skin.Bones[i];
			var local = ToWorld( bone.Position, bone.Rotation );
			places[i] = bone.Parent < 0 ? local : places[bone.Parent].ToWorld( local );
		}
		return Bones.Select( x => places[Math.Max( skin.Bones.FindIndex( y => y.Name == x ), 0 )] ).ToArray();
	}

	public static MeleeClip Read( WarframeMount mount, string path )
	{
		var data = AnimationData.Read( mount.ModelHeaders.Read( path ), mount.ModelBodies.Read( path ) );
		var tracks = Bones.Select( x => Array.FindIndex( data.TrackNames, y => string.Equals( x, y, StringComparison.OrdinalIgnoreCase ) ) ).ToArray();
		if ( tracks.Contains( -1 ) ) throw new InvalidDataException( $"{path} does not animate {Bones[Array.IndexOf( tracks, -1 )]}" );
		var clip = new MeleeClip { Duration = data.Duration, _frames = new Transform[data.FrameCount][], _root = new Vector3[data.FrameCount] };
		for ( int frame = 0; frame < data.FrameCount; frame++ )
		{
			var places = new Transform?[data.TrackNames.Length];
			clip._root[frame] = Place( 0 ).Position.WithZ( 0 );
			clip._frames[frame] = tracks.Select( x => Place( x ) ).Select( x => x.WithPosition( x.Position - clip._root[frame] ) ).ToArray();

			// In a few files a bone comes before its parent.
			Transform Place( int track )
			{
				if ( places[track] is { } known ) return known;
				data.Sample( track, frame, out var position, out var rotation, out _ );
				var local = ToWorld( position, rotation );
				var place = data.Parents[track] < 0 ? local : Place( data.Parents[track] ).ToWorld( local );
				places[track] = place;
				return place;
			}
		}
		return clip;
	}

	static Transform ToWorld( Vector3 position, Vector4 rotation )
		=> new( ModelLoader.ToWorld( position ) * ModelLoader.InchesPerMeter, new Rotation( -rotation.z, rotation.x, -rotation.y, rotation.w ).Normal );

	/// <param name="fraction">From 0 at the start to 1 at the end.</param>
	public void Sample( float fraction, Transform[] pose )
	{
		var (from, to, amount) = Locate( fraction );
		for ( int i = 0; i < pose.Length; i++ ) pose[i] = Transform.Lerp( _frames[from][i], _frames[to][i], amount, true );
	}

	/// <summary>How far the game moves the character between two moments.</summary>
	public Vector3 Travel( float from, float to ) => RootAt( to ) - RootAt( from );

	Vector3 RootAt( float fraction )
	{
		var (from, to, amount) = Locate( fraction );
		return Vector3.Lerp( _root[from], _root[to], amount );
	}

	(int From, int To, float Amount) Locate( float fraction )
	{
		float frame = Math.Clamp( fraction, 0, 1 ) * (_frames.Length - 1);
		int from = (int)frame;
		return (from, Math.Min( from + 1, _frames.Length - 1 ), frame - from);
	}
}
