namespace Quake.Mods.MachineGames;

internal static class Corpse
{
	private static readonly (string Model, int Frame)[] Poses =
	[
		("demon", 53), ("dog", 16), ("dog", 25), ("enforcer", 54), ("enforcer", 65), ("fish", 38),
		("hknight", 53), ("hknight", 62), ("knight", 85), ("knight", 96), ("ogre", 125), ("ogre", 135),
		("shalrath", 22), ("shambler", 93), ("soldier", 17), ("soldier", 28), ("wizard", 53),
		("player", 49), ("player", 60), ("player", 69), ("player", 84), ("player", 93), ("player", 102),
		("h_demon", 0), ("h_dog", 0), ("h_guard", 0), ("h_hellkn", 0), ("h_knight", 0), ("h_mega", 0),
		("h_ogre", 0), ("h_player", 0), ("h_shal", 0), ("h_shams", 0), ("h_wizard", 0), ("h_zombie", 0),
		("gib1", 0), ("gib2", 0), ("gib3", 0)
	];

	internal static bool TryGetPose( int style, out (string Model, int Frame) pose )
	{
		pose = (uint)style < Poses.Length ? Poses[style] : default;
		return pose.Model is not null;
	}
}
