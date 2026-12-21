namespace Quake.Mods.Rogue;

[Hide]
public sealed class AlternateAmmoPickup : AmmoPickup
{
	[Property] public string PlasmaGun { get; set; }
	[Property] public string Nailgun { get; set; }
	[Property] public string SuperNailgun { get; set; }
	[Property] public string GrenadeLauncher { get; set; }
	[Property] public string RocketLauncher { get; set; }

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		var added = base.OnAdding( inventory );
		if ( !GameObject.IsDestroyed ) return added;
		var loadout = inventory.GetOrAddComponent<AlternateLoadout>();
		if ( PlasmaGun is not null )
		{
			loadout.Cells = AmmoType;
			loadout.Plasma = PlasmaGun;
		}
		else if ( RocketLauncher is not null )
		{
			loadout.Rockets = AmmoType;
			loadout.MultiGrenade = GrenadeLauncher;
			loadout.MultiRocket = RocketLauncher;
		}
		else
		{
			loadout.Nails = AmmoType;
			loadout.Standard = Nailgun;
			loadout.Super = SuperNailgun;
		}

		foreach ( var gun in inventory.Items.OfType<Weapon>().ToArray() )
			loadout.Unlock( inventory, gun );
		return added;
	}
}

[Hide]
public sealed class AlternateLoadout : Component
{
	[Property] public string Plasma { get; set; }
	[Property] public BaseAmmoResource Cells { get; set; }
	[Property] public BaseAmmoResource Nails { get; set; }
	[Property] public BaseAmmoResource Rockets { get; set; }
	[Property] public string Standard { get; set; }
	[Property] public string Super { get; set; }
	[Property] public string MultiGrenade { get; set; }
	[Property] public string MultiRocket { get; set; }

	internal void Unlock( BaseInventoryComponent inventory, Weapon gun )
	{
		var (path, ammo) = gun switch
		{
			Nailgun { Lava: false } nail => (nail.Super ? Super : Standard, Nails),
			Launcher launcher when launcher.GetType() == typeof(Launcher) => (launcher.Grenade ? MultiGrenade : MultiRocket, Rockets),
			Thunderbolt => (Plasma, Cells),
			_ => default
		};
		if ( path is null || !ammo.IsValid() || inventory.GetAmmo( ammo ) <= 0 ) return;
		if ( inventory.Items.OfType<Weapon>().Any( item => item.PrimaryAmmoType == ammo && (gun, item) switch { (Nailgun a, Nailgun b) => a.Super == b.Super, (Launcher a, Launcher b) => a.Grenade == b.Grenade, (Thunderbolt, PlasmaGun) => true, _ => false } ) ) return;
		var reserve = inventory.GetAmmo( ammo );
		inventory.Pickup( path );
		inventory.SetAmmo( ammo, reserve );
	}
}
