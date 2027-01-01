using System.Text.RegularExpressions;

namespace IWEngine.WorldAtWar;

/// <summary>A pad that brings people to the mainframe.</summary>
/// <param name="At">In its middle, which decides who is near.</param>
/// <param name="Wire">What a spark follows from the mainframe to here, a tenth of a second for each step.</param>
/// <param name="Sounds">Where its parts are, and the names of their sounds.</param>
sealed record PadPlan( Vector3 At, Vector3 Counter, Vector3 Help, Vector3[] Wire, (string Sound, Vector3 At)[] Sounds, (string Sound, Vector3 At)[] Loops );

/// <summary>A lamp on the maps on the wall, which shows whether a pad is linked.</summary>
/// <param name="Pad">The number of the pad, or -1 for the mainframe.</param>
/// <param name="Way">Where its glow points.</param>
sealed record LampPlan( int Pad, PartPlan Shape, Vector3 Way );

/// <summary>An effect that the scripts of a map set off by a number.</summary>
sealed record NumberedEffect( int Number, string Name, Transform At, float Delay );

/// <summary>The teleporters of Der Riese, and the door that they open.</summary>
sealed record TeleportPlan
{
	const string CoreName = "trigger_teleport_core", DoorName = "pack_door";
	/// <summary>Names of the lamps when they're off, on and linked.</summary>
	public const string LampOff = "zombie_zapper_cagelight", LampRed = "zombie_zapper_cagelight_red", LampGreen = "zombie_zapper_cagelight_green";
	/// <summary>What people use is this much higher than their feet.</summary>
	const float CounterHeight = 20;
	const int MostSteps = 200;

	public PadPlan[] Pads { get; init; }
	public Vector3 Core { get; init; }
	public Vector3 CoreCounter { get; init; }
	public (string Sound, Vector3 At)[] CoreSounds { get; init; }
	/// <summary>What hums once everything is linked.</summary>
	public (string Sound, Vector3 At)[] CoreLoops { get; init; }
	/// <summary>Where people end up, and the dark rooms that they see on the way.</summary>
	public Transform[] Arrivals { get; init; }
	public Transform[] Rooms { get; init; }
	public PartPlan Door { get; init; }
	public PartPlan[] DoorWalls { get; init; }
	public LampPlan[] Lamps { get; init; }
	/// <summary>Where a present waits after a trip, and where hounds come from for those who travel too much.</summary>
	public Vector3 Present { get; init; }
	public Vector3 Hounds { get; init; }
	public Vector3 PackSight { get; init; }
	public NumberedEffect[] Effects { get; init; }

	public IEnumerable<PartPlan> Parts => Lamps.Select( x => x.Shape ).Concat( DoorWalls ).Append( Door );

	/// <summary>Null for maps without teleporters.</summary>
	/// <param name="part">Takes something out of the scenery.</param>
	public static TeleportPlan Read( ILookup<string, Dictionary<string, string>> named, string zone, Func<string, string> readFile, Func<Dictionary<string, string>, PartPlan> part )
	{
		if ( named[CoreName].FirstOrDefault() is not { } core || named[DoorName].FirstOrDefault() is not { } door ) return null;
		static Vector3 place( Dictionary<string, string> thing ) => thing is null ? Vector3.Zero : MapLayout.PlaceOf( thing ).Position;
		Vector3 first( string name ) => place( named[name].FirstOrDefault() );
		(string, Vector3)[] sounds( string name ) => named[name].Where( x => x.ContainsKey( "script_sound" ) ).Select( x => (x["script_sound"], place( x )) ).ToArray();
		Transform[] places( string name ) => Enumerable.Range( 0, 4 ).Select( x => named[$"{name}_{x}"].FirstOrDefault() ).Where( x => x is not null ).Select( MapLayout.PlaceOf ).ToArray();

		Vector3[] wire( string name )
		{
			var points = new List<Vector3>();
			while ( name is not null && points.Count < MostSteps && named[name].FirstOrDefault() is { } step )
			{
				points.Add( place( step ) );
				name = step.GetValueOrDefault( "target" );
			}
			return [.. points];
		}

		var pads = Enumerable.Range( 0, 3 ).Where( x => named[$"trigger_teleport_pad_{x}"].Any() ).Select( x =>
		{
			var at = first( $"trigger_teleport_pad_{x}" );
			return new PadPlan( at, at - Vector3.Up * CounterHeight, first( $"tele_help_{x}" ), wire( $"pad_{x}_wire" ), sounds( $"telepad_{x}" ), sounds( $"telepad_{x}_looper" ) );
		} ).ToArray();

		var guides = named["map_fx_guide_struct"].Select( MapLayout.PlaceOf ).ToArray();
		var lamps = new[] { (-1, "r"), (0, "0"), (1, "1"), (2, "2") }.SelectMany( x => named[$"sm_light_tp_{x.Item2}"].Select( y =>
		{
			var shape = part( y );
			return new LampPlan( x.Item1, shape, guides.Length == 0 ? Vector3.Forward : guides.MinBy( z => z.Position.Distance( shape.At.Position ) ).Rotation.Forward );
		} ) ).ToArray();

		var middle = place( core );
		return pads.Length < 3 ? null : new()
		{
			Pads = pads,
			Core = middle,
			CoreCounter = middle - Vector3.Up * CounterHeight,
			CoreSounds = sounds( "homepad" ),
			CoreLoops = [("homepad_power_loop", first( "homepad_power_looper" )), ("break_arc", first( "homepad_breaker" ))],
			Arrivals = places( "origin_teleport_player" ),
			Rooms = places( "teleport_room" ),
			Door = part( door ),
			DoorWalls = named[$"{DoorName}_clip"].Select( part ).ToArray(),
			Lamps = lamps,
			Present = first( "teleporter_powerup" ),
			Hounds = first( "special_dog_spawner" ),
			PackSight = first( "packapunch_see" ),
			Effects = ReadEffects( readFile( $"maps/createfx/{zone}_fx.gsc" ), readFile( $"maps/{zone}_fx.gsc" ) )
		};
	}

	static NumberedEffect[] ReadEffects( string placed, string names )
	{
		var files = new Dictionary<string, string>();
		foreach ( Match line in Regex.Matches( names ?? "", """_effect\[\s*"([^"]+)"\s*\]\s*=\s*loadfx\s*\(\s*"([^"]+)"\s*\)""", RegexOptions.IgnoreCase ) ) files[line.Groups[1].Value] = line.Groups[2].Value;
		var found = new List<NumberedEffect>();
		foreach ( var block in (placed ?? "").Split( "ent = " ).Skip( 1 ) )
		{
			string get( string key ) => Regex.Match( block, $"""\[\s*"{key}"\s*\]\s*=\s*([^;]+);""" ) is { Success: true } match ? match.Groups[1].Value.Trim( ' ', '"', '(', ')' ).Replace( ",", " " ) : "";
			if ( !int.TryParse( get( "exploder" ), out int number ) || !files.TryGetValue( get( "fxid" ), out var file ) ) continue;
			var turn = MapLayout.Numbers( get( "angles" ) );
			float.TryParse( get( "delay" ), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float delay );
			found.Add( new( number, file, new Transform( MapLayout.Numbers( get( "origin" ) ), Rotation.From( turn.x, turn.y, turn.z ) ), delay ) );
		}
		return [.. found];
	}
}
