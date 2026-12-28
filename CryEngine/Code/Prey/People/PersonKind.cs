using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Prey.Archives;
using Prey.Formats;

namespace Prey;

/// <summary>Someone who's aboard Talos I. Everyone but those from the arks' own crew list has a name, a job and a voice.</summary>
internal sealed record PersonKind( string Id, string Title, Rig Rig, string Character, float Health = 30 ) : CreatureKind( Id, Title, Rig, Character, Health )
{
	/// <summary>What they do there, by the game's word for it.</summary>
	public string Group { get; init; }

	/// <summary>Whose recordings they speak with.</summary>
	public ulong Voice { get; init; }
	public bool Armed { get; init; }
	public bool IsWoman => Rig == PersonRigs.Female;

	/// <summary>Not one that the game only has dead: drained by a Typhon, or without a head.</summary>
	public bool Whole { get; init; } = true;

	/// <summary>Morgan's either of two, and that only stands for them.</summary>
	const ulong Morgan = 13680621263358634945;

	/// <summary>Everyone of the station's crew, by the files of the game.</summary>
	public static PersonKind[] ReadAll( GameFiles files )
	{
		// The game leaves it open for a few of them
		ulong[] men = { 13680621263353094521, 13680621263353786169, 13680621263353786198, 13680621263365953228 }, women = { 13680621263353786218, 13680621263353786228, 13680621263353786238, 4349723564911543122 };
		var people = new List<PersonKind>();
		var ids = new HashSet<string>();
		int count = 0;
		foreach ( var member in CrewMember.ReadAll( files.Read ) )
		{
			count++;
			var path = $"{PersonRigs.Male.Characters}{member.Character}.cdf";
			if ( files.Read( path ) is not { } data || CryXml.Read( data ) is not { } root || root.Child( "Model" )?["File"] is not { } skeleton || PersonRigs.By( skeleton ) is not { } rig )
				continue;
			var id = new string( member.Character.ToLowerInvariant().Select( x => char.IsLetterOrDigit( x ) ? x : '_' ).ToArray() );
			if ( !ids.Add( id ) )
				continue;
			// Some have next to nothing, as they only ever get to die
			float health = Math.Clamp( member.Health < 50 ? 300 : member.Health, 300, 1800 ) / 10;
			people.Add( new PersonKind( id, Tidy( member.Name ), rig, member.Character, health )
			{
				Whole = root.Child( "AttachmentList" )?.Children.Any( x => ((int)x.Number( "Flags", 0 ) & 1) == 0 && x["Binding"] is { } worn && (worn.Contains( "/husk/", StringComparison.OrdinalIgnoreCase ) || worn.Contains( "neckstump", StringComparison.OrdinalIgnoreCase )) ) != true,
				Group = member.Group, Armed = member.Armed, Voice = member.Voice == Morgan ? rig == PersonRigs.Female ? 13680621263358634988 : 13680621263353786377 : member.Voice != 0 ? member.Voice : rig == PersonRigs.Female ? women[count % 4] : men[count % 4],
				Radius = rig == PersonRigs.Large ? 0.4f : 0.32f, Height = rig == PersonRigs.Female ? 1.72f : 1.82f, Mass = rig == PersonRigs.Female ? 65 : rig == PersonRigs.Large ? 105 : 82,
				WalkSpeed = rig == PersonRigs.Large ? 1.3f : 1.4f, RunSpeed = rig == PersonRigs.Large ? 3.6f : 4.2f, Turn = 7,
			} );
		}
		return people.ToArray();
	}

	/// <summary>A few names have a space too many, or none at all.</summary>
	static string Tidy( string name )
	{
		name = string.Join( ' ', name.Split( ' ', StringSplitOptions.RemoveEmptyEntries ) );
		if ( name.StartsWith( "Volunteer", StringComparison.OrdinalIgnoreCase ) )
			return "Volunteer";
		var spaced = "";
		for ( int i = 0; i < name.Length; i++ )
			spaced += i > 0 && !name.Contains( ' ' ) && char.IsUpper( name[i] ) && char.IsLower( name[i - 1] ) ? $" {name[i]}" : name[i];
		return spaced;
	}
}

/// <summary>The three skeletons that people have, and how those move.</summary>
internal static class PersonRigs
{
	/// <summary>Ways that people hold themselves.</summary>
	public const int Relaxed = 0, Ready = 1, Aiming = 2, Scared = 3, Cowering = 4, Controlled = 5;

	public const string Fire = "Combat/Aiming_Fire/Combat_Aiming_Fire_Pistol", Reload = "Combat/Aiming_Reload/Combat_Aiming_Reload_Pistol";
	const string aiming = "Combat/Aiming_Idle/Combat_Aiming_Idle_Pistol";

	static Rig Person( string folder, string character, string scared, bool charges ) => new( folder.ToLowerInvariant(), folder, character )
	{
		Root = "Humans",
		Idle = "Relaxed/Idle/Relaxed_Idle_A_Empty",
		Walk = "Relaxed/Walk/Relaxed_Walk_Forward_Empty",
		Run = "Relaxed/Run/Relaxed_Run_Forward_Empty",
		AllWays = true,
		Stances = new[]
		{
			new Stance( "Combat/Idle/Combat_Idle_Pistol", "Combat/Walk/Combat_Walk_Forward_Pistol", "Combat/Run/Combat_Run_Forward_Pistol" ),
			new Stance( aiming, "Combat/Aiming_Walk/Combat_Aiming_Walk_Forward_Pistol", "Combat/Run/Combat_Run_Forward_Pistol" ),
			new Stance( scared, "Relaxed/Walk/Relaxed_Walk_Forward_Empty", "Fear/Run/Fear_Run_Forward_Empty" ) { RunsAllWays = false },
			new Stance( "Fear/Cower/Fear_Cower_A_Empty", "Relaxed/Walk/Relaxed_Walk_Forward_Empty", "Fear/Run/Fear_Run_Forward_Empty" ) { RunsAllWays = false },
			new Stance( "Corrupted/Idle/Corrupted_Idle_A", "Corrupted/Walk/Corrupted_Walk_Forward", charges ? "Corrupted/Run/Corrupted_Run_Forward" : null ) { RunsAllWays = false },
		},
		AddedTo = aiming,
		Added = new[] { Fire, Reload },
		Uppers = new[] { Fire, Reload },
		Waist = "spine1_jnt",
		Looks = new[] { ("head_jnt", 1f), ("neck_jnt", 0.45f) },
		Points = new[] { ("spine4_jnt", 1f), ("spine3_jnt", 0.75f), ("spine2_jnt", 0.5f), ("spine1_jnt", 0.25f) },
		// By where it came from: ahead, behind, their left and their right
		Flinches = Rig.Shows( "Combat/Hit/Combat_MediumHit_Torso_Front_A_Empty", "Combat/Hit/Combat_MediumHit_Torso_Back_A_Empty", "Combat/Hit/Combat_MediumHit_Torso_Left_A_Empty", "Combat/Hit/Combat_MediumHit_Torso_Right_A_Empty" ),
		Staggers = Rig.Shows( "Combat/Hit/Combat_BigHit_Torso_Front_A_Empty", "Combat/Hit/Combat_BigHit_Torso_Back_A_Empty" ),
		Deaths = Rig.Shows( "Relaxed/Death/Relaxed_Death_Front_A_Pistol", "Relaxed/Death/Relaxed_Death_Back_A_Pistol", "Relaxed/Death/Relaxed_Death_Left_A_Pistol", "Relaxed/Death/Relaxed_Death_Right_A_Pistol" ),
		Risings = Rig.Shows( "Ragdoll/Relaxed_Ragdoll_Recovery_Front", "Ragdoll/Relaxed_Ragdoll_Recovery_Back" ),
		Fidgets = Rig.Shows( scared.Contains( "Relaxed_Idle" )
			? new[] { "Relaxed/Idle/Relaxed_Idle_B_Empty", "Relaxed/Idle/Relaxed_Idle_C_Empty", "Relaxed/Idle/Relaxed_Idle_D_Empty" }
			: new[] { "Distractor/Relaxed/Distractor_Relaxed_D", "Distractor/Relaxed/Distractor_Relaxed_E", "Distractor/Relaxed/Distractor_Relaxed_F", "Distractor/Relaxed/Distractor_Relaxed_G" } )
			.Concat( scared.Contains( "Relaxed_Idle" ) ? Array.Empty<Move>() : new[] { Stand( "ArmsCrossed" ), Stand( "ArmsDown" ), Stand( "ArmsCrossed_EyesDown" ), Stand( "ArmsDown_EyesDown" ) } ).ToArray(),
		Acts = new[]
		{
			// They catch sight of someone, with a gun in hand
			Named( "spot_a", "Combat/Detect/Combat_Detect_Player_A_Pistol" ), Named( "spot_b", "Combat/Detect/Combat_Detect_Player_B_Pistol" ), Named( "spot_c", "Combat/Detect/Combat_Detect_Player_C_Pistol" ),
			Named( "flinch_armed_front", "Combat/Hit/Combat_MediumHit_Torso_Front_A_Pistol" ), Named( "flinch_armed_back", "Combat/Hit/Combat_MediumHit_Torso_Back_A_Pistol" ),
			Named( "flinch_armed_left", "Combat/Hit/Combat_MediumHit_Torso_Left_A_Pistol" ), Named( "flinch_armed_right", "Combat/Hit/Combat_MediumHit_Torso_Right_A_Pistol" ),
			new Move( "stunned", MoveKind.Show, "Combat/Stunned/Combat_Stunned_In_Empty", "Combat/Stunned/Combat_Stunned_Empty", "Combat/Stunned/Combat_Stunned_Out_Empty" ),
			// Held fast by foam, and out of that again
			Named( "stuck_a", "Relaxed/GlooDPose/Relaxed_GlooD_Pose_A" ), Named( "stuck_b", "Relaxed/GlooDPose/Relaxed_GlooD_Pose_B" ), Named( "stuck_c", "Relaxed/GlooDPose/Relaxed_GlooD_Pose_C" ),
			Named( "breakfree", "Relaxed/BreakGloo/Relaxed_BreakGloo_A_Empty" ),
			// Someone else in their head
			Named( "taken", "Relaxed/Mindjack/Relaxed_Mindjack_In_Empty" ), Named( "freed", "Relaxed/Mindjack/Relaxed_Mindjack_Out_Empty" ),
			Named( "pain_a", "Corrupted/Painful/Corrupted_Painful_A" ), Named( "pain_b", "Corrupted/Painful/Corrupted_Painful_B" ), Named( "pain_c", "Corrupted/Painful/Corrupted_Painful_C" ), Named( "pain_d", "Corrupted/Painful/Corrupted_Painful_D" ),
			Named( "warn_a", "Corrupted/Detect/Corrupted_Detect_Player" ), Named( "warn_b", "Corrupted/Detect/Corrupted_Detect_Player_B" ),
			Named( "burst", "Corrupted/Death/Corrupted_Death_Explode" ),
		},
	};

	static Move Named( string name, string clip ) => new( name, MoveKind.Show, clip );

	/// <summary>Stands about for a while.</summary>
	static Move Stand( string how ) => new( $"stand_{how.ToLowerInvariant()}", MoveKind.Show,
		$"Distractor/Relaxed/Distractor_Relaxed_{how}_In", $"Distractor/Relaxed/Distractor_Relaxed_{how}_Loop", $"Distractor/Relaxed/Distractor_Relaxed_{how}_Out" );

	public static readonly Rig Male = Person( "GenMale", "austincool", "Fear/Combat_Fear_Idle", true );
	public static readonly Rig Female = Person( "GenFemale", "darcymaddox", "Fear/Idle/Relaxed_Fear_Idle_Empty", true );
	public static readonly Rig Large = Person( "LargeMale", "alexkarl", "Relaxed/Idle/Relaxed_Idle_C_Empty", false );
	public static readonly Rig[] All = { Male, Female, Large };

	/// <summary>By the skeleton's file.</summary>
	public static Rig By( string skeleton ) => All.FirstOrDefault( x => skeleton.EndsWith( $"/{x.Folder}.chr", StringComparison.OrdinalIgnoreCase ) );
}
