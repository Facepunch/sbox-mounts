using System.Globalization;
using System.Text.RegularExpressions;

namespace IWEngine.WorldAtWar;

/// <summary>When something in a map goes on: always, or only before or after someone throws the switch.</summary>
enum PowerNeed { None, Off, On }

/// <summary>An effect that belongs to a place in the map.</summary>
/// <param name="Age">How long it has been going on for when players come.</param>
/// <param name="Every">It starts anew after so many seconds, or never when this is 0.</param>
/// <param name="Delay">How long after the power comes on.</param>
sealed record PlacedEffect( string Name, Transform At, float Age, float Every, PowerNeed Power, float Delay );

/// <summary>A sound that belongs to a place.</summary>
/// <param name="Loops">It goes on. The others are heard once, or again and again when there is a wait.</param>
/// <param name="Least">The shortest wait until it's heard again.</param>
/// <param name="Effect">What can be seen along with it.</param>
sealed record PlacedSound( string Name, Vector3 At, bool Loops, float Least, float Most, PowerNeed Power, float Delay, string Effect );

/// <summary>Things that rattle when someone bumps into them.</summary>
sealed record BumpPlan( string Sound, PartPlan Area );

/// <summary>A red barrel, and the block that goes away with it.</summary>
sealed record BarrelPlan( PartPlan Shape, PartPlan Block );

enum SecretKind { Flush, Chair, Phone, Static, Once, Phono, Message, Meteor, Remark, Push, Trap, Treat, Radio, Stone }

/// <summary>Something that the makers of a map have hidden in it.</summary>
/// <param name="At">Where to use it.</param>
/// <param name="From">Where its sound comes from.</param>
/// <param name="Shot">It only cares about being shot.</param>
sealed record SecretPlan( string Id, SecretKind Kind, Vector3 At, Vector3 From, string Sound, bool Shot, PartPlan Area, PartPlan Shape );

/// <summary>What makes a map feel alive: smoke, fires and insects, sounds, red barrels and secrets.</summary>
sealed class ScenePlan
{
	public const string BrokenBarrel = "exploding_barrel_test_d", Song = "mx_eggs";
	const string Spark = "env/electrical/fx_elec_short_oneshot", Barrel = "explodable_barrel";
	const float CounterHeight = 50;
	const int MostSpots = 60;

	public PlacedEffect[] Effects { get; private init; }
	public PlacedSound[] Sounds { get; private init; }
	public BumpPlan[] Bumps { get; private init; }
	public BarrelPlan[] Barrels { get; private init; }
	public SecretPlan[] Secrets { get; private init; }
	/// <summary>What the radios play, one after another.</summary>
	public string[] Songs { get; private init; }
	/// <summary>Things that fly away when a certain secret is found, where they circle and where they go.</summary>
	public PartPlan[] Floaters { get; private init; }
	public Vector3[] FloatSpots { get; private init; }
	public Vector3 FlySpot { get; private init; }
	/// <summary>Where a message comes from, once all radios are on.</summary>
	public Vector3 Attic { get; private init; }
	/// <summary>What the wind sounds like everywhere, or null.</summary>
	public string Wind { get; private init; }
	/// <summary>Noises from somewhere around the player.</summary>
	public (string Sound, float Least, float Most, float Near, float Far)? Haunting { get; private init; }

	public IEnumerable<PartPlan> Parts => Barrels.SelectMany( x => new[] { x.Shape, x.Block } ).Concat( Secrets.Select( x => x.Shape ) ).Concat( Floaters ).Where( x => x is not null );

	/// <summary>Every sound that this map can make by itself, to have them ready.</summary>
	public IEnumerable<string> Names => Sounds.Select( x => x.Name ).Concat( Bumps.Select( x => x.Sound ) ).Concat( Secrets.Select( x => x.Sound ) ).Append( Wind ).Append( Haunting?.Sound )
		.Concat( ["toilet_flush", "chair", "phone_hook", "phone_dialtone", "dial_9", "dial_1", "riiing", "static_loop", "secret_message", "static", "phono_one", "phono_two", "phono_three", "radio_static", "meteor_affirm",
			"exp_barrel", "Ignition_redbarrel", "barrel_fuse", "flytrap_hit", "flytrap_creeper", "sam_fly_laugh", "sam_fly_act_0", "sam_fly_act_1", "object_hit", "sam_fly_first", "sam_fly_second", "sam_fly_last", "flytrap_loop", "flytrap_spin", "shoot_off"] )
		.Where( x => x is not null ).Distinct();

	/// <param name="readFile">Gives the game's scripts.</param>
	/// <param name="part">Takes something out of the scenery.</param>
	public static ScenePlan Read( Dictionary<string, string>[] things, MapKind kind, Func<string, string> readFile, Func<Dictionary<string, string>, PartPlan> part )
	{
		string get( Dictionary<string, string> thing, string key ) => thing?.GetValueOrDefault( key );
		var named = things.Where( x => x.ContainsKey( "targetname" ) ).ToLookup( x => x["targetname"] );
		Dictionary<string, string> first( string name ) => name is null ? null : named[name].FirstOrDefault();
		static Vector3 place( Dictionary<string, string> thing ) => thing is null ? Vector3.Zero : MapLayout.PlaceOf( thing ).Position;

		var barrels = named[Barrel].Where( x => get( x, "classname" ) == "script_model" ).ToArray().Select( x => new BarrelPlan( part( x ), first( get( x, "target" ) ) is { } block ? part( block ) with { IsWall = true } : null ) ).ToArray();
		var spots = new List<Vector3>();
		for ( var spot = first( "trap_ag_spot0" ); spot is not null && spots.Count < MostSpots; spot = first( get( spot, "target" ) ) ) spots.Add( place( spot ) );

		return new()
		{
			Effects = [.. ReadEffects( kind, readFile )],
			Sounds = [.. ReadSounds( things, named, kind )],
			Bumps = named["audio_bump_trigger"].Where( x => x.ContainsKey( "script_sound" ) ).ToArray().Select( x => new BumpPlan( x["script_sound"], part( x ) ) ).ToArray(),
			Barrels = barrels,
			Secrets = [.. ReadSecrets( named, kind, part )],
			Songs = Regex.Matches( new[] { $"clientscripts/{kind.Zone}_amb.csc", $"clientscripts/{kind.Zone}.csc" }.Select( readFile ).FirstOrDefault( x => x?.Contains( "add_song(" ) == true ) ?? "", """^\s*add_song\(\s*"([^"]+)"\s*\)""", RegexOptions.Multiline ).Select( x => x.Groups[1].Value ).ToArray(),
			Floaters = named["ee_floaty_stuff"].ToArray().Select( part ).ToArray(),
			FloatSpots = [.. spots],
			FlySpot = place( first( "trap_flyaway_spot" ) ),
			Attic = place( first( "speaker_in_attic" ) ),
			Wind = kind.Id == "der_riese" ? "ghost_wind" : null,
			Haunting = kind.Id switch { "shi_no_numa" => ("amb_spooky_2d", 5, 8, 300, 2000), "der_riese" => ("ember", 0.1f, 0.6f, 50, 150), _ => null }
		};
	}

	static IEnumerable<SecretPlan> ReadSecrets( ILookup<string, Dictionary<string, string>> named, MapKind kind, Func<Dictionary<string, string>, PartPlan> part )
	{
		int radio = 0;
		foreach ( var thing in named["kzmb"].ToArray() )
		{
			var shape = part( thing );
			yield return new( $"kzmb_{radio++}", SecretKind.Radio, shape.At.Position, shape.At.Position, null, true, null, shape );
		}
		SecretPlan make( string trigger, SecretKind what, string from = null, string sound = null, bool shot = false, string shape = null )
		{
			if ( named[trigger].FirstOrDefault() is not { } thing ) return null;
			var at = MapLayout.PlaceOf( thing ).Position;
			var source = from is null ? null : named[from].FirstOrDefault();
			return new( trigger, what, at - Vector3.Up * CounterHeight, source is null ? at : MapLayout.PlaceOf( source ).Position, sound, shot, part( thing ), shape is not null && named[shape].FirstOrDefault() is { } body ? part( body ) : null );
		}
		SecretPlan[] found = kind.Id switch
		{
			"verruckt" => [make( "toilet", SecretKind.Flush ), make( "dentist_chair", SecretKind.Chair )],
			"shi_no_numa" =>
			[
				make( "toilet", SecretKind.Phone ), make( "radio_one", SecretKind.Static, "radio_one_origin" ), make( "radio_two", SecretKind.Static, "radio_two_origin" ),
				make( "radio_three_trigger", SecretKind.Static, "radio_three_origin" ), make( "battle_radio_trigger", SecretKind.Once, "battle_radio_origin", "battle_message" ),
				make( "whisper_radio_trigger", SecretKind.Once, "whisper_radio_origin", "whisper_message" ), make( "book_trig", SecretKind.Once, "maniac_l", "maniac_l" ), make( "meteor", SecretKind.Stone, null, null, true )
			],
			"der_riese" =>
			[
				.. new[] { "one", "two", "three" }.Select( x => make( $"phono_{x}", SecretKind.Phono, $"phono_{x}_origin" ) ),
				.. new[] { "one", "two", "three", "four", "five" }.Select( x => make( $"radio_{x}", SecretKind.Message, $"radio_{x}_origin", $"radio_{x}" ) ),
				.. new[] { "one", "two", "three" }.Select( x => make( $"meteor_{x}", SecretKind.Meteor ) ),
				.. new[] { "vox_corkboard_1", "vox_corkboard_2", "vox_corkboard_3", "vox_teddy", "vox_fieldop", "vox_maxis", "vox_illumi_1", "vox_illumi_2" }.Select( x => make( x, SecretKind.Remark ) ),
				make( "trig_ee", SecretKind.Push, null, null, false, named["trig_ee"].FirstOrDefault()?.GetValueOrDefault( "target" ) ),
				make( "trig_ee_flytrap", SecretKind.Trap, null, null, true ),
				.. new[] { "ee_exp_monkey", "ee_bowie_bear", "ee_perk_bear" }.Select( x => make( $"trig_{x}", SecretKind.Treat, null, null, true, x ) )
			],
			_ => []
		};
		foreach ( var secret in found ) if ( secret is not null ) yield return secret;
	}

	static IEnumerable<PlacedSound> ReadSounds( Dictionary<string, string>[] things, ILookup<string, Dictionary<string, string>> named, MapKind kind )
	{
		static float number( Dictionary<string, string> thing, string key, float otherwise ) => float.TryParse( thing.GetValueOrDefault( key ), NumberStyles.Float, CultureInfo.InvariantCulture, out float value ) ? value : otherwise;
		static Vector3 place( Dictionary<string, string> thing ) => MapLayout.PlaceOf( thing ).Position;
		foreach ( var thing in things )
		{
			if ( thing.GetValueOrDefault( "script_sound" ) is not { } name || thing.GetValueOrDefault( "script_label" ) is not { } label || label is not ("looper" or "random") ) continue;
			if ( label == "looper" ) yield return new( name, place( thing ), true, 0, 0, PowerNeed.None, 0, null );
			else yield return new( name, place( thing ), false, number( thing, "script_wait_min", 1 ), number( thing, "script_wait_max", 3 ), PowerNeed.None, 0, null );
		}
		if ( kind.Id == "shi_no_numa" ) yield return new( "meteor_loop", new( 11264, -1920, -592 ), true, 0, 0, PowerNeed.None, 0, null );

		// What comes to life with the power
		IEnumerable<PlacedSound> once( string target, string name, float delay ) => named[target].Select( x => new PlacedSound( name, place( x ), false, 0, 0, PowerNeed.On, delay, null ) );
		IEnumerable<PlacedSound> loop( string target, string name, float delay ) => named[target].Select( x => new PlacedSound( name, place( x ), true, 0, 0, PowerNeed.On, delay, null ) );
		var powered = kind.Id switch
		{
			"verruckt" => once( "loudspeaker", "alarm", 0 ).Concat( loop( "generator_arc", "gen_arc_loop", 0 ) ).Concat( loop( "generator_origin", "generator_loop", 4 ) ).Concat( once( "loudspeaker", "amb_pa_system", 12 ) )
				.Concat( once( "comp", "comp_start", 0 ) ).Concat( loop( "comp", "comp_loop", 6 ) ).Concat( once( "audio_swtch_left", "amb_sparks_l", 0 ) ).Concat( once( "audio_swtch_right", "amb_sparks_r", 0 ) )
				.Concat( once( "electrical_circuit", "circuit", 3 ) ).Concat( loop( "low_buzz", "low_arc", 5 ) ).Concat( loop( "electrical_surge", "light", 8 ) )
				.Concat( named["electrical_surge"].Select( x => new PlacedSound( "electrical_surge", place( x ), false, 10, 34, PowerNeed.On, 5, Spark ) ) )
				.Append( new( "the_numbers", new( -608, -336, 304 ), false, 30, 40, PowerNeed.On, 15, null ) ),
			"der_riese" => once( "dyn_light", "light_start", 0 ).Concat( loop( "dyn_light", "light", 0 ) ).Concat( once( "dyn_generator", "gen_start", 3 ) ).Concat( loop( "dyn_generator", "gen_loop", 3 ) )
				.Concat( once( "dyn_breakers", "break_start", 0 ) ).Concat( loop( "dyn_breakers", "break_loop", 0 ) )
				.Concat( named["switch_progress"].Select( x => new PlacedSound( "switch_progress", place( x ), false, 0, 0, PowerNeed.On, number( x, "script_noteworthy", 0 ) * 0.5f, null ) ) ),
			_ => []
		};
		foreach ( var sound in powered ) yield return sound;
	}

	/// <summary>The names that a map's script gives to effects.</summary>
	internal static Dictionary<string, string> ReadNames( string script )
	{
		var files = new Dictionary<string, string>();
		foreach ( Match line in Regex.Matches( script ?? "", """^[^/\r\n]*_effect\[\s*"([^"]+)"\s*\]\s*=\s*loadfx\s*\(\s*"([^"]+)"\s*\)""", RegexOptions.IgnoreCase | RegexOptions.Multiline ) ) files[line.Groups[1].Value] = line.Groups[2].Value;
		return files;
	}

	static IEnumerable<PlacedEffect> ReadEffects( MapKind kind, Func<string, string> readFile )
	{
		var files = ReadNames( readFile( $"maps/{kind.Zone}_fx.gsc" ) );
		foreach ( var block in (readFile( $"maps/createfx/{kind.Zone}_fx.gsc" ) ?? "").Split( "ent = " ).Skip( 1 ) )
		{
			string get( string key ) => Regex.Match( block, $"""\[\s*"{key}"\s*\]\s*=\s*([^;]+);""" ) is { Success: true } match ? match.Groups[1].Value.Trim( ' ', '"', '(', ')' ).Replace( ",", " " ) : "";
			if ( !files.TryGetValue( get( "fxid" ), out var file ) ) continue;
			var turn = MapLayout.Numbers( get( "angles" ) );
			var at = new Transform( MapLayout.Numbers( get( "origin" ) ), Rotation.From( turn.x, turn.y, turn.z ) );
			float.TryParse( get( "delay" ), NumberStyles.Float, CultureInfo.InvariantCulture, out float delay );
			if ( int.TryParse( get( "exploder" ), out int number ) )
			{
				// The others belong to the teleporters
				bool powered = kind.Id == "verruckt" ? number == 101 : number is 500 or 600;
				if ( powered ) yield return new( file, at, 0, 0, PowerNeed.On, MathF.Max( 0, delay ) + (kind.Id == "verruckt" ? 6.3f : 0) );
				continue;
			}
			bool repeats = block.Contains( "createLoopEffect", StringComparison.OrdinalIgnoreCase );
			yield return new( file, at, MathF.Max( 0, -delay ), repeats ? MathF.Max( 0.05f, delay ) : 0, PowerNeed.None, 0 );
		}
		if ( kind.Id != "verruckt" ) yield break;
		var generator = new Transform( new( -674.922f, -300.473f, 284.125f ), Rotation.FromYaw( 90 ) );
		yield return new( "misc/fx_zombie_elec_gen_idle", generator, 0, 0, PowerNeed.Off, 0 );
		yield return new( "misc/fx_zombie_elec_gen_on", generator, 0, 0, PowerNeed.On, 0.3f );
	}
}
