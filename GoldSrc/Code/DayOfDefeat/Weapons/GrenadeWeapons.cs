using GoldSrc.HalfLife;

namespace GoldSrc.DayOfDefeat;

[Title( "Mk II Hand Grenade" ), Category( "Day of Defeat" )]
[WeaponPickup( "grenade", "ammo_agrens", 3, WeaponBucket.Explosive, 0, ClassName = "handgrenade", SelectionBucket = 4, Weight = 1, Mount = "dod" )]
public sealed class HandGrenade : DayOfDefeatGrenadeWeapon;

[Title( "Mills Bomb" ), Category( "Day of Defeat" )]
[WeaponPickup( "mills", "ammo_agrens", 3, WeaponBucket.Explosive, 1, SelectionBucket = 4, Weight = 1, Mount = "dod" )]
public sealed class MillsBomb : DayOfDefeatGrenadeWeapon;

[Title( "Stick Grenade" ), Category( "Day of Defeat" )]
[WeaponPickup( "stick", "ammo_ggrens", 3, WeaponBucket.Explosive, 2, ClassName = "stickgrenade", SelectionBucket = 4, Weight = 1, Mount = "dod" )]
public sealed class StickGrenade : DayOfDefeatGrenadeWeapon;

[Title( "Live Mk II Hand Grenade" ), Category( "Day of Defeat" )]
[WeaponPickup( "grenade", null, 0, WeaponBucket.Explosive, 3, ClassName = "handgrenade_ex", SelectionBucket = 4, Weight = 1, Mount = "dod" )]
public sealed class LiveHandGrenade : LiveGrenadeWeapon;

[Title( "Live Mills Bomb" ), Category( "Day of Defeat" )]
[WeaponPickup( "mills", null, 0, WeaponBucket.Explosive, 4, ClassName = "mills_ex", SelectionBucket = 4, Weight = 1, Mount = "dod" )]
public sealed class LiveMillsBomb : LiveGrenadeWeapon;

[Title( "Live Stick Grenade" ), Category( "Day of Defeat" )]
[WeaponPickup( "stick", null, 0, WeaponBucket.Explosive, 5, ClassName = "stickgrenade_ex", SelectionBucket = 4, Weight = 1, Mount = "dod" )]
public sealed class LiveStickGrenade : LiveGrenadeWeapon;
