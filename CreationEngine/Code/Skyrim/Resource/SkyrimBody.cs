using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// How people in the game use weapons, for bodies that aren't from it.
/// </summary>
public static class SkyrimBody
{
	const string Root = "meshes/actors/character";
	const string Skeleton = $"{Root}/character assets/skeleton.nif", Bones = $"{Root}/character assets/skeleton.hkx";

	public const string Bow = "bow";

	static string Clip( string name ) => $"{Root}/animations/{name}.hkx";

	public static bool IsBehavior( string path ) => path.StartsWith( $"{Root}/behaviors/" ) && path.EndsWith( ".hkx" );

	/// <summary>The game's bones, by those of other bodies.</summary>
	static Dictionary<string, string> Names()
	{
		var names = new Dictionary<string, string>
		{
			["spine_0"] = "NPC Spine [Spn0]", ["spine_1"] = "NPC Spine1 [Spn1]", ["spine_2"] = "NPC Spine2 [Spn2]",
			["neck_0"] = "NPC Neck [Neck]", ["head"] = "NPC Head [Head]"
		};
		string[] fingers = ["thumb", "index", "middle", "ring", "pinky"];
		foreach ( var side in new[] { "L", "R" } )
		{
			names[$"clavicle_{side}"] = $"NPC {side} Clavicle [{side}Clv]";
			names[$"arm_upper_{side}"] = $"NPC {side} UpperArm [{side}Uar]";
			names[$"arm_lower_{side}"] = $"NPC {side} Forearm [{side}Lar]";
			names[$"hand_{side}"] = $"NPC {side} Hand [{side}Hnd]";
			for ( int finger = 0; finger < fingers.Length; finger++ )
			{
				for ( int joint = 0; joint < 3; joint++ )
					names[$"finger_{fingers[finger]}_{joint}_{side}"] = $"NPC {side} Finger{finger}{joint} [{side}F{finger}{joint}]";
			}
		}
		return names;
	}

	/// <param name="host">The game.</param>
	/// <param name="style">The kind of weapon.</param>
	/// <param name="behaviors">The paths of the behaviors that play the animations.</param>
	public static BodySource Read( CreationMount host, string style, IEnumerable<string> behaviors )
	{
		var ranged = SkyrimRangedClips.Bow( Clip );
		var idle = Clip( "bow_idleheld" );
		if ( style != Bow || !new[] { Skeleton, Bones, idle, ranged.Draw, ranged.Hold, ranged.Release }.All( host.HasFile ) )
			return null;

		var skeleton = new NifSkeleton( host.OpenNif( Skeleton ) );
		var rest = skeleton.Bones.Select( x => host.Units.ToTransform( x.World ) ).ToArray();
		var names = new HkxFile( host.ReadFile( Bones ) ).ReadBones();
		var clips = new[] { idle, ranged.Draw, ranged.Hold, ranged.Release }.Select( x => SkyrimActorLoader.ReadAnimation( host, x, names, false ) ).ToArray();
		if ( clips.Any( x => x is null ) )
			return null;

		var played = clips.Select( x => new BodyClip( x.FrameRate, x.Frames.Select( frame => Pose( host.Units, skeleton, rest, x.Bones, frame ) ).ToArray() ) ).ToArray();
		return new BodySource
		{
			Bones = skeleton.Bones.Select( ( x, i ) => new BodyBone( x.Name, x.Parent, rest[i] ) ).ToArray(),
			Names = Names(),
			Bow = "SHIELD", Arrow = "WEAPON",
			Idle = played[0], Draw = played[1], Hold = played[2], Release = played[3],
			Timing = new SkyrimSwings( host.ReadFile, behaviors ).ReadRanged( ranged )
		};
	}

	/// <summary>Where each bone is in the model.</summary>
	static Transform[] Pose( Units units, NifSkeleton skeleton, Transform[] rest, string[] bones, BonePose[] frame )
	{
		var pose = rest.Select( ( x, i ) => skeleton.Bones[i].Parent < 0 ? x : rest[skeleton.Bones[i].Parent].ToLocal( x ) ).ToArray();
		for ( int track = 0; track < frame.Length; track++ )
		{
			int bone = skeleton.IndexOf( bones[track] );
			if ( bone < 0 )
				continue;
			var q = frame[track].Rotation;
			var local = new Transform( frame[track].Position * units.Scale, new Rotation( q.x, q.y, q.z, q.w ) );
			pose[bone] = skeleton.Bones[bone].Parent < 0 ? new Transform( Units.Facing * local.Position, Units.Facing * local.Rotation ) : local;
		}
		for ( int bone = 0; bone < pose.Length; bone++ )
		{
			if ( skeleton.Bones[bone].Parent >= 0 )
				pose[bone] = pose[skeleton.Bones[bone].Parent].ToWorld( pose[bone] );
		}
		return pose;
	}
}
