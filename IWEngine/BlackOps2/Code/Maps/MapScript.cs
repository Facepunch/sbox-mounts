using BlackOps2.Formats;

namespace BlackOps2;

/// <summary>Something that burns, drips or glows on a map.</summary>
/// <param name="Cue">The number that a script calls it by, or null if it's always there.</param>
sealed record StandingEffect( string Effect, Transform At, int? Cue );

/// <summary>What a map's scripts list: standing effects, sounds that never stop and the clips of its props.</summary>
sealed class MapScript
{
	const string Folder = "clientscripts/mp/", Server = "maps/mp/zm_", Common = "/zombies/", Patch = "_patch";

	public StandingEffect[] Effects { get; private init; } = [];
	/// <summary>Sounds that go on in one place.</summary>
	public (string Sound, Vector3 At)[] Loops { get; private init; } = [];
	/// <summary>Clips by the names that props have for them.</summary>
	public Dictionary<string, string> Clips { get; private init; } = [];
	/// <summary>What each kind of room sounds like.</summary>
	public Dictionary<string, string> Rooms { get; private init; } = [];

	/// <summary>Parts of the map that are next to each other, so zombies come from one when someone is in the other.</summary>
	public (string From, string To)[] Neighbors { get; private init; } = [];

	static Vector3? Point( object value ) => value is float[] { Length: 3 } v ? new Vector3( v[0], v[1], v[2] ) : null;

	/// <summary>Safe on any thread. They are kept in a file of their own, next to the map's.</summary>
	public static MapScript Read( GameMount game, MapKind kind )
	{
		if ( !game.HasZone( kind.Zone + Patch ) ) return new();
		var scripts = game.GetZone( kind.Zone + Patch ).Assets.ReadScripts( x => x.StartsWith( Folder ) && !x.Contains( Common ) ).ToArray();
		var paths = new Dictionary<string, string>();
		var clips = new Dictionary<string, string>();
		foreach ( var note in scripts.SelectMany( x => x.Notes ) )
		{
			if ( note.Value is not string text ) continue;
			if ( NameIn( note.Where, "level._effect[" ) is { } effect ) paths.TryAdd( effect, text );
			else if ( note.Where.Contains( "scr_anim[fxanim_props" ) && NameIn( note.Where, "][" ) is { } prop ) clips.TryAdd( prop, text );
		}

		var effects = new List<StandingEffect>();
		var places = new Dictionary<string, List<Vector3>>();
		foreach ( var script in scripts )
		{
			(string Name, Vector3? At, Vector3 Turn, int? Cue) now = default;
			foreach ( var note in script.Notes )
				switch ( note.Where )
				{
					case "ent":
						Add();
						now = (note.Value as string, null, default, null);
						break;
					case "ent.v[origin]": now.At = Point( note.Value ); break;
					case "ent.v[angles]": now.Turn = Point( note.Value ) ?? default; break;
					case "ent.v[exploder]": now.Cue = note.Value is float cue ? (int)cue : null; break;
				}
			Add();

			void Add()
			{
				if ( now.Name is null || now.At is not { } at || !kind.Has( at ) ) return;
				if ( !places.TryGetValue( now.Name, out var all ) ) places[now.Name] = all = [];
				all.Add( at );
				if ( paths.TryGetValue( now.Name, out var path ) ) effects.Add( new( path, new Transform( at, new Angles( now.Turn.x, now.Turn.y, now.Turn.z ).ToRotation() ), now.Cue ) );
			}
		}

		var calls = scripts.SelectMany( x => x.Calls ).ToArray();
		var loops = calls.Where( x => x.Name == "playloopat" && x.Args is [string, float[], ..] && !IsEvent( x.Within ) ).Select( x => ((string)x.Args[0], Point( x.Args[1] ).Value) ).Where( x => x.Item2 != Vector3.Zero && kind.Has( x.Item2 ) )
			.Concat( calls.Where( x => x.Name == "snd_play_auto_fx" && x.Args is [string, string, ..] ).SelectMany( x => places.GetValueOrDefault( (string)x.Args[0], [] ).Select( y => ((string)x.Args[1], y) ) ) ).ToArray();
		var rooms = new Dictionary<string, string>();
		foreach ( var call in calls.Where( x => x.Name == "setambientroomtone" && x.Args is [string, string { Length: > 0 }, ..] ) ) rooms.TryAdd( (string)call.Args[0], (string)call.Args[1] );
		return new() { Effects = effects.ToArray(), Loops = loops, Clips = clips, Rooms = rooms, Neighbors = ReadNeighbors( game, kind ) };
	}

	static (string, string)[] ReadNeighbors( GameMount game, MapKind kind ) =>
		game.GetZone( kind.Zone + Patch ).Assets.ReadScripts( x => x.StartsWith( Server ) && !x.Contains( Common ) ).SelectMany( x => x.Calls ).Where( x => x.Name == "add_adjacent_zone" && x.Args is [string, string, ..] )
			// Those with a fourth word only go one way
			.SelectMany( x => ((string From, string To))((string)x.Args[0], (string)x.Args[1]) is var pair && x.Args is [_, _, _, float and > 0, ..] ? [pair] : new[] { pair, (pair.To, pair.From) } ).Distinct().ToArray();

	/// <summary>Sounds that only some event starts.</summary>
	static bool IsEvent( string within ) => within.Contains( "callback" ) || within.Contains( "gondola" ) || within.Contains( "plane" ) || within.Contains( "song" );

	static string NameIn( string where, string after ) => where.LastIndexOf( after, StringComparison.Ordinal ) is >= 0 and var at && where.EndsWith( ']' ) ? where[(at + after.Length)..^1] : null;
}
