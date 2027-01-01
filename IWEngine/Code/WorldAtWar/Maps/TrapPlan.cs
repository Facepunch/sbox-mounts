namespace IWEngine.WorldAtWar;

/// <summary>A lever that sets off a trap.</summary>
/// <param name="Angles">How the lever hangs, as the game writes it.</param>
/// <param name="Turn">How far it goes when someone pulls it.</param>
sealed record LeverPlan( Vector3 Counter, PartPlan Handle, Vector3 Angles, float Turn );

/// <param name="Glow">Where its light comes from, or null when another one is enough for both.</param>
sealed record TrapLampPlan( PartPlan Shape, Transform? Glow );

/// <summary>The log in the swamp that swings around, and where its machinery makes noise.</summary>
sealed record FloggerPlan( PartPlan Log, PartPlan Pulley, Vector3[] Motors, Vector3[] Blades, Vector3[] Switches );

/// <summary>Something that kills zombies for a while once someone pays for it, and everyone else who gets too close.</summary>
/// <param name="Area">Whoever is in this shape gets hurt.</param>
/// <param name="Doors">It only works once one of these is open. Null when it always does.</param>
/// <param name="Points">Where lightning comes out of the ground, and whether it's heard there.</param>
/// <param name="Machine">What powers it, on maps that show it.</param>
/// <param name="Sparks">Where the machine and its lever crackle.</param>
sealed record TrapPlan( string Id, int Cost, float OnTime, float RestTime, bool NeedsPower, string[] Doors, LeverPlan[] Levers, TrapLampPlan[] Lamps, PartPlan Area )
{
	const int ElectricCost = 1000, FloggerCost = 750;
	const float CounterHeight = 50;

	public (Transform At, bool Hums)[] Points { get; init; } = [];
	public PartPlan Machine { get; init; }
	public (string Effect, Transform At)[] Sparks { get; init; } = [];
	/// <summary>What says that it's ready again.</summary>
	public Vector3? Speaker { get; init; }
	public FloggerPlan Flogger { get; init; }
	public string GreenGlow { get; init; } = "misc/fx_zombie_zapper_light_green";
	public string RedGlow { get; init; } = "misc/fx_zombie_zapper_light_red";

	public IEnumerable<PartPlan> Parts => Levers.Select( x => x.Handle ).Concat( Lamps.Select( x => x.Shape ) ).Append( Machine ).Append( Flogger?.Log ).Append( Flogger?.Pulley ).Where( x => x is not null );

	/// <param name="part">Takes something out of the scenery.</param>
	public static TrapPlan[] Read( Dictionary<string, string>[] things, string map, Func<Dictionary<string, string>, PartPlan> part )
	{
		string get( Dictionary<string, string> thing, string key ) => thing.GetValueOrDefault( key );
		var named = things.Where( x => x.ContainsKey( "targetname" ) ).ToLookup( x => x["targetname"] );
		var linked = things.Where( x => x.ContainsKey( "script_linkname" ) && get( x, "classname" ) == "script_model" ).ToLookup( x => x["script_linkname"] );
		Vector3 place( string name ) => named[name].FirstOrDefault() is { } thing ? MapLayout.PlaceOf( thing ).Position : Vector3.Zero;
		string[] doors( string flag ) => things.Where( x => get( x, "script_flag" ) == flag && get( x, "targetname" )?.StartsWith( "zombie_" ) == true && x.ContainsKey( "target" ) ).Select( x => x["target"] ).Distinct().ToArray();
		LeverPlan lever( Dictionary<string, string> trigger, Dictionary<string, string> handle, float turn ) => new( MapLayout.PlaceOf( trigger ).Position - Vector3.Up * CounterHeight, handle is null ? null : part( handle ), handle is null ? Vector3.Zero : MapLayout.Numbers( get( handle, "angles" ) ), turn );
		// In the swamp, something else says where the light of a lamp is
		TrapLampPlan swampLamp( Dictionary<string, string> lamp ) => new( part( lamp ), new Transform( get( lamp, "target" ) is { } at && named[at].Any() ? place( at ) : MapLayout.PlaceOf( lamp ).Position, Rotation.From( 0, 270, 0 ) ) );

		var traps = new List<TrapPlan>();
		var triggers = things.Where( x => get( x, "classname" ) == "trigger_use" && (get( x, "targetname" ) is "gas_access" or "elec_trap_trig" || get( x, "targetname" )?.EndsWith( "_electric_trap" ) == true) && x.ContainsKey( "target" ) );
		foreach ( var group in triggers.GroupBy( x => x["target"] ).ToArray() )
		{
			var first = group.First();
			if ( named[group.Key].FirstOrDefault( x => get( x, "classname" ) == "trigger_multiple" ) is not { } area ) continue;
			var side = get( first, "script_string" ) ?? "";
			var levers = group.Select( x => lever( x, get( x, "script_linkto" ) is { } to ? linked[to].FirstOrDefault() : null, map == "verruckt" && side == "north" ? -180 : 180 ) ).ToArray();
			var lamps = map switch
			{
				"verruckt" => named[$"zapper_light_{side}"].Select( x => new TrapLampPlan( part( x ), null ) ).ToArray(),
				"der_riese" => named[$"zapper_light_{side}"].Select( x => MapLayout.Numbers( get( x, "angles" ) ) is var turn ? new TrapLampPlan( part( x ), new Transform( MapLayout.PlaceOf( x ).Position, Rotation.From( turn.x - 90, turn.y, turn.z ) ) ) : null ).ToArray(),
				_ => named[side].Select( swampLamp ).ToArray()
			};
			// One light is enough for the two lamps in a doorway, on the side of the lever
			if ( map == "verruckt" && lamps.Length > 0 )
			{
				var near = lamps.MinBy( x => x.Shape.At.Position.Distance( levers[0].Counter ) );
				lamps = lamps.Select( x => x == near ? x with { Glow = new Transform( x.Shape.At.Position, Rotation.From( 0, 270, 0 ) ) } : x ).ToArray();
			}
			var flag = side switch { "warehouse" => "enter_warehouse_building", "wuen" => "enter_wnuen_building", _ => null };
			traps.Add( new( $"trap_{group.Key}", ElectricCost, 25, map == "shi_no_numa" ? 90 : 25, map != "shi_no_numa", flag is null ? null : doors( flag ), levers, lamps, part( area ) )
			{
				Points = named[group.Key].Where( x => get( x, "classname" ) == "script_struct" ).Select( x => (MapLayout.PlaceOf( x ), map != "verruckt" || x.ContainsKey( "script_sound" )) ).ToArray(),
				Machine = named[$"zap_machine_{side}"].FirstOrDefault() is { } machine ? part( machine ) : null,
				Sparks = new[] { ("misc/fx_zombie_zapper_powerbox_on", $"zapper_fx_{side}"), ("misc/fx_zombie_zapper_wall_control_on", $"zapper_switch_fx_{side}") }
					.Where( x => named[x.Item2].Any() ).Select( x => (x.Item1, MapLayout.PlaceOf( named[x.Item2].First() )) ).ToArray(),
				Speaker = map switch { "verruckt" => place( "loudspeaker" ), "shi_no_numa" => place( "speaker_by_log" ), _ => null },
				GreenGlow = map == "der_riese" ? "maps/zombie/fx_zombie_light_glow_green" : "misc/fx_zombie_zapper_light_green",
				RedGlow = map == "der_riese" ? "maps/zombie/fx_zombie_light_glow_red" : "misc/fx_zombie_zapper_light_red"
			} );
		}

		var pulls = named["pendulum_buy_trigger"].ToArray();
		if ( pulls.Length > 0 && named["pen_dmg_trigger"].FirstOrDefault() is { } reach && get( reach, "target" ) is { } log && named[log].FirstOrDefault() is { } body )
		{
			var pulley = get( body, "target" ) is { } wheel ? named[wheel].FirstOrDefault() : null;
			// The one on the other side makes it turn the other way
			var levers = pulls.OrderBy( x => get( x, "script_noteworthy" ) ).Select( x => lever( x, named[get( x, "target" ) ?? ""].FirstOrDefault(), 180 ) ).ToArray();
			traps.Add( new( "trap_flogger", FloggerCost, 30, 45.5f, false, doors( "nw_magic_box" ), levers, named["pendulum_light"].Select( swampLamp ).ToArray(), part( reach ) )
			{
				Speaker = place( "speaker_by_log" ),
				Flogger = new( part( body ), pulley is null ? null : part( pulley ), [place( "engine_loop_left" ), place( "engine_loop_right" )], [place( "blade_left" ), place( "blade_right" )], [place( "switch_left" ), place( "switch_right" )] )
			} );
		}
		return [.. traps];
	}
}
