namespace IdTech3.jedi;

// Multiplayer values: grayj/Jedi-Academy, codemp/game/bg_weapons.c and g_weapon.c.
// Source units are retained, as in the model and map importers.
public enum JediWeaponId
{
	StunBaton, BlasterPistol, Blaster, Disruptor, Bowcaster, Repeater, Demp2, Flechette, RocketLauncher, Thermal, TripMine, DetPack, Concussion, Bryar, Saber
}

public sealed record JediWeaponDefinition(
	JediWeaponId Id, string Title, string Model, string SoundDirectory, string Ammo, int PickupAmmo,
	int PrimaryCost, int PrimaryMilliseconds, int SecondaryCost, int SecondaryMilliseconds,
	int ChargeInterval, int ChargeCost, int MaxCharge, int AltChargeInterval, int AltChargeCost, int AltMaxCharge,
	int Damage, int Speed, int AltDamage, int AltSpeed )
{
	public string PrefabPath => $"weapons/{Id.ToString().ToLowerInvariant()}.prefab";
	public string ModelPath => $"mount://jediacademy/models/weapons2/{Model}.vmdl";
	public bool Charges( bool secondary, bool zoomed = false ) => Id switch
	{
		JediWeaponId.Bryar or JediWeaponId.Demp2 or JediWeaponId.RocketLauncher => secondary,
		JediWeaponId.Bowcaster => !secondary,
		JediWeaponId.Thermal => true,
		JediWeaponId.Disruptor => !secondary && zoomed,
		_ => false
	};
	public int Cost( bool secondary, float seconds )
	{
		int interval = secondary ? AltChargeInterval : ChargeInterval;
		int maximum = secondary ? AltMaxCharge : MaxCharge;
		int increment = secondary ? AltChargeCost : ChargeCost;
		// Charging subtracts periodically before release, then pays the normal shot cost.
		int charged = interval > 0 ? (int)(Math.Min( Math.Max( seconds * 1000, 0 ), maximum ) / interval) * increment : 0;
		return (secondary ? SecondaryCost : PrimaryCost) + charged;
	}
}

public static class JediWeapons
{
	[field: SkipHotload]
	public static IReadOnlyList<JediWeaponDefinition> All
	{
		get;
	} = new JediWeaponDefinition[]
	{
		new( JediWeaponId.Saber, "Lightsaber", "saber/saber_w.glm", "saber", "none", 0, 0, 600, 0, 300, 0, 0, 0, 0, 0, 0, 35, 0, 0, 0 ),
		new( JediWeaponId.StunBaton, "Stun Baton", "stun_baton/baton_w.glm", "baton", "none", 0, 0, 400, 0, 400, 0, 0, 0, 0, 0, 0, 20, 0, 20, 0 ),
		new( JediWeaponId.BlasterPistol, "Blaster Pistol", "blaster_pistol/blaster_pistol_w.glm", "bryar", "blaster", 100, 0, 800, 0, 800, 0, 0, 0, 0, 0, 0, 10, 1600, 10, 1600 ),
		new( JediWeaponId.Blaster, "E-11 Blaster Rifle", "blaster_r/blaster_w.glm", "blaster", "blaster", 100, 2, 350, 3, 150, 0, 0, 0, 0, 0, 0, 20, 2300, 20, 2300 ),
		new( JediWeaponId.Disruptor, "Tenloss Disruptor Rifle", "disruptor/disruptor_w.glm", "disruptor", "powercell", 100, 5, 600, 6, 1300, 0, 0, 0, 200, 3, 1700, 30, 0, 130, 0 ),
		new( JediWeaponId.Bowcaster, "Wookiee Bowcaster", "bowcaster/bowcaster_w.glm", "bowcaster", "powercell", 100, 5, 1000, 5, 750, 400, 5, 1700, 0, 0, 0, 50, 1300, 50, 1300 ),
		new( JediWeaponId.Repeater, "Imperial Heavy Repeater", "heavy_repeater/heavy_repeater_w.glm", "repeater", "metal_bolts", 100, 1, 100, 15, 800, 0, 0, 0, 0, 0, 0, 14, 1600, 60, 1100 ),
		new( JediWeaponId.Demp2, "DEMP2", "demp2/demp2_w.glm", "demp2", "powercell", 100, 8, 500, 6, 900, 0, 0, 0, 250, 3, 2100, 35, 1800, 8, 0 ),
		new( JediWeaponId.Flechette, "Golan Arms Flechette", "golan_arms/golan_arms_w.glm", "flechette", "metal_bolts", 100, 10, 700, 15, 800, 0, 0, 0, 0, 0, 0, 12, 3500, 60, 1050 ),
		new( JediWeaponId.RocketLauncher, "Merr-Sonn Missile System", "merr_sonn/merr_sonn_w.glm", "rocket", "rockets", 3, 1, 900, 2, 1200, 0, 0, 0, 0, 0, 0, 100, 900, 100, 450 ),
		new( JediWeaponId.Thermal, "Thermal Detonator", "thermal/thermal_w.glm", "thermal", "thermal", 4, 1, 800, 1, 400, 0, 0, 0, 0, 0, 0, 70, 900, 70, 900 ),
		new( JediWeaponId.TripMine, "Trip Mine", "laser_trap/laser_trap_w.glm", "laser_trap", "tripmine", 3, 1, 800, 1, 400, 0, 0, 0, 0, 0, 0, 100, 256, 100, 512 ),
		new( JediWeaponId.DetPack, "Det Pack", "detpack/det_pack_proj.glm", "detpack", "detpack", 3, 1, 800, 0, 400, 0, 0, 0, 0, 0, 0, 100, 300, 0, 0 ),
		new( JediWeaponId.Concussion, "Concussion Rifle", "concussion/c_rifle_w.glm", "concussion", "metal_bolts", 50, 40, 800, 50, 1200, 0, 0, 0, 0, 0, 0, 75, 3000, 25, 0 ),
		new( JediWeaponId.Bryar, "Bryar Pistol", "briar_pistol/briar_pistol_w.glm", "bryar", "blaster", 100, 2, 400, 2, 400, 0, 0, 0, 200, 1, 1500, 10, 1600, 85, 1600 ),
	};
	public static JediWeaponDefinition Get( JediWeaponId id ) => All.First( x => x.Id == id );
	public static int AmmoLimit( string name ) => name switch { "rockets" => 25, "thermal" or "tripmine" or "detpack" => 10, "none" => 0, _ => 300 };
	public static string AmmoPath( string name ) => $"mount://jediacademy/ammo/{name}.ammo";
}
