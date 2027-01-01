using System;
using System.Linq;

namespace Prey;

/// <summary>What comes of a move.</summary>
internal enum MoveKind
{
	/// <summary>It only shows something: a taunt, being hit, dying.</summary>
	Show,

	/// <summary>Strikes with a part of the body.</summary>
	Strike,

	/// <summary>Throws the whole body at someone.</summary>
	Leap,

	/// <summary>Rushes up to someone, faster than can be seen, and strikes.</summary>
	Shift,

	/// <summary>Fires something that goes after someone.</summary>
	Shoot,

	/// <summary>Bursts, and harms everything around.</summary>
	Blast,

	/// <summary>Flings something that's lying about.</summary>
	Throw,

	/// <summary>Tosses someone into the air.</summary>
	Lift,

	/// <summary>Lets a cystoid loose.</summary>
	Spawn,

	/// <summary>Slips aside, out of the way.</summary>
	Aside,

	/// <summary>Springs to a wall, holds on for a moment, and throws itself at someone from there.</summary>
	Wall,

	/// <summary>Parts into two, one of which doesn't last.</summary>
	Double,

	/// <summary>Is gone, and somewhere else a moment later.</summary>
	Escape,

	/// <summary>Sets the Mimics around alight, or has lightning go through them.</summary>
	Call,

	/// <summary>Holds on to someone's head.</summary>
	Hold,

	/// <summary>Gets up on something, or down from it.</summary>
	Climb,

	/// <summary>Has a Phantom rise from a body.</summary>
	Raise,

	/// <summary>Gets on somebody dead, and makes more of itself out of them.</summary>
	Feed,

	/// <summary>Takes someone's mind over.</summary>
	Control,

	/// <summary>Gathers for long, and then harms everyone who can see it.</summary>
	Shock,

	/// <summary>Has everyone around it lose their nerve.</summary>
	Fear,

	/// <summary>A nest's: bursts, and lets out all that's in it.</summary>
	Open,

	/// <summary>A robot's: a ray that burns for as long as it's on someone.</summary>
	Beam,

	/// <summary>A robot's: flies into someone and goes off.</summary>
	Ram,

	/// <summary>A robot's: lightning, from one to another in no time.</summary>
	Zap,

	/// <summary>A robot's: a flame, for as long as it lasts.</summary>
	Flame,

	/// <summary>A robot's: looks someone over, and helps them.</summary>
	Scan,
}

/// <summary>What a shot is like, and what it does to whom it hits.</summary>
internal enum ShotLook { Kinetic, Electric, Psychic }

/// <summary>
/// A move of an alien, in metres and seconds. What it does and how hard is what the game says, and it hits when the
/// animation does. Its damage is a tenth of the game's, whose player has ten times the health.
/// </summary>
internal sealed record Move( string Name, MoveKind Kind, params string[] Clips )
{
	/// <summary>Moments that it hits or fires at, from when the last of its clips begins.</summary>
	public float[] Hits { get; init; } = Array.Empty<float>();

	/// <summary>The bone it hits with, and how far around that.</summary>
	public string Bone { get; init; }
	public float Radius { get; init; } = 0.75f;

	public float Damage { get; init; }

	/// <summary>From how near to how far it's used.</summary>
	public float Near { get; init; }
	public float Far { get; init; } = 3;

	/// <summary>Seconds before it's used again.</summary>
	public float Rest { get; init; }

	/// <summary>How often it's picked over others.</summary>
	public float Weight { get; init; } = 1;

	/// <summary>How hard it pushes whom it hits, in metres per second.</summary>
	public float Push { get; init; } = 2;

	/// <summary>To which side it strikes, as the angle from where it faces to whom it hits.</summary>
	public float Side { get; init; }

	/// <summary>How fast it's played.</summary>
	public float Rate { get; init; } = 1;

	/// <summary>Seconds that it stays as it begins, before it goes on.</summary>
	public float Lies { get; init; }

	public ShotLook Shot { get; init; }
	public float ShotSpeed { get; init; } = 20;

	/// <summary>How quickly a shot turns after its target, in degrees per second.</summary>
	public float ShotTurn { get; init; } = 40;

	/// <summary>How far around a shot goes off.</summary>
	public float ShotBlast { get; init; } = 1.75f;

	/// <summary>For what goes on for a while, such as a ray: when that begins and ends, in seconds of the animation.</summary>
	public float From { get; init; }
	public float Until { get; init; }

	/// <summary>How far to either side of someone a ray begins, in metres, and how far it slips aside meanwhile.</summary>
	public float Sweep { get; init; }
	public float Slips { get; init; }
}

/// <summary>
/// A bone that turns to aim, around the model's up or its left, between two angles. It's an animation of nothing else, from
/// one end to the other, and is shown at whichever moment of that suits.
/// </summary>
internal sealed record Aim( string Clip, string Bone, bool Up, float Least, float Most );

/// <summary>Another way for a person to hold themselves, and how they get about like that.</summary>
/// <param name="Run">How they run, or null when they don't.</param>
internal sealed record Stance( string Idle, string Walk, string Run )
{
	/// <summary>Whether there's a way to run other than forward.</summary>
	public bool RunsAllWays { get; init; } = true;
}

/// <summary>A skeleton that's shared by kinds that move alike, and the animations for it.</summary>
internal sealed record Rig( string Id, string Folder, string Character )
{
	public string Idle { get; init; }
	public string Walk { get; init; }
	public string Run { get; init; }
	public string Sprint { get; init; }

	/// <summary>It goes any way it likes without turning, and has animations for that: forward, back, left and right.</summary>
	public bool AllWays { get; init; }

	/// <summary>How it goes at one of its speeds, another way than forward.</summary>
	public static string Way( string gait, string way ) => gait?.Replace( "_Forward", "_" + way );

	/// <summary>What it does while there's nothing to do.</summary>
	public Move[] Fidgets { get; init; } = Array.Empty<Move>();

	/// <summary>What it does while it looks for someone it has lost, and once it has given up on that.</summary>
	public Move[] Searches { get; init; } = Array.Empty<Move>();
	public Move GivesUp { get; init; }

	/// <summary>Strands that hang loose: the game has them swing by physics, and here they sway.</summary>
	public string[] Loose { get; init; } = Array.Empty<string>();

	/// <summary>How it takes off, from where it stands and as it runs, how it falls, and how it lands: well, or after a long way down.</summary>
	public Move Jumps { get; init; }
	public Move Leaps { get; init; }
	public Move Falls { get; init; }
	public Move Lands { get; init; }
	public Move Stumbles { get; init; }
	public Move[] Flies => new[] { Jumps, Leaps, Falls, Lands, Stumbles }.Where( x => x is not null ).ToArray();

	static Move Air( string name, float rate, params string[] clips ) => new( name, MoveKind.Show, clips ) { Rate = rate };

	public Move Notice { get; init; }
	public Move[] Flinches { get; init; } = Array.Empty<Move>();
	public Move[] Staggers { get; init; } = Array.Empty<Move>();
	public Move[] Deaths { get; init; } = Array.Empty<Move>();

	/// <summary>Getting up from the ground, as one does that was a body until now.</summary>
	public Move[] Risings { get; init; } = Array.Empty<Move>();

	/// <summary>How it stands with foam all around it, and how it gets out of that.</summary>
	public Move[] Glooed { get; init; } = Array.Empty<Move>();
	public Move BreaksOut { get; init; }

	/// <summary>It has no animations of its own: the game bends it by code, and so is done here.</summary>
	public bool Tentacle { get; init; }

	/// <summary>Under which of the game's folders it is.</summary>
	public string Root { get; init; } = "Aliens";
	public string Characters => IsPerson ? "Objects/Characters/HumansFinal/" : $"Objects/Characters/{Root}/";
	public string Animations => $"Animations/Characters/{Root}/{Folder}/";

	/// <summary>Where one of its animations is: in its own folder, or among all of them when it begins with a slash.</summary>
	public string FileOf( string clip ) => clip.StartsWith( '/' ) ? $"Animations{clip}.caf" : $"{Animations}{clip}.caf";
	public bool IsRobot => Root == "Robots";
	public bool IsPerson => Root == "Humans";

	/// <summary>Ways for a person to hold themselves, other than the first.</summary>
	public Stance[] Stances { get; init; } = Array.Empty<Stance>();

	/// <summary>What a person may do besides.</summary>
	public Move[] Acts { get; init; } = Array.Empty<Move>();

	/// <summary>Animations for the upper body alone, whatever the legs do meanwhile, and the bone where that begins.</summary>
	public string[] Uppers { get; init; } = Array.Empty<string>();
	public string Waist { get; init; }

	/// <summary>What turns to look at someone, from the head down, and how much of that each does. The same to aim.</summary>
	public (string Bone, float Part)[] Looks { get; init; } = Array.Empty<(string, float)>();
	public (string Bone, float Part)[] Points { get; init; } = Array.Empty<(string, float)>();

	/// <summary>What it does for as long as electricity has it.</summary>
	public Move Stunned { get; init; }

	/// <summary>Other ways to idle, which it can change between.</summary>
	public string[] Moods { get; init; } = Array.Empty<string>();

	/// <summary>Which of those is shown once and then stays as it ends, or -1.</summary>
	public int Settles { get; init; } = -1;

	/// <summary>Animations that say only how it differs from the first of its moods, or from another animation.</summary>
	public string[] Added { get; init; } = Array.Empty<string>();
	public string AddedTo { get; init; }

	/// <summary>The bone that takes all the others along, when that isn't the root.</summary>
	public string Carrier { get; init; }

	/// <summary>Animations out of one of the game's scenes, where it isn't at the root but wherever the scene has it.</summary>
	public Staging Staged { get; init; }

	/// <summary>What it aims with, a bone for each way that it turns.</summary>
	public Aim[] Aims { get; init; } = Array.Empty<Aim>();

	internal static Move Show( string clip ) => new( Name( clip ), MoveKind.Show, clip );
	internal static Move[] Shows( params string[] clips ) => Array.ConvertAll( clips, Show );
	internal static string Name( string clip ) => clip.Substring( clip.LastIndexOf( '/' ) + 1 ).ToLowerInvariant();

	public static readonly Rig Mimic = new( "mimic", "Mimic", "mimic/mimic" )
	{
		Stunned = new Move( "stunned", MoveKind.Show, "Combat/Stunned/Combat_Stunned_In", "Combat/Stunned/Combat_Stunned_Loop", "Combat/Stunned/Combat_Stunned_Loop", "Combat/Stunned/Combat_Stunned_Out" ),
		Idle = "Combat/Idle/Combat_Idle_D",
		AllWays = true,
		Walk = "Combat/Walk/Combat_Walk_Forward",
		Run = "Combat/Run/Combat_Run_Forward",
		Sprint = "Combat/Sprint/Combat_Sprint_Forward",
		Notice = Show( "Combat/Detect/Combat_Detect_Player_Front" ) with { Rate = 1.3f },
		Fidgets = Shows( "Alerted/Search/Alerted_Search_A", "Alerted/Search/Alerted_Search_C", "Combat/CrazyIdle/Combat_CrazyIdle_A", "Combat/CrazyIdle/Combat_CrazyIdle_B", "Combat/CrazyIdle/Combat_CrazyIdle_E",
			"Distractor/Distractor_LookAt_High_A", "Distractor/Distractor_Sniff", "Distractor/Distractor_Swipe_A", "Noticed/Noticed_Danger_Front_A",
			"Alerted/Search/Alerted_Search_B", "Distractor/Distractor_SnakesCheck", "Distractor/Distractor_Poke", "Distractor/Distractor_Swipe_B" ),
		Flinches = Shows( "Combat/Hit/Combat_SmallHit_Front_A" ),
		Staggers = Shows( "Combat/Hit/Combat_MediumHit_Front_A", "Combat/Hit/Combat_MediumHit_Front_D" ),
		Deaths = Shows( "Combat/Death/Combat_Death_Front_A", "Combat/Death/Combat_Death_Front_B" ),
		Glooed = Shows( "Combat/GloodPose/Combat_Glood_Pose_A", "Combat/GloodPose/Combat_Glood_Pose_B", "Combat/GloodPose/Combat_Glood_Pose_C" ),
		Jumps = Air( "air_jump", 1, "Combat/Leap/Combat_Leap_Forward_Medium@1_7" ),
		// Head over heels
		Leaps = Air( "air_leap", 1, "Combat/Leap/Combat_Leap_Forward@4_26" ),
		Falls = Air( "air_fall", 1, "Combat/Fall/Combat_Fall", "Combat/Fall/Combat_Fall", "Combat/Fall/Combat_Fall", "Combat/Fall/Combat_Fall" ),
		Lands = Air( "air_land", 1.2f, "Combat/Land/Combat_Land_Bump@2_25" ),
		Stumbles = Air( "air_stumble", 1, "Combat/Land/Combat_Land_Stumble@6_45" ),
		Staged = new Staging( "/Cutscenes/SimulationLabs/sq14/SimulationLabs_Sq14_MimicDuplication_", "cog_jnt", 216, 252, 324, 384 ),
	};

	public static readonly Rig Phantom = new( "phantom", "Phantom", "phantom/phantom" )
	{
		Stunned = new Move( "stunned", MoveKind.Show, "Combat/Stunned/Combat_Stunned_In", "Combat/Stunned/Combat_Stunned_Loop", "Combat/Stunned/Combat_Stunned_Loop", "Combat/Stunned/Combat_Stunned_Loop", "Combat/Stunned/Combat_Stunned_Loop", "Combat/Stunned/Combat_Stunned_Out" ),
		Idle = "Combat/Idle/Combat_Idle_A",
		Walk = "Combat/Walk/Combat_Walk_Forward",
		Run = "Combat/Run/Combat_Run_Forward",
		Notice = Show( "Combat/PatrolIdle/Combat_PatrolIdle_A" ) with { Rate = 2.5f },
		Fidgets = Shows( "WanderIdle/WanderIdle_A", "Combat/PatrolIdle/Combat_PatrolIdle_B", "Combat/PatrolIdle/Combat_PatrolIdle_C", "Combat/Idle/Combat_Idle_B", "Combat/Idle/Combat_Idle_C",
			"Distractor/Distractor_LookAround_A", "Distractor/Distractor_LookAt_High_A", "Distractor/Distractor_LookAt_Mid_A", "Distractor/Distractor_LookAt_Low_A",
			"Distractor/Distractor_SpeakerReact_A", "Distractor/Distractor_SpeakerReact_B", "Distractor/Distractor_LightReact_A", "Distractor/Distractor_LightReact_B", "Distractor/Distractor_LightReact_C" ),
		Searches = Shows( "Search/Search_A", "Search/Search_B", "Distractor/Distractor_Investigate_Front_A", "Distractor/Distractor_Investigate_Left_A", "Distractor/Distractor_Investigate_Right_A" ),
		GivesUp = Show( "Search_GiveUp/Search_GiveUp" ),
		Flinches = Shows( "Combat/Hit/Combat_SmallHit_Front_A" ),
		Staggers = Shows( "Combat/Hit/Combat_MediumHit_Torso_Front_A", "Combat/Hit/Combat_MediumHit_Torso_Front_B" ),
		Deaths = Shows( "Combat/Death/Combat_Death_Front_A", "Combat/Death/Combat_Death_Front_B", "Combat/Death/Combat_Death_Front_C" ),
		Risings = Array.ConvertAll( Shows( "Ragdoll/Ragdoll_Recovery_Front", "Ragdoll/Ragdoll_Recovery_Back" ), x => x with { Lies = 1.5f } ),
		Glooed = Shows( "Combat/GloodPose/Combat_Glood_Pose_A", "Combat/GloodPose/Combat_Glood_Pose_B", "Combat/GloodPose/Combat_Glood_Pose_C" ),
		BreaksOut = Show( "Combat/BreakOutOfGloo/Combat_BreakOutOfGloo" ),
		// The game has none for taking off: up out of how low it gets as it lands
		Jumps = Air( "air_jump", 1.4f, "Combat/Land/Combat_Land_Bump@7_18" ),
		Falls = Air( "air_fall", 1, "Combat/Fall/Combat_Fall", "Combat/Fall/Combat_Fall", "Combat/Fall/Combat_Fall", "Combat/Fall/Combat_Fall" ),
		Lands = Air( "air_land", 1.3f, "Combat/Land/Combat_Land_Bump@2_38" ),
		Stumbles = Air( "air_stumble", 1.3f, "Combat/Land/Combat_Land_Stumble@6_90" ),
	};

	public static readonly Rig Nightmare = new( "nightmare", "Nightmare", "nightmare/nightmare" )
	{
		Stunned = new Move( "stunned", MoveKind.Show, "Combat/Stunned/Combat_Stunned_In", "Combat/Stunned/Combat_Stunned", "Combat/Stunned/Combat_Stunned", "Combat/Stunned/Combat_Stunned_Out" ),
		Idle = "Combat/Idle/Combat_Idle_A",
		Walk = "Combat/Walk/Combat_Walk_Forward",
		Run = "Combat/Run/Combat_Run_Forward",
		// Bent low, for where there's a ceiling
		Stances = new[] { new Stance( "Crouch/Idle/Crouch_Idle_A", "Crouch/Walk/Crouch_Walk_Forward", "Crouch/Run/Crouch_Run_Forward" ) { RunsAllWays = false } },
		Notice = Show( "Combat/taunt/Combat_Taunt" ),
		Flinches = Shows( "Combat/Hit/Combat_SmallHit_Front" ),
		Staggers = Shows( "Combat/Hit/Combat_MediumHit_Front_A" ),
		Deaths = Shows( "Combat/Death/Combat_Death" ),
	};

	public static readonly Rig Poltergeist = new( "poltergeist", "Poltergeist", "poltergeist/poltergeist" )
	{
		Stunned = new Move( "stunned", MoveKind.Show, "Combat/Stunned/Combat_Stunned_In", "Combat/Stunned/Combat_Stunned_Loop", "Combat/Stunned/Combat_Stunned_Loop", "Combat/Stunned/Combat_Stunned_Loop", "Combat/Stunned/Combat_Stunned_Loop", "Combat/Stunned/Combat_Stunned_Out" ),
		Idle = "Combat/Idle/Combat_Idle_A",
		Walk = "Combat/Walk/Combat_Walk_Forward",
		Run = "Combat/Run/Combat_Run_Forward",
		Loose = new[] { "rope" },
		Flinches = Shows( "Combat/Hit/MediumHit_Torso_Front_LR_A" ),
		Staggers = Shows( "Combat/Hit/MediumHit_Torso_Front_A", "Combat/Hit/MediumHit_Torso_Front_B" ),
		Deaths = Shows( "Combat/Death/Combat_Death_A" ),
		Glooed = Shows( "Combat/GloodPose/Glood_Pose_A", "Combat/GloodPose/Glood_Pose_B", "Combat/GloodPose/Glood_Pose_C" ),
		BreaksOut = Show( "Combat/Goo/Combat_Goo_Out" ),
		// It rears up, hangs there, and shrinks back as it comes down
		Jumps = Air( "air_jump", 2, "Combat/Lift/Combat_Lift_A@0_22" ),
		Falls = Air( "air_fall", 0.4f, "Combat/Lift/Combat_Lift_A@22_40" ),
		Lands = Air( "air_land", 1.3f, "Combat/Nullwave/Combat_Nullwave_React_A@3_29" ),
	};

	public static readonly Rig Weaver = new( "weaver", "Weaver", "weaver/weaver" )
	{
		Stunned = new Move( "stunned", MoveKind.Show, "Stunned/Stunned_In_Weaver", "Stunned/Stunned_Weaver", "Stunned/Stunned_Weaver", "Stunned/Stunned_Out_Weaver" ),
		Idle = "Idle/Idle_A",
		Loose = new[] { "rope" },
		Notice = Show( "detect_player_front/Detect_Player_Front" ),
		Fidgets = Shows( "distractor_tendcoral_a/Distractor_TendCoral_A" ),
		Flinches = Shows( "Hit/MediumHit_Front_B" ),
		Staggers = Shows( "Hit/MediumHit_Front_A" ),
		Deaths = Shows( "death/Death_Explode" ),
		Glooed = Shows( "GloodPose/Glood_Pose_A", "GloodPose/Glood_Pose_B", "GloodPose/Glood_Pose_C" ),
	};

	public static readonly Rig Telepath = new( "telepath", "Telepath", "telepath/telepath" )
	{
		Stunned = new Move( "stunned", MoveKind.Show, "Combat/Stunned/Combat_Stunned_In_Telepath", "Combat/Stunned/Combat_Stunned_Telepath", "Combat/Stunned/Combat_Stunned_Telepath", "Combat/Stunned/Combat_Stunned_Out_Telepath" ),
		Idle = "Relaxed/Idle/Relaxed_Idle_A_Empty",
		Loose = new[] { "rope", "cone", "hinge" },
		Notice = Show( "Combat/Detect/Combat_Detect_Player" ),
		Flinches = Shows( "Hit/Combat_MediumHit_Front_B" ),
		Staggers = Shows( "Hit/Combat_MediumHit_Front_A" ),
		Deaths = Shows( "death/Death_Explode" ),
		BreaksOut = Show( "Combat/BreakGloo/Combat_BreakGloo" ),
	};

	public static readonly Rig Cystoid = new( "cystoid", "Cystoid", "cystoid/cystoid" )
	{
		Idle = "Combat/Explode/Combat_Explode_In",
	};

	public static readonly Rig Nest = new( "cystoidnest", "CystoidNest", "cystoidnest/cystoidnest_floor" )
	{
		Idle = "Relaxed/Idle/Floor_Idle",
	};

	public static readonly Rig NestWall = new( "cystoidnestwall", "CystoidNest", "cystoidnest/cystoidnest_wall" )
	{
		Idle = "Relaxed/Idle/Wall_Idle",
	};

	public static readonly Rig NestCeiling = new( "cystoidnestceiling", "CystoidNest", "cystoidnest/cystoidnest_ceiling" )
	{
		Idle = "Relaxed/Idle/Ceiling_Idle",
	};

	public static readonly Rig ApexTentacle = new( "apextentacle", "ApexTentacle", "apextentacle/apextentacle_0_8x50" )
	{
		Tentacle = true,
		Idle = TentacleBend.Sway,
	};
}

/// <summary>
/// Where in a scene of the game some animations are, in frames of theirs. Several creatures may be in the same place in it, and
/// still are once each has been taken out of there.
/// </summary>
/// <param name="Path">How the names of the animations begin.</param>
/// <param name="Bone">What takes the body along.</param>
/// <param name="From">When it's where it is to begin from.</param>
/// <param name="Upright">When it stands, so that it can be told which way.</param>
/// <param name="Turns">From when on it turns to wherever it looks at the end.</param>
internal sealed record Staging( string Path, string Bone, int From, int Upright, int Turns, int Until );
