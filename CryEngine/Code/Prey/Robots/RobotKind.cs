using System;
using System.Collections.Generic;
using System.Linq;

namespace Prey;

/// <summary>Whose side a robot is on when it's put there.</summary>
internal enum RobotSide { Friend, Foe, Corrupted }

/// <summary>What a robot does for people who ask it to. A Science Operator restores Psi in the game, which there's none of here.</summary>
internal enum RobotHelp { None, Health, Suit, Both }

/// <summary>What a robot has occasion to say something about.</summary>
public enum Bark
{
	Suspicious, Notice, Search, GaveUp, Taunt, Lost, Killed, Hurt, Death, Wander, Approach, Bump,
	ScanStart, ScanDone, ScanFail, Fine, Chat, Repaired, Charge, Deploy, Fallen, FallenDone, Taken, Carried,
	Flee, Power, Nightmare, Shocked, Stuck, Burned, Frightened, Dazed, Jammed, Lifted, Grabbed,
}

/// <summary>What a robot sounds like, by the game's own names for that.</summary>
internal sealed record RobotVoice( string Living )
{
	public string Hurt { get; init; } = "Play_Operator_Engineering_HitReact_Small";
	public string Reel { get; init; } = "Play_Operator_Engineering_HitReact";
	public string Death { get; init; }
	public string Notice { get; init; }
	public string Turn { get; init; } = "Play_Operator_Turn";
	public string Move { get; init; } = "Play_Operator_Loco_Mechanics_Short";
	public string Mood { get; init; }

	static RobotVoice Operator( string living, string name, string notice, string mood ) => new( living ) { Death = $"Play_Operator_{name}_Death", Notice = notice, Mood = mood };

	public static readonly RobotVoice Medical = Operator( "Play_Operator_Med_Exist_LP", "Medical", "Play_Operator_Medical_NoticePlayer", "Set_Switch_Operator_Sci" ),
		Science = Operator( "Play_Operator_Sci_Exist_LP", "Science", "Play_Operator_Science_Notice", "Set_Switch_Operator_Sci" ),
		Engineering = Operator( "Play_Operator_Engineering_Exist", "Engineering", "Play_Operator_Engineering_Notice_Player", "Set_Switch_Operator_Engineering" ),
		Military = Operator( "Play_Operator_Military_Exist_LP", "Military", "Play_Operator_Military_Notice_Player", "Set_Switch_Operator_Military" ) with { Turn = "Play_Operator_Military_Loco_Turn", Move = "Play_Operator_Military_Loco_Move" },
		CorruptMedical = Operator( "Play_Operator_Corrupted_LP_Science,Play_Operator_Corrupted_Med_Sparkle_LP", "Corrupted_Medical", "Play_Operator_Corrupted_Medical_Notice", "Set_Switch_Operator_Sci" ),
		CorruptScience = Operator( "Play_Operator_Corrupted_LP_Science", "Corrupted_Science", "Play_Operator_Corrupted_Science_Notice", "Set_Switch_Operator_Sci" ),
		CorruptEngineering = Operator( "Play_Operator_Engineering_Exist_Crpt", "Corrupted_Engineering", "Play_Operator_Corrupted_Engineering_Notice", "Set_Switch_Operator_Engineering" ),
		CorruptMilitary = Operator( "Play_Operator_Corrupted_LP", "Corrupted_Military", "Play_Operator_Corrupted_Military_Notice", "Set_Switch_Operator_Military" ) with { Turn = "Play_Operator_Military_Loco_Turn", Move = "Play_Operator_Military_Loco_Move" },
		Turret = new( (string)null ) { Hurt = null, Reel = null, Turn = null, Move = null, Death = "Play_Turret_Destroyed", Notice = "Play_Turret_Detect" };
}

/// <summary>A kind of robot. Sizes and speeds are in metres, and health and damage a tenth of the game's.</summary>
internal sealed record RobotKind( string Id, string Title, Rig Rig, string Character, float Health ) : CreatureKind( Id, Title, Rig, Character, Health )
{
	public RobotSide Side { get; init; }
	public RobotHelp Help { get; init; }

	/// <summary>With less health than this it shows, and with less than this it can barely go on.</summary>
	public float Damaged { get; init; }
	public float Disabled { get; init; }

	/// <summary>From how near to how far it keeps to whom it fights.</summary>
	public float Closest { get; init; } = 3;
	public float Farthest { get; init; } = 6;

	/// <summary>What it becomes once a Technopath has got to it.</summary>
	public string Falls { get; init; }

	public RobotVoice Voice { get; init; }

	/// <summary>The game's number for who speaks for it, or none. A January speaks as whichever Morgan there was.</summary>
	public ulong Speaks { get; init; }
	public ulong SpeaksToo { get; init; }

	/// <summary>The game's files with what it says and when, and how the names of the rules in them begin that are its own.</summary>
	public (string File, string Of)[] Lines { get; init; } = Array.Empty<(string, string)>();

	/// <summary>The kind that it looks like.</summary>
	public string Like { get; init; }
	public override string Look => Like ?? Id;

	public bool IsTurret => Rig == RobotRigs.Turret;

	/// <summary>It carries a lens that shows whose side it's on.</summary>
	public static readonly string[] LensColors = { "none", "blue", "green", "red", "orange" };
	public string LensOf( string color ) => IsTurret ? $"Objects/Characters/Robots/Turret/TurretLightColors/{color}_lightcolor.mtl" : $"Objects/Characters/Robots/OperatorLenColors/{color}_lenscolor.mtl";

	public override IEnumerable<string> LooseMaterials => LensColors.Select( LensOf );

	public override IEnumerable<Fitting> Fittings
	{
		get
		{
			if ( IsTurret )
			{
				yield return new Fitting( "lightattachment", "Objects/Characters/Robots/Turret/turretlens.cgf", LensOf( "blue" ) );
				yield break;
			}
			yield return new Fitting( "lightFront01", "Objects/Characters/Robots/Operator/lightfront01.cgf", LensOf( "blue" ) );
			yield return new Fitting( "lightBack01", "Objects/Characters/Robots/Operator/lightback01.cgf", LensOf( "blue" ) );
			if ( Rig == RobotRigs.Military )
				yield return new Fitting( "military_eye_front", "Objects/Characters/Robots/OperatorMilitary/operatormilitarylens.cgf", LensOf( "blue" ) );
		}
	}

	public override IEnumerable<Move> AllMoves => base.AllMoves.Concat( Showing );

	/// <summary>What it does when nothing else is going on, by name: "look", "scan", "reel".</summary>
	Move[] Showing => IsTurret ? turretShows : Rig == RobotRigs.Science ? scienceShows : Rig == RobotRigs.Engineer ? engineerShows : militaryShows;

	static Move Show( string name, params string[] clips ) => new( name, MoveKind.Show, clips );

	static Move[] Shows( params Move[] more ) => new[]
	{
		Show( "stunned", "Blinded/Blinded_A" ), Show( "dazed", "Hypnotized/Hypnotized_A" ), new Move( "scan", MoveKind.Scan, "Scan/Scan" ) { Rate = 1.6f, Far = 4.25f },
	}.Concat( more ).ToArray();

	static readonly Move drop = Show( "drop", "Relaxed/Drop/Relaxed_Drop" );

	static readonly Move[] scienceShows = Shows( Show( "look", "Relaxed/Distractor/Relaxed_Distractor_Inspect_A" ) ),
		engineerShows = Shows( Show( "look", "Relaxed/Distractors/Relaxed_Distractor_Inspect_A" ), Show( "lookup", "Relaxed/Distractors/Relaxed_Distractor_Inspect_High_A" ), drop ),
		militaryShows = Shows( Show( "look", "Relaxed/Distractors/Relaxed_Distractor_Inspect_A" ), Show( "lookup", "Relaxed/Distractors/Relaxed_Distractor_Inspect_B" ), Show( "hack", "Hacking/Hacking_In", "Hacking/Hacking_Loop", "Hacking/Hacking_Out" ), drop ),
		turretShows = { Show( "open", "Turret_Activating" ) with { Rate = 1.5f }, Show( "close", "Turret_Deactivating" ) with { Rate = 1.5f }, Show( "search", "Turret_Searching" ), Show( "recoil", "Turret_Recoil" ) };

	const string In = "Combat/Melee/Combat_Melee_", Ready = "Idle/Idle_A", Twisted = "Corrupted/Corrupted_Idle_A";

	/// <summary>A Military Operator's laser: either drawn across someone, or held on them as it slips aside.</summary>
	static readonly Move[] lasers =
	{
		new( "swipe", MoveKind.Beam, Ready, Ready, Ready ) { From = 0.6f, Until = 5, Bone = "muzzle_jnt", Damage = 20, Near = 1.5f, Far = 15, Rest = 7.5f, Radius = 0.12f, Sweep = 11, ShotTurn = 40 },
		new( "strafe", MoveKind.Beam, Ready, Ready ) { From = 0.6f, Until = 3.2f, Bone = "muzzle_jnt", Damage = 40, Near = 3, Far = 25, Rest = 6, Radius = 0.12f, Sweep = 3, ShotTurn = 28, Slips = 6 },
	};

	/// <summary>One that has fallen to a Technopath has only itself to throw.</summary>
	static readonly Move[] ram =
	{
		new( "ram", MoveKind.Ram, Twisted ) { From = 2.4f, Until = 5.4f, Damage = 50, Radius = 5, Near = 0, Far = 15, Rest = 8, Push = 9, ShotSpeed = 13, ShotTurn = 70 },
	};

	static Move Zap( float damage, float weight = 1 ) => new( "zap", MoveKind.Zap, $"{In}Probe_In", $"{In}Probe_Extended", $"{In}Probe_Out" )
		{ Hits = new[] { 0.05f }, Rate = 1.9f, Bone = "l_electrode_jnt", Damage = damage, Near = 1.5f, Far = 11.5f, Rest = 3.5f, Shot = ShotLook.Electric, Push = 3, Weight = weight };

	static readonly Move probe = new( "probe", MoveKind.Strike, $"{In}Probe_Attack_A_Fast" ) { Hits = new[] { 0.2f }, Bone = "l_electrode_jnt", Radius = 0.8f, Damage = 6, Far = 1.6f, Rest = 1.2f, Push = 3, Shot = ShotLook.Electric, Weight = 3 };

	static readonly Move torch = new( "torch", MoveKind.Flame, $"{In}Torch_In", $"{In}Torch_Attack_A", $"{In}Torch_Out" )
		{ Rate = 1.35f, From = 2, Until = 4, Bone = "muzzle_jnt", Damage = 10, Near = 0, Far = 3.6f, Radius = 22, Rest = 4 };

	const string Barks = "Ark/Dialog/DialogLogic/AI Barks/Operators/", Stories = "Ark/Dialog/DialogLogic/";
	const ulong MedicalVoice = 13680621263361476350, EngineerVoice = 13680621263375711419, ScienceVoice = 13680621263375711450, MilitaryVoice = 13680621263361476039;

	static (string, string)[] From( params string[] files ) => files.Select( x => (x, "") ).ToArray();

	/// <summary>A robot that floats. Its model hangs lower than where the game has it begin, by its arms.</summary>
	static RobotKind Floating( string id, string title, Rig rig, string character, float health )
	{
		float below = rig == RobotRigs.Engineer ? 0.36f : rig == RobotRigs.Military ? 0.32f : 0;
		return new RobotKind( id, title, rig, character, health )
		{
			Gait = Gait.Hover, Radius = 0.3f, Height = 1.1f + below, Mass = 60, WalkSpeed = 1.5f, RunSpeed = 4, Turn = 5, Hover = 0.85f - below, Lift = below,
		};
	}

	static RobotKind Medical( string id, string title, string character, float health = 80 ) => Floating( id, title, RobotRigs.Science, character, health ) with
	{
		Damaged = 65, Disabled = 32.5f, Help = RobotHelp.Health, Falls = "medicalcorrupted", Voice = RobotVoice.Medical, Speaks = MedicalVoice, Lines = From( $"{Barks}MedicalOperators.xml" ),
		Closest = 1, Farthest = 6, Moves = new[] { probe, Zap( 6 ) },
	};

	static RobotKind Science( string id, string title, string character, float health = 80 ) => Floating( id, title, RobotRigs.Science, character, health ) with
	{
		Damaged = 65, Disabled = 32.5f, Help = RobotHelp.Both, Falls = "sciencecorrupted", Voice = RobotVoice.Science, Speaks = ScienceVoice, Lines = From( $"{Barks}ScienceOperators.xml" ),
		Closest = 5, Farthest = 9, Moves = new[] { Zap( 8 ) },
	};

	static RobotKind Engineer( string id, string title, string character, float health = 80 ) => Floating( id, title, RobotRigs.Engineer, character, health ) with
	{
		Damaged = 65, Disabled = 32.5f, Help = RobotHelp.Suit, Falls = "engineeringcorrupted", Voice = RobotVoice.Engineering, Speaks = EngineerVoice, Lines = From( $"{Barks}EngineerOperators.xml" ),
		Closest = 2.4f, Farthest = 3.4f, Moves = new[] { torch },
	};

	static RobotKind Military( string id, string title, string character, RobotSide side = RobotSide.Foe ) => Floating( id, title, RobotRigs.Military, character, 200 ) with
	{
		Side = side, Damaged = 85, Disabled = 30, Falls = "militarycorrupted", Voice = RobotVoice.Military, Speaks = MilitaryVoice, Lines = From( $"{Barks}MilitaryOperators.xml" ),
		RunSpeed = 5, Turn = 6, Closest = 4.75f, Farthest = 7, Moves = lasers,
	};

	/// <summary>Someone in particular: tougher than others of their kind, and with something of their own to say.</summary>
	static RobotKind Known( RobotKind kind, float health, ulong voice = 0, params (string, string)[] lines ) => kind with
	{
		Health = health, Damaged = health * 0.7f, Disabled = health * 0.25f, Speaks = voice == 0 ? kind.Speaks : voice, Lines = voice == 0 ? kind.Lines : lines,
	};

	const string Med = "operatormedic/operatormedic", Sci = "operatorscience/operatorscience", Eng = "operatorengineer/operatorengineer", Mil = "operatormilitary/operatormilitary";
	const ulong JanuaryVoice = 0xBDDB548E5528101C, JanuaryVoiceToo = 0xBDDB548E55281033;

	public static readonly RobotKind[] All =
	{
		Medical( "medical", "Medical Operator", Med ),
		Engineer( "engineering", "Engineering Operator", Eng ),
		Science( "science", "Science Operator", Sci ),
		Military( "military", "Military Operator", Mil ),

		Medical( "medicalcorrupted", "Corrupted Medical Operator", Med ) with
		{
			Side = RobotSide.Corrupted, Help = RobotHelp.None, Falls = null, Like = "medical", Voice = RobotVoice.CorruptMedical, Lines = From( $"{Barks}MedicalOperators_Corrupted.xml" ),
			Closest = 5, Farthest = 10, Moves = new[] { probe, Zap( 10 ) },
		},
		Engineer( "engineeringcorrupted", "Corrupted Engineering Operator", Eng ) with
		{
			Side = RobotSide.Corrupted, Help = RobotHelp.None, Falls = null, Like = "engineering", Voice = RobotVoice.CorruptEngineering, Lines = From( $"{Barks}EgineerOperators_Corrupted.xml" ), RunSpeed = 4.5f,
		},
		Science( "sciencecorrupted", "Corrupted Science Operator", Sci ) with
		{
			Side = RobotSide.Corrupted, Help = RobotHelp.None, Falls = null, Like = "science", Voice = RobotVoice.CorruptScience, Lines = From( $"{Barks}ScienceOperators_Corrupted.xml" ),
			Closest = 8, Farthest = 11, Moves = new[] { Zap( 10 ) },
		},
		Military( "militarycorrupted", "Corrupted Military Operator", Mil, RobotSide.Corrupted ) with
		{
			Falls = null, Like = "military", Damaged = 80, Voice = RobotVoice.CorruptMilitary, Lines = From( $"{Barks}MilitaryOperators_Corrupted.xml" ), Closest = 4, Farthest = 12, Moves = ram,
		},

		Known( Science( "january", "January", "operatorjanuary/operatorjanuary" ), 150, JanuaryVoice, ($"{Stories}January/January_OfficeConvos.xml", "January: ClickMe Comments"), ($"{Stories}January/January_OfficeConvos.xml", "January: Loiter Comments, After Video"), ($"{Stories}January/January_OfficeConvos.xml", "Player Attacked January") ) with { SpeaksToo = JanuaryVoiceToo },
		Known( Science( "december", "December", "operatordecember/operatordecember" ), 150, JanuaryVoice, ($"{Stories}December/DecemberScenes.xml", "December ClickMe: After Giving KeyCode In NM Foyer") ) with { SpeaksToo = JanuaryVoiceToo },
		Known( Medical( "cazavor", "Cazavor", Sci ), 150, 15659330456341074553, ($"{Stories}Discrifle/CazavorOperator.xml", "") ) with { Like = "science" },
		Known( Science( "igwe", "Dayo Igwe", Sci ), 150, 13680621263361473654, ($"{Stories}Igwe/Igwe_AIReactions.xml", ""),
			($"{Stories}Igwe/Igwe_MorgansOffice.xml", "Igwe: Fallback Office Loiter Comments"), ($"{Stories}Igwe/Igwe_MorgansOffice.xml", "Igwe: ClickMe Comments, Just Rescued"), ($"{Stories}Igwe/Igwe_MorgansOffice.xml", "Igwe: ClickMe, SimLab Comments"),
			($"{Stories}Igwe/Igwe_MorgansOffice.xml", "Igwe: ClickMe Comments, No Hope of Escape") ) with { Like = "science" },
		Known( Engineer( "mikhaila", "Mikhaila Ilyushin", Eng ), 150, 13680621263361472617, ($"{Stories}Mikhaila/Mikhaila_AIReactions.xml", ""),
			($"{Stories}Mikhaila/MikhailaIlyushin_PowerPlant.xml", "Mikhaila Loiter Comments"), ($"{Stories}Mikhaila/MikhailaIlyushin_MorgansOffice.xml", "Mikhaila: ClickMe, Fallback Early Comments"),
			($"{Stories}Mikhaila/MikhailaIlyushin_MorgansOffice.xml", "Mikhaila: Fallback Loiter Comments") ) with { Like = "engineering" },
		Known( Science( "danielle", "Danielle Sho", Sci ), 150 ) with { Like = "science" },
		Known( Science( "tizzy", "Tizzy", Sci ), 150 ) with { Like = "science" },
		Known( Engineer( "skillet", "Skillet", Eng ), 150, 13680621263377303590, ($"{Stories}CrewQuarters/Luka_CrewKitchen.xml", "Skillet: OnUse"), ($"{Stories}CrewQuarters/Luka_CrewKitchen.xml", "Skillet: LoiterLines") ) with { Like = "engineering" },
		Known( Engineer( "softshell", "Softshell", Eng ), 150 ) with { Like = "engineering" },
		Known( Military( "sarah", "Sarah Elazar", Mil, RobotSide.Friend ), 200, 13680621263361472472, ($"{Stories}SarahElazar/Sarah_AIReactions.xml", ""),
			($"{Stories}CargoBay/Sarah_Elazar.xml", "Sarah: Loiter, Ready for Combat"), ($"{Stories}CargoBay/Sarah_Elazar.xml", "Sarah: Loiter Lines (Waiting for Turrets)"), ($"{Stories}CargoBay/Sarah_Elazar.xml", "Sarah: Loiter Lines (Battle Over)") ) with { Like = "military" },
		Known( Military( "kaspar", "Kaspar", "operatorkaspar/operatorkaspar" ), 200, 13680621263361476306, ($"{Stories}Commader Dahl/Kaspar_TechOfficer.xml", "") ),

		Turret( "turret", "Turret", RobotSide.Friend ),
		Turret( "turrethostile", "Hostile Turret", RobotSide.Foe ) with { Like = "turret" },
	};

	static RobotKind Turret( string id, string title, RobotSide side ) => new( id, title, RobotRigs.Turret, "turret/turret", 50 )
	{
		Side = side, Gait = Gait.Still, Radius = 0.27f, Height = 1.35f, Mass = 80, Turn = 8, Damaged = 40, Disabled = 20, Closest = 0, Farthest = 35,
		Voice = RobotVoice.Turret, Speaks = 13680621263383540281, Lines = From( "Ark/Dialog/DialogLogic/AI Barks/Turrets/PortableTurret.xml" ),
	};

	public static RobotKind Get( string id ) => All.FirstOrDefault( x => x.Id == id );
}
