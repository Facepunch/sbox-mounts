using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// How people in the game use weapons, for bodies that aren't from it.
/// </summary>
public static class SkyrimBody
{
	const string Root = "meshes/actors/character";
	const string Skeleton = $"{Root}/character assets/skeleton.nif", Bones = $"{Root}/character assets/skeleton.hkx";

	const string Bow = "bow", Crossbow = "crossbow", DwarvenCrossbow = "crossbow_dwarven", Staff = "staff", ContinuousStaff = "staff_continuous";
	const string RightHand = "WEAPON", LeftHand = "SHIELD";

	static string Clip( string name ) => $"{Root}/animations/{name}.hkx";

	public static bool IsBehavior( string path ) => path.StartsWith( $"{Root}/behaviors/" ) && path.EndsWith( ".hkx" );

	/// <summary>The kind of weapon that one is used as.</summary>
	/// <param name="weapon">The weapon.</param>
	/// <param name="isContinuous">Whether it goes on for as long as it's held.</param>
	public static string StyleOf( WeaponForm weapon, bool isContinuous ) => weapon.Type switch
	{
		SkyrimWeaponType.Bow => Bow,
		SkyrimWeaponType.Crossbow => SkyrimArms.IsDwarven( weapon ) ? DwarvenCrossbow : Crossbow,
		SkyrimWeaponType.Staff => isContinuous ? ContinuousStaff : Staff,
		_ => SkyrimMeleeClips.StyleOf( weapon.Type )
	};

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

	/// <summary>The paths of what's animated for a kind of weapon, which is either shot or swung.</summary>
	static (string Idle, SkyrimRangedClips Ranged, SkyrimMeleeClips Melee) ClipsOf( string style ) => style switch
	{
		Bow => (Clip( "bow_idleheld" ), SkyrimRangedClips.Bow( Clip ), null),
		Crossbow or DwarvenCrossbow => (Clip( "dlc01/crossbow_idleheld" ), SkyrimRangedClips.Crossbow( Clip, style == DwarvenCrossbow ), null),
		Staff or ContinuousStaff => (Clip( "staffright_idle" ), SkyrimRangedClips.Staff( Clip, style == ContinuousStaff ), null),
		_ => (Clip( $"{style}_idle" ), null, SkyrimMeleeClips.Find( Clip, style ))
	};

	/// <param name="host">The game.</param>
	/// <param name="style">The kind of weapon.</param>
	/// <param name="behaviors">The paths of the behaviors that play the animations.</param>
	public static BodySource Read( CreationMount host, string style, IEnumerable<string> behaviors )
	{
		var (idle, ranged, melee) = ClipsOf( style );
		string[] looping = [idle, ranged?.Hold];
		string[] paths = [idle, .. ranged is null ? melee.All : [ranged.Draw, ranged.Hold, ranged.Release]];
		if ( !paths.Append( Skeleton ).Append( Bones ).All( host.HasFile ) )
			return null;

		var skeleton = new NifSkeleton( host.OpenNif( Skeleton ) );
		var rest = skeleton.Bones.Select( x => host.Units.ToTransform( x.World ) ).ToArray();
		var names = new HkxFile( host.ReadFile( Bones ) ).ReadBones();
		var read = paths.Select( x => SkyrimActorLoader.ReadAnimation( host, x, names, looping.Contains( x ) ) ).ToArray();
		if ( read.Any( x => x is null ) )
			return null;

		return new BodySource
		{
			Bones = skeleton.Bones.Select( ( x, i ) => new BodyBone( x.Name, x.Parent, rest[i] ) ).ToArray(),
			Names = Names(),
			Weapon = style == Bow ? LeftHand : RightHand,
			Arrow = style == Bow ? RightHand : null,
			IsLeftHanded = style == Bow,
			IsTwoHanded = style is Crossbow or DwarvenCrossbow || melee?.IsTwoHanded == true,
			IsSwung = melee is not null,
			IsSideways = style == Bow,
			Clips = read.Select( x => new BodyClip( x.Name, x.FrameRate, x.Frames.Select( frame => Pose( host.Units, skeleton, rest, x.Bones, frame ) ).ToArray() )
			{
				IsLooping = x.Looping,
				IsRepeated = melee is not null && !x.Looping
			} ).ToArray(),
			Timing = ranged is null ? null : new SkyrimSwings( host.ReadFile, behaviors ).ReadRanged( ranged )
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
