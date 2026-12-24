using WorldAtWar.Formats;

namespace WorldAtWar;

// Longer recordings take a while to unpack, which would be felt in the middle of a fight
sealed partial class SoundLibrary
{
	/// <summary>What zombies mode needs at any moment, by how the names begin.</summary>
	static string[] Wanted => ["grenade_explode", "sprint_vocals", "crawl_vocals", "behind_vocals", "amb_vocals", "death_gibs", "anml_dog_attack_jump", "anml_dog_bark", "anml_dog_growl", "zdog_close", "zombie_dog_death", "zombie_spawn",
		"dark_sting", "dog_round_start", "bright_sting", "pre_spawn", "bolt", "ann_vox_dog", "spawn_flux", "board_slam", "boards_float", "repair_boards", "door_slide_open", "door_rotate_open", "bridge_lower", "weap_wall", "lightning_",
		"cha_ching", "chalk", "round_over", "nuke_flash", "points_loop_off", "revive_gasp", "weap_molotov_impact", "music_box", "box_move", "whoosh", "laugh_child", "electrical_surge", "perks_power_on", "power_up_2d", "pa_power_on", "pa_level_start",
		"mx_jugger_", "mx_revive_", "mx_speed_", "mx_doubletap_"];

	/// <summary>Recordings that are unpacked already.</summary>
	readonly System.Collections.Concurrent.ConcurrentDictionary<string, Wave> _ready = new( StringComparer.OrdinalIgnoreCase );
	readonly HashSet<string> _prepared = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Unpack what's needed later, without holding anything up.</summary>
	/// <param name="own">What only this map needs.</param>
	public async Task Prepare( IEnumerable<string> own )
	{
		await Unpack( _names.Keys.Where( x => Wanted.Any( y => x.StartsWith( y, StringComparison.OrdinalIgnoreCase ) ) ).ToArray(), false );
		await Unpack( own.Where( Has ).ToArray(), true );
	}

	/// <summary>Get a long recording ready. It can be played right after that.</summary>
	public Task Ready( string name ) => Unpack( Has( name ) ? [name] : [], true );

	/// <param name="all">Also those that aren't packed, which take a while to read.</param>
	async Task Unpack( string[] names, bool all )
	{
		await GameTask.MainThread();
		var files = names.SelectMany( Layers ).Distinct( StringComparer.OrdinalIgnoreCase )
			.SelectMany( x => _names[x].Variants ).Select( x => Clean( x.File ) ).Distinct( StringComparer.OrdinalIgnoreCase )
			.Where( x => _paths.ContainsKey( x ) && (all || _near.TryGetValue( x, out var data ) && WmaFile.CanRead( data )) && _prepared.Add( x ) ).ToArray();
		foreach ( var file in files )
		{
			await GameTask.RunInThreadAsync( () =>
			{
				try { if ( Read( file ) is { } data ) Measure( file, _ready[file] = WaveFile.Read( data ) ); }
				// It says so when someone wants to hear it
				catch ( InvalidDataException ) { }
			} );
			await GameTask.MainThread();
			if ( host.Sounds != this ) return;
			SoundFile.Load( _paths[file] );
			_ready.TryRemove( file, out _ );
		}
	}
}
