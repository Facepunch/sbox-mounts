using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Prey;

/// <summary>Which of the game's effects a robot has, and when, by the game's own names.</summary>
internal static class RobotDress
{
	const string Robots = "Characters.Robots.", Generic = Robots + "OperatorGeneric.", Turret = Robots + "Turret.";

	public const string Explosion = Generic + "DeathExplosion_00", Surge = Generic + "Electrical.SurgeHit_00", Failing = Generic + "Electrical.ElectricalDeath_00", AirJet = Generic + "AirJetBooster_01",
		LaserImpact = Robots + "OperatorMilitary.LaserBeamImpact_00", ZapImpact = Robots + "OperatorScience.ElectricalImpact_World_00", MedicalScan = Robots + "OperatorMedical.Scanner_00",
		MuzzleFlash = Turret + "MuzzleFlash", Shell = Turret + "ShellEject_00", Corrupt = "OperatorCorrupted", OnHit = "OperatorGeneric_OnHit", Levitators = "OperatorEngineer_Levitators", TurretBurst = Turret + "DeathExplosion_00";

	static string Build( RobotKind kind ) => kind.Rig == RobotRigs.Military ? "OperatorMilitary" : kind.Rig == RobotRigs.Engineer ? "OperatorEngineer" : kind.Look.Contains( "medical", StringComparison.OrdinalIgnoreCase ) ? "OperatorMedical" : "OperatorScience";

	/// <summary>How it shows that it's damaged, or null when it's whole.</summary>
	public static string State( RobotKind kind, RobotStage stage )
	{
		if ( kind.IsTurret )
			return stage switch { RobotStage.Damaged => "Turret_Damaged", RobotStage.Disabled => "Turret_Disabled", _ => null };
		return stage switch { RobotStage.Damaged => $"{Build( kind )}_DamageState_0", RobotStage.Disabled => $"{Build( kind )}_DamageState_1", _ => null };
	}

	public static string Destroyed( RobotKind kind ) => kind.IsTurret ? "Turret_Destroyed" : $"{Build( kind )}_DamageState_2";
	public static string Stunned( RobotKind kind ) => kind.IsTurret ? "Turret_Electrified" : "OperatorGeneric_Stunned";

	public static bool Corrupted( Robot robot ) => !robot.Kind.IsTurret && robot.Kind.Side == RobotSide.Corrupted;

	public static IEnumerable<string> All( RobotKind kind )
	{
		foreach ( var stage in new[] { RobotStage.Damaged, RobotStage.Disabled } )
			yield return State( kind, stage );
		yield return Destroyed( kind );
		yield return Stunned( kind );
		if ( kind.IsTurret )
		{
			yield return MuzzleFlash;
			yield return Shell;
			yield return TurretBurst;
			yield break;
		}
		foreach ( var name in new[] { OnHit, Levitators, Explosion, Surge, Failing, AirJet } )
			yield return name;
		if ( kind.Side == RobotSide.Corrupted )
			yield return Corrupt;
		foreach ( var name in kind.Rig == RobotRigs.Military ? new[] { "OperatorMilitary_Laser_ChargeUp", "OperatorMilitary_Laser_MaintainFire_3P", LaserImpact }
			: kind.Rig == RobotRigs.Engineer ? new[] { "OperatorEngineer_Torch_Melee" } : new[] { "OperatorScience_ElectrodeActive", "OperatorScience_ElectrodeFiring", ZapImpact, MedicalScan } )
			yield return name;
	}
}
