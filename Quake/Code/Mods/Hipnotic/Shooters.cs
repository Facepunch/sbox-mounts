namespace Quake.Mods.Hipnotic;

internal static class Shooters
{
	internal static void Configure( string game, SpikeTrap trap, int flags )
	{
		if ( !string.Equals( System.IO.Path.GetFileName( game ), "hipnotic", System.StringComparison.OrdinalIgnoreCase ) ) return;

		if ( trap.Kind == SpikeTrap.ProjectileKind.Laser ) trap.AutomaticSpeed = 600;
		if ( (flags & 16) != 0 )
		{
			trap.FireSound = trap.ImpactSound = null;
			trap.Ricochets = null;
		}
	}
}
