namespace Quake.Mods.Rogue;

internal sealed record Ammunition( string Entity, string Title, string Box, int Small, int Capacity, string Icon )
	: Ammo( Entity, Title, Box, Small, Capacity, Icon )
{
	private static readonly Ammunition LavaNails = new( "item_lava_spikes", "Lava nails", "lnail", 25, 200, "r_ammolava" );
	private static readonly Ammunition MultiRockets = new( "item_multi_rockets", "Multi-rockets", "mrock", 5, 100, "r_ammomulti" );
	private static readonly Ammunition Plasma = new( "item_plasma", "Plasma", "plas", 6, 100, "r_ammoplasma" );
	internal static readonly Ammunition[] Variants =
	[
		LavaNails,
		MultiRockets,
		Plasma
	];

	internal override AmmoPickup AddPickup( GameObject go, GameMount mount, string game )
	{
		var pickup = go.AddComponent<AlternateAmmoPickup>();
		if ( this == LavaNails )
		{
			pickup.Nailgun = mount.WeaponPath( game, Gun.LavaNail );
			pickup.SuperNailgun = mount.WeaponPath( game, Gun.SuperLavaNail );
		}
		else if ( this == MultiRockets )
		{
			pickup.GrenadeLauncher = mount.WeaponPath( game, Gun.MultiGrenade );
			pickup.RocketLauncher = mount.WeaponPath( game, Gun.MultiRocket );
		}
		else pickup.PlasmaGun = mount.WeaponPath( game, Gun.Plasma );
		return pickup;
	}
}
