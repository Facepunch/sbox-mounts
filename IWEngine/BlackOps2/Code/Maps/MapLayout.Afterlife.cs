using BlackOps2.Formats;

namespace BlackOps2;

/// <summary>A box that only the dead can switch on, by shocking it.</summary>
/// <param name="Machine">The perk machine that works from then on, by our name.</param>
/// <param name="Barrier">The door that opens.</param>
/// <param name="Drop">Where something useful appears.</param>
/// <param name="ForRide">It powers the cable car. Two of them do, and one is enough.</param>
sealed record ShockPlan( string Id, Transform At, string Machine, string Barrier, Vector3? Drop, bool ForRide );

/// <summary>Something only the living can't walk through.</summary>
sealed record VeilPlan( string Model, ZoneBrush[] Blocks, Transform At );

// What the prison has for those who died, and the way off it
sealed partial class MapLayout
{
	const string ShockModel = "p6_zm_al_shock_box_off", ShockName = "afterlife_interact", PanelName = "docks_panel", VeilName = "afterlife_door", SparkName = "afterlife_trigger", GateName = "cable_puzzle_gate";
	const string ChairTrigger = "trigger_electric_chair_", ChairName = "electric_chair_", WakeName = "nml_telepoint_";

	internal const string ShockShape = ShockModel, ChairShape = "p6_zm_al_electric_chair";

	public ShockPlan[] Shocks { get; private init; } = [];
	public VeilPlan[] Veils { get; private init; } = [];
	/// <summary>Where someone can die on purpose.</summary>
	public Transform[] Sparks { get; private init; } = [];
	/// <summary>Electric chairs, and where to stand to use each.</summary>
	public (Transform At, Vector3 Counter)[] Chairs { get; private init; } = [];
	/// <summary>Where people wake up after the plane has crashed.</summary>
	public Transform[] Wakes { get; private init; } = [];

	/// <summary>The gates at the docks, that nobody pays for.</summary>
	static BarrierPlan FindGates( ILookup<string, Dictionary<string, string>> named )
	{
		var gates = new[] { "_01", "_02" }.Select( x => named[GateName + x].FirstOrDefault() ).Where( x => x is not null ).ToArray();
		if ( gates.Length == 0 ) return null;
		return new( GateName, 0, false, gates.Select( x => new BarrierPart( x["model"], null, Place( x ), Place( x ) with { Rotation = Place( x ).Rotation * Rotation.FromYaw( 95 ) }, null ) ).ToArray(), gates.Select( x => Point( x ) + Vector3.Up * 40 ).ToArray(), false ) { NeedsShock = true };
	}

	static ShockPlan[] FindShocks( Dictionary<string, string>[] entities, ILookup<string, Dictionary<string, string>> named, BarrierPlan[] barriers )
	{
		var shocks = new List<ShockPlan>();
		foreach ( var box in entities.Where( x => Get( x, "model" ) == ShockModel ) )
		{
			var (name, at) = (Get( box, "script_string" ), Place( box ));
			if ( Get( box, "targetname" ) == PanelName )
			{
				shocks.Add( new( name, at, null, GateName, null, false ) );
				continue;
			}
			if ( Get( box, "script_noteworthy" ) == "afterlife_door_shock_box" )
			{
				if ( barriers.Where( x => x.NeedsShock && x.Id != GateName ).MinBy( x => x.Counters.Min( y => y.Distance( at.Position ) ) ) is { } door ) shocks.Add( new( $"door {door.Id}", at, null, door.Id, null, false ) );
				continue;
			}
			if ( Get( box, "targetname" ) != ShockName ) continue;
			var machine = name switch { "sleight_on" => "speed_cola", "electric_cherry_on" => "electric_cherry", "deadshot_on" => "deadshot", "doubletap_on" => "double_tap", "juggernog_on" => "juggernog", _ => null };
			var drop = name switch { "intro_powerup_activate" => "powerup_start", "cell_1_powerup_activate" => "powerup_cell_1", "cell_2_powerup_activate" => "powerup_cell_2", _ => null };
			Vector3? place = drop is not null && named[drop].FirstOrDefault() is { } spot ? Point( spot ) : null;
			bool rides = name.StartsWith( "gondola_powered_on" );
			// The others belong to traps, which aren't there
			if ( machine is not null || place is not null || rides ) shocks.Add( new( name, at, machine, null, place, rides ) );
		}
		return shocks.ToArray();
	}

	static (Transform, Vector3)[] FindChairs( ILookup<string, Dictionary<string, string>> named ) =>
		Enumerable.Range( 1, 4 ).Select( x => (Chair: named[ChairName + x].FirstOrDefault(), Trigger: named[ChairTrigger + x].FirstOrDefault()) ).Where( x => x.Chair is not null && x.Trigger is not null ).Select( x => (Place( x.Chair ), Point( x.Trigger )) ).ToArray();
}
