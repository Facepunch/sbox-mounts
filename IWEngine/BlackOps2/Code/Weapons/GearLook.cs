using BlackOps2.Formats;

namespace BlackOps2;

/// <summary>What something that players put down looks like.</summary>
/// <param name="Clips">How long each of its moves is.</param>
/// <param name="Top">The part of it that aims, which is on its own, and where it turns.</param>
sealed record GearLook( Model Model, Dictionary<string, float> Clips, BBox Bounds, Model Top, Vector3 Pivot );

/// <summary>The game's names and numbers for what players can put down.</summary>
static class Gears
{
	public static string ModelOf( Device gear ) => gear switch
	{
		Device.Turbine => "p6_anim_zm_buildable_turbine",
		Device.Turret => "p6_anim_zm_buildable_turret",
		Device.Trap => "p6_anim_zm_buildable_etrap",
		Device.Springpad => "p6_anim_zm_buildable_tramplesteam",
		Device.Subwoofer => "t6_wpn_zmb_subwoofer",
		Device.Chopper => "t6_wpn_zmb_chopper",
		Device.Drone => "veh_t6_dlc_zm_quadrotor",
		_ => null
	};

	public static string ClipsOf( Device gear ) => gear switch { Device.Turbine => "o_zombie_buildable_turbine_", Device.Springpad => "o_zombie_buildable_tramplesteam_", Device.Chopper => "o_zmb_chopper_", _ => null };
	/// <summary>The bone of the part that turns to aim.</summary>
	public static string TopOf( Device gear ) => gear == Device.Turret ? "tag_aim" : null;

	public static string TitleOf( Device gear ) => gear switch { Device.Trap => "Electric Trap", Device.Springpad => "Trample Steam", Device.Subwoofer => "Subsurface Resonator", Device.Chopper => "Head Chopper", Device.Drone => "Maxis Drone", Device.Shield => "Zombie Shield", _ => gear.ToString() };

	/// <summary>How much it takes until it's broken: seconds, or kills for those that only wear out by killing.</summary>
	public static float LifeOf( Device gear ) => gear switch { Device.Turbine => 1200, Device.Springpad => 28, Device.Subwoofer => 45, Device.Chopper => 42, Device.Shield => 1500, Device.Drone => 80, _ => 60 };

	/// <summary>It only works next to a Turbine.</summary>
	public static bool NeedsPower( Device gear ) => gear is Device.Turret or Device.Trap or Device.Subwoofer;
}
