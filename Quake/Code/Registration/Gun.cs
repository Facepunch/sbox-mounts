namespace Quake;

internal enum WeaponBucket { Melee = 0, Primary = 2, Shotgun = 3, Explosive = 4 }

internal sealed record Gun( string Name, string Title, string View, string World, string Ammo, int Rounds, float Delay, string Sound, string Icon, string WheelIcon, WeaponBucket Bucket, Vector3 Grip,
	int LastViewFrame = 6, int CycleFrames = 0, int FrameStride = 1 )
{
	internal static readonly Gun Shotgun = new( "shotgun", "Shotgun", "v_shot", "g_shot", "shell", 25, 0.5f, "weapons/guncock", "shotgun", "ww_shotgun1", WeaponBucket.Shotgun, new( -18, 0, 28 ) );
	internal static readonly Gun Double = new( "supershotgun", "Double-barreled Shotgun", "v_shot2", "g_shot", "shell", 5, 0.7f, "weapons/shotgn2", "sshotgun", "ww_shotgun2", WeaponBucket.Shotgun, new( -18, 0, 28 ) );
	internal static readonly Gun Nail = new( "nailgun", "Nailgun", "v_nail", "g_nail", "nail", 30, 0.1f, "weapons/rocket1i", "nailgun", "ww_nail1", WeaponBucket.Primary, new( -8, 0, 27 ), LastViewFrame: 8, CycleFrames: 8 );
	internal static readonly Gun SuperNail = new( "supernailgun", "Super Nailgun", "v_nail2", "g_nail2", "nail", 30, 0.1f, "weapons/spike2", "snailgun", "ww_nail2", WeaponBucket.Primary, new( -12, 0, 27 ), LastViewFrame: 8, CycleFrames: 8 );
	internal static readonly Gun Axe = new( "axe", "Axe", "v_axe", "backpack", null, 0, 0.5f, "weapons/ax1", null, "ww_axe", WeaponBucket.Melee, new( 13.8f, -7.5f, 6.5f ), LastViewFrame: 8 );
	internal static readonly Gun Lightning = new( "lightning", "Thunderbolt", "v_light", "g_light", "batt", 15, 0.1f, "weapons/lstart", "lightng", "ww_light", WeaponBucket.Primary, new( -12, 0, 27 ), LastViewFrame: 4, CycleFrames: 4 );
	internal static readonly Gun Grenade = new( "grenadelauncher", "Grenade Launcher", "v_rock", "g_rock", "rock", 5, 0.6f, "weapons/grenade", "rlaunch", "ww_rocket1", WeaponBucket.Explosive, new( -8, 0, 26 ) );
	internal static readonly Gun Rocket = new( "rocketlauncher", "Rocket Launcher", "v_rock2", "g_rock2", "rock", 5, 0.8f, "weapons/sgun1", "srlaunch", "ww_rocket2", WeaponBucket.Explosive, new( -12, 0, 27 ) );
	internal static readonly Gun Laser = new( "laser_gun", "Laser Cannon", "v_laserg", "g_laserg", "batt", 30, 0.1f, "hipweap/laserg", "laser", "ui_h_weapon_laser", WeaponBucket.Primary, new( -10, 0, 24 ), LastViewFrame: 5, CycleFrames: 2, FrameStride: 3 );
	internal static readonly Gun LavaNail = Nail with { Name = "lava_nailgun", Title = "Lava Nailgun", View = "v_lava", Ammo = "lnail", Icon = "r_lava", WheelIcon = "ui_r_weapon_lava" };
	internal static readonly Gun SuperLavaNail = SuperNail with { Name = "lava_super_nailgun", Title = "Lava Super Nailgun", View = "v_lava2", Ammo = "lnail", Icon = "r_superlava", WheelIcon = "ui_r_weapon_superlava" };
	internal static readonly Gun Mjolnir = new( "mjolnir", "Mjolnir", "v_hammer", "g_hammer", "batt", 30, 0.7f, "hipweap/mjoltink", "mjolnir", "ui_h_weapon_mjolnir", WeaponBucket.Melee, new( 0, 0, 0 ), LastViewFrame: 4 );
	internal static readonly Gun MultiRocket = Rocket with { Name = "multi_rocket", Title = "Multi-Rocket Launcher", View = "v_multi2", Ammo = "mrock", Icon = "r_multirock", WheelIcon = "ui_r_weapon_multirock" };
	internal static readonly Gun MultiGrenade = Grenade with { Name = "multi_grenade", Title = "Multi-Grenade Launcher", View = "v_multi", Ammo = "mrock", Icon = "r_gren", WheelIcon = "ui_r_weapon_gren" };
	internal static readonly Gun Plasma = Lightning with { CycleFrames = 0, Name = "plasma", Title = "Plasma Gun", View = "v_plasma", Ammo = "plas", Delay = 1, Sound = "plasma/fire", Icon = "r_plasma", WheelIcon = "ui_r_weapon_plasma" };
	internal static readonly Gun Proximity = Grenade with { Name = "proximity_gun", Title = "Proximity Gun", View = "v_prox", World = "g_prox", Sound = "hipweap/proxbomb", Icon = "prox", WheelIcon = "ui_h_weapon_gren" };
	internal static readonly Gun[] Types = [Axe, Shotgun, Double, Nail, SuperNail, Grenade, Rocket, Lightning, Laser, LavaNail, SuperLavaNail, Mjolnir, MultiRocket, MultiGrenade, Plasma, Proximity];
	internal static readonly Dictionary<string, Gun> ByClass = Types.ToDictionary( gun => $"weapon_{gun.Name}", System.StringComparer.Ordinal );
	internal bool IsLavaNail => this == LavaNail || this == SuperLavaNail;
	internal bool IsNailgun => this == Nail || this == SuperNail || IsLavaNail;
	internal string AttackSample => $"sound/{Sound}.wav";
	internal bool HasLocalAssets( Dictionary<string, GameFiles.Entry> files ) =>
		files.ContainsKey( ViewModel ) || files.ContainsKey( WorldModel ) || files.ContainsKey( AttackSample )
		|| (Icon is not null && files.ContainsKey( $"wad/inv2_{Icon}.lmp" ));

	internal string ProjectileModel => this == Plasma ? "progs/plasma.mdl" : null;

	internal string Item => $"weapons/{Name}.prefab";
	internal string ViewModel => $"progs/{View}.mdl";
	internal string WorldModel => $"progs/{World}.mdl";
}
