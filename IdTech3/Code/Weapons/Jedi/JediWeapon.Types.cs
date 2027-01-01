namespace IdTech3.jedi;

// Separate component types preserve inventory identity and saved weapon types.
[Title( "Stun Baton" )]
public sealed class JediStunBatonWeapon : JediWeapon
{
	public override JediWeaponId WeaponId => JediWeaponId.StunBaton;
}

[Title( "Blaster Pistol" )]
public sealed class JediBlasterPistolWeapon : JediWeapon
{
	public override JediWeaponId WeaponId => JediWeaponId.BlasterPistol;
}

[Title( "E-11 Blaster Rifle" )]
public sealed class JediBlasterWeapon : JediWeapon
{
	public override JediWeaponId WeaponId => JediWeaponId.Blaster;
}

[Title( "Tenloss Disruptor Rifle" )]
public sealed class JediDisruptorWeapon : JediWeapon
{
	public override JediWeaponId WeaponId => JediWeaponId.Disruptor;
}

[Title( "Wookiee Bowcaster" )]
public sealed class JediBowcasterWeapon : JediWeapon
{
	public override JediWeaponId WeaponId => JediWeaponId.Bowcaster;
}

[Title( "Imperial Heavy Repeater" )]
public sealed class JediRepeaterWeapon : JediWeapon
{
	public override JediWeaponId WeaponId => JediWeaponId.Repeater;
}

[Title( "DEMP2" )]
public sealed class JediDemp2Weapon : JediWeapon
{
	public override JediWeaponId WeaponId => JediWeaponId.Demp2;
}

[Title( "Golan Arms Flechette" )]
public sealed class JediFlechetteWeapon : JediWeapon
{
	public override JediWeaponId WeaponId => JediWeaponId.Flechette;
}

[Title( "Merr-Sonn Missile System" )]
public sealed class JediRocketLauncherWeapon : JediWeapon
{
	public override JediWeaponId WeaponId => JediWeaponId.RocketLauncher;
}

[Title( "Thermal Detonator" )]
public sealed class JediThermalWeapon : JediWeapon
{
	public override JediWeaponId WeaponId => JediWeaponId.Thermal;
}

[Title( "Trip Mine" )]
public sealed class JediTripMineWeapon : JediWeapon
{
	public override JediWeaponId WeaponId => JediWeaponId.TripMine;
}

[Title( "Det Pack" )]
public sealed class JediDetPackWeapon : JediWeapon
{
	public override JediWeaponId WeaponId => JediWeaponId.DetPack;
}

[Title( "Concussion Rifle" )]
public sealed class JediConcussionWeapon : JediWeapon
{
	public override JediWeaponId WeaponId => JediWeaponId.Concussion;
}

[Title( "Bryar Pistol" )]
public sealed class JediBryarWeapon : JediWeapon
{
	public override JediWeaponId WeaponId => JediWeaponId.Bryar;
}
