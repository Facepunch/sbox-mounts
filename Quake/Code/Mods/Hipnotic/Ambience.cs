namespace Quake.Mods.Hipnotic;

internal static class Ambience
{
	internal static string Sound( string entity ) => entity switch
	{
		"ambient_humming" => "sound/ambient/humming.wav",
		"ambient_rushing" => "sound/ambient/rushing.wav",
		"ambient_running_water" => "sound/ambient/runwater.wav",
		"ambient_fan_blowing" => "sound/ambient/fanblow.wav",
		"ambient_waterfall" => "sound/ambient/waterfal.wav",
		"ambient_riftpower" => "sound/ambient/riftpowr.wav",
		_ => null
	};
}
