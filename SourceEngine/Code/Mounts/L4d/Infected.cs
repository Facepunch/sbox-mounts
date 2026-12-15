namespace Source1.Valve;

public sealed partial class Left4Dead
{
	protected internal override string[] VoicePatterns( string prefix, VoiceLine line ) => InfectedVoice( line );

	/// <summary>The common infected's sound scripts: the charging scream, the hit grunt, death and idle breathing.</summary>
	internal static string[] InfectedVoice( VoiceLine line ) => line switch
	{
		VoiceLine.Alert or VoiceLine.AlertNpc => ["{0}.Rage"],
		VoiceLine.Pain => ["{0}.Shot"],
		VoiceLine.Death => ["{0}.Die"],
		VoiceLine.Idle => ["{0}.Wander"],
		_ => []
	};
}
