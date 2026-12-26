namespace Source1.Valve;

public sealed partial class Left4Dead
{
	protected internal override string[] VoicePatterns( string prefix, VoiceLine line ) => InfectedVoice( prefix, line );

	/// <summary>
	/// The common infected's sound scripts: the charging scream, the hit grunt, death and idle breathing; the Hunter's
	/// (HunterZombie) its alert shriek, pain, death and the growl it makes with no one to hunt; the Smoker's
	/// (SmokerZombie) the cough it gives spotting a target, pain, death and its breathing.
	/// </summary>
	internal static string[] InfectedVoice( string prefix, VoiceLine line ) => prefix switch
	{
		"HunterZombie" => line switch
		{
			VoiceLine.Alert or VoiceLine.AlertNpc => ["{0}.Alert"],
			VoiceLine.Pain => ["{0}.Pain"],
			VoiceLine.Death => ["{0}.Death"],
			VoiceLine.Idle => ["{0}.Growl"],
			_ => []
		},
		"SmokerZombie" => line switch
		{
			VoiceLine.Alert or VoiceLine.AlertNpc => ["{0}.Recognize"],
			VoiceLine.Pain => ["{0}.Pain"],
			VoiceLine.Death => ["{0}.Death"],
			VoiceLine.Idle => ["{0}.Breathe"],
			_ => []
		},
		"BoomerZombie" or "HulkZombie" or "WitchZombie" or "ChargerZombie" or "SpitterZombie" or "JockeyZombie" => line switch
		{
			VoiceLine.Alert or VoiceLine.AlertNpc when prefix == "WitchZombie" => ["{0}.Rage"],
			VoiceLine.Alert or VoiceLine.AlertNpc when prefix == "HulkZombie" => ["{0}.Yell"],
			VoiceLine.Alert or VoiceLine.AlertNpc => ["{0}.Alert"],
			VoiceLine.Pain => ["{0}.Pain"],
			VoiceLine.Death when prefix == "BoomerZombie" => ["{0}.Detonate"],
			VoiceLine.Death when prefix is "HulkZombie" or "WitchZombie" => ["{0}.Die"],
			VoiceLine.Death => ["{0}.Death"],
			VoiceLine.Idle when prefix == "WitchZombie" => ["{0}.Despair"],
			VoiceLine.Idle when prefix == "BoomerZombie" => ["{0}.Gurgle"],
			VoiceLine.Idle => ["{0}.Voice"],
			_ => []
		},
		_ => CommonVoice( line )
	};

	static string[] CommonVoice( VoiceLine line ) => line switch
	{
		VoiceLine.Alert or VoiceLine.AlertNpc => ["{0}.Rage"],
		VoiceLine.Pain => ["{0}.Shot"],
		VoiceLine.Death => ["{0}.Die"],
		VoiceLine.Idle => ["{0}.Wander"],
		_ => []
	};
}
