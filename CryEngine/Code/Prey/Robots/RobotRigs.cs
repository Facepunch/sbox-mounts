namespace Prey;

/// <summary>The skeletons of the game's robots, and how those move.</summary>
internal static class RobotRigs
{
	/// <summary>What a robot's idle can turn into: ready for anything, or not itself.</summary>
	public const int Alert = 0, Twisted = 1;

	/// <summary>What a turret's can: standing open, or hanging down.</summary>
	public const int Open = 0, Slumped = 1;

	public const string Yaw = "aim_yaw", Pitch = "aim_pitch";

	static Rig Operator( string folder, string character ) => new( folder.ToLowerInvariant(), folder, character )
	{
		Root = "Robots",
		Carrier = "cog_jnt",
		Idle = "Relaxed/Idle/Relaxed_Idle",
		Moods = new[] { "Idle/Idle_A", "Corrupted/Corrupted_Idle_A" },
		// By where the hit came from: ahead, behind, its left and its right
		Staggers = Rig.Shows( "MediumHit/MediumHit_Front_A", "MediumHit/MediumHit_Back_A", "MediumHit/MediumHit_Left_A", "MediumHit/MediumHit_Right_A" ),
		Deaths = Rig.Shows( "Death/Death_Explode" ),
	};

	public static readonly Rig Science = Operator( "OperatorScience", "operatorscience/operatorscience" ) with
	{
		Added = new[] { "Combat/Melee/Combat_Melee_Probe_In", "Combat/Melee/Combat_Melee_Probe_Extended", "Combat/Melee/Combat_Melee_Probe_Out" },
	};

	public static readonly Rig Engineer = Operator( "OperatorEngineer", "operatorengineer/operatorengineer" ) with
	{
		Added = new[] { "Combat/Melee/Combat_Melee_Torch_In", "Combat/Melee/Combat_Melee_Torch_Extended", "Combat/Melee/Combat_Melee_Torch_Attack_A" },
	};

	public static readonly Rig Military = Operator( "OperatorMilitary", "operatormilitary/operatormilitary" );

	public static readonly Rig Turret = new( "turret", "Turret", "turret/turret" )
	{
		Root = "Robots",
		Idle = "Turret_Idle_Close",
		Moods = new[] { "Turret_Idle", "Turret_Broken" },
		Settles = Slumped,
		Added = new[] { "Turret_Recoil" },
		Aims = new Aim[] { new( Yaw, "arm03_jnt", true, -90, 90 ), new( Pitch, "arm04_jnt", false, -60, 25 ) },
	};
}
