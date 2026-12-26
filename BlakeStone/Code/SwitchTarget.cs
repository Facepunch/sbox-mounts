namespace BlakeStone;

internal enum SwitchAction { Ignore, Hatch, Damage, Chase, Alert }

internal static class SwitchTarget
{
	// NPCFirstSightingBStone has a narrower list than ordinary sight detection.
	internal static SwitchAction Action( string kind, bool patrol, string state )
	{
		if ( state is "die" or "dead" ) return SwitchAction.Ignore;
		return kind switch
		{
			"podegg" => SwitchAction.Hatch,
			"floatingbomb" or "volatiletransport" => patrol ? SwitchAction.Chase : SwitchAction.Damage,
			"rentacop" or "scientist" or "swat" or "goldstern" or "proguard" or
			"spidermutant" or "breatherbeast" or "cyborgwarrior" or "reptilianwarrior" or
			"aciddragon" or "mechguardian" or "liquid" or "geneticguard" or "mutanthuman1" or
			"mutanthuman2" or "lcanalien" or "scanalien" or "gurney" or "pod" => SwitchAction.Alert,
			_ => ActorData.All[kind].Crate ? SwitchAction.Damage : SwitchAction.Ignore
		};
	}
}
