namespace Quake.Mods.Rogue;

internal static class Scenery
{
	internal static string ModelFile( string type ) => type switch
	{
		"light_candle" => "progs/candle.mdl",
		"light_lantern" => "progs/lantern.mdl",
		_ => null
	};
}
