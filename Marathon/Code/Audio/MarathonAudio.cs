using Marathon.Tiger;

namespace Marathon.Audio;

/// <summary>
/// Plays Marathon's own Wwise sounds. A sound event is identified by the FNV-1 hash of its
/// lowercase name; its sound tag (class 8080B128) lists the WEM variations, which are rebuilt
/// into Ogg Vorbis (<see cref="WwiseVorbis"/>) on first use and cached. See docs/audio-format.md.
/// </summary>
public static class MarathonAudio
{
	const uint SoundTagClass = 0x8080B128;

	static Dictionary<uint, uint> _events;
	static readonly Dictionary<uint, uint[]> _variations = new();
	static readonly Dictionary<uint, SoundFile> _files = new();
	static readonly object _lock = new();

	/// <summary>The event id of a Wwise event name: FNV-1 (multiply, then xor) of the lowercase name.</summary>
	public static uint EventId( string name )
	{
		uint h = 0x811C9DC5;
		foreach ( char c in name.ToLowerInvariant() ) { h *= 16777619; h ^= c; }
		return h;
	}

	/// <summary>Event id -> sound tag, from every sound tag in the open packages.</summary>
	static Dictionary<uint, uint> Events
	{
		get
		{
			lock ( _lock )
			{
				if ( _events is not null ) return _events;
				var map = new Dictionary<uint, uint>();
				var mount = MarathonMount.Current;
				if ( mount is null ) return map;
				foreach ( var package in mount.Packages.Values )
				{
					for ( int i = 0; i < package.Entries.Length; i++ )
					{
						var e = package.Entries[i];
						if ( e.Type != 8 || e.Reference != SoundTagClass ) continue;
						var d = package.ReadEntry( i );
						if ( d is { Length: >= 12 } ) map[BitConverter.ToUInt32( d, 8 )] = package.TagHash( i );
					}
				}
				Log.Info( $"Marathon: {map.Count} sound events indexed" );
				return _events = map;
			}
		}
	}

	/// <summary>The WEM tags of an event's random variations (empty if unknown).</summary>
	public static uint[] Variations( uint eventId )
	{
		lock ( _lock ) { if ( _variations.TryGetValue( eventId, out var cached ) ) return cached; }
		var result = Array.Empty<uint>();
		var mount = MarathonMount.Current;
		if ( mount is not null && Events.TryGetValue( eventId, out var tag ) )
		{
			var d = mount.ReadTag( tag );
			var list = new List<uint>();
			for ( int o = 0x10; d is not null && o + 4 <= d.Length; o += 4 )
			{
				uint v = BitConverter.ToUInt32( d, o );
				if ( v < 0x80800000 ) continue;
				var (type, sub) = mount.TagKind( v );
				if ( type == 26 && sub == 7 ) list.Add( v );
			}
			result = list.ToArray();
		}
		lock ( _lock ) _variations[eventId] = result;
		return result;
	}

	/// <summary>One WEM as a playable sound file (null if it can't be rebuilt).</summary>
	public static SoundFile Load( uint wemTag )
	{
		lock ( _lock ) { if ( _files.TryGetValue( wemTag, out var cached ) ) return cached; }
		SoundFile file = null;
		try
		{
			var wem = MarathonMount.Current?.ReadTag( wemTag );
			if ( wem is not null )
			{
				var ogg = WwiseVorbis.ToOgg( wem, VorbisCodebooks.Data );
				file = SoundFile.FromOgg( $"marathon/audio/{wemTag:x8}.ogg", ogg );
			}
		}
		catch ( Exception e )
		{
			Log.Warning( $"Marathon: sound {wemTag:x8}: {e.Message}" );
		}
		lock ( _lock ) _files[wemTag] = file;
		return file;
	}

	/// <summary>A random variation of an event, or null if the event isn't in the game data.</summary>
	public static SoundFile Pick( string eventName ) => Pick( EventId( eventName ) );

	public static SoundFile Pick( uint eventId )
	{
		var v = Variations( eventId );
		return v.Length == 0 ? null : Load( v[Random.Shared.Next( v.Length )] );
	}

	/// <summary>Plays a random variation of an event at a position. Returns false if it isn't available.</summary>
	public static bool Play( string eventName, Vector3 position, float volume = 1f )
	{
		var file = Pick( eventName );
		if ( file is null ) return false;
		var handle = Sound.PlayFile( file, volume );
		if ( handle.IsValid() ) handle.Position = position;
		return true;
	}

	// Whole events, played the way their soundbank says.

	static readonly Dictionary<uint, (SoundBank Bank, Dictionary<uint, uint> Files)> _banks = new();
	static readonly Queue<uint> _waiting = new();

	/// <summary>A sound tag's bank (the package entry just before it) and its files by source id.</summary>
	static (SoundBank Bank, Dictionary<uint, uint> Files) Bank( uint soundTag )
	{
		if ( _banks.TryGetValue( soundTag, out var cached ) ) return cached;
		var mount = MarathonMount.Current;
		if ( mount is null ) return default;
		SoundBank bank = null;
		var files = new Dictionary<uint, uint>();
		try
		{
			if ( mount.TagKind( soundTag - 1 ) is (26, 6 ) ) bank = SoundBank.Read( mount.ReadTag( soundTag - 1 ) );
			var d = mount.ReadTag( soundTag );
			for ( int o = 0x10; d is not null && o + 4 <= d.Length; o += 4 )
			{
				uint v = BitConverter.ToUInt32( d, o );
				if ( v < 0x80800000 || mount.TagKind( v ) is not (26, 7 ) ) continue;
				var (package, index) = TigerPackage.SplitTagHash( v );
				files[mount.Packages[package].Entries[index].Reference] = v;
			}
		}
		catch ( Exception e ) { Log.Warning( $"Marathon: sound bank {soundTag:x8}: {e.Message}" ); }
		if ( bank is null ) Log.Warning( $"Marathon: no sound bank for {soundTag:x8}" );
		return _banks[soundTag] = (bank, files);
	}

	/// <summary>Queues an event's files to be rebuilt a few at a time, so the first shot doesn't stall.</summary>
	public static void Preload( IEnumerable<uint> soundTags )
	{
		foreach ( uint tag in soundTags )
			if ( tag != 0 && Bank( tag ).Files is { } files )
				foreach ( uint file in files.Values ) if ( !_files.ContainsKey( file ) ) _waiting.Enqueue( file );
	}

	/// <summary>Works through the preload queue; call once a frame.</summary>
	public static void Tick()
	{
		if ( _loading || _waiting.Count == 0 ) return;
		_loading = true;
		_ = LoadNext( _waiting.Dequeue() );
	}

	static bool _loading;

	/// <summary>Rebuilds a file on a worker thread; only handing it to the engine happens on the main one.</summary>
	static async Task LoadNext( uint wem )
	{
		try
		{
			lock ( _lock ) { if ( _files.ContainsKey( wem ) ) return; }
			var mount = MarathonMount.Current;
			var ogg = await GameTask.RunInThreadAsync( () => mount?.ReadTag( wem ) is { } d ? WwiseVorbis.ToOgg( d, VorbisCodebooks.Data ) : null );
			lock ( _lock ) { if ( _files.ContainsKey( wem ) ) return; }
			var file = ogg is null ? null : SoundFile.FromOgg( $"marathon/audio/{wem:x8}.ogg", ogg );
			lock ( _lock ) _files[wem] = file;
		}
		catch ( Exception e ) { Log.Warning( $"Marathon: sound {wem:x8}: {e.Message}" ); }
		finally { _loading = false; }
	}

	/// <summary>Sounds started by one event, so that it can be stopped.</summary>
	public sealed class Playing
	{
		internal readonly List<SoundHandle> Handles = new();
		internal bool Stopped;
		public int Count => Handles.Count;
		public void Stop( float fade = 0.1f )
		{
			Stopped = true;
			foreach ( var h in Handles ) if ( h.IsValid() ) h.Stop( fade );
		}
	}

	/// <summary>
	/// Plays an event as its soundbank describes: every layer, with its own pick, volume, pitch and
	/// delay. Without a position it plays flat in the listener's ears, for the player's own gun.
	/// Only a <paramref name="held"/> sound repeats, and whoever holds it must stop it. Many distant gunshots are
	/// marked endless too, for the game to stop when the trigger is let go; here each shot plays them once.
	/// </summary>
	public static Playing Post( uint soundTag, Vector3? position = null, float ammoPercent = 100f, bool held = false )
	{
		var playing = new Playing();
		if ( soundTag == 0 ) return playing;
		var (bank, files) = Bank( soundTag );
		if ( bank is null ) return playing;
		float metres = position is { } p ? p.Distance( Sound.Listener.Position ) / 39.37f : 0f;
		var values = new Dictionary<uint, float> { [SoundBank.Distance] = metres, [SoundBank.AmmoPercent] = ammoPercent };
		foreach ( var voice in bank.Pick( values ) )
			if ( files.TryGetValue( voice.Source, out uint file ) ) _ = Start( playing, held ? voice : voice with { Loop = false }, file, position );
		return playing;
	}

	static async Task Start( Playing playing, SoundBank.Voice voice, uint wem, Vector3? position )
	{
		if ( voice.Delay > 0.005f ) await GameTask.DelaySeconds( voice.Delay );
		if ( playing.Stopped || Load( wem ) is not { } file ) return;
		do
		{
			var handle = Sound.PlayFile( file, 1f );
			if ( !handle.IsValid() ) return;
			handle.Volume = MathF.Pow( 10f, voice.Volume / 20f );
			handle.Pitch = MathF.Pow( 2f, voice.Pitch / 1200f );
			if ( position is { } p )
			{
				handle.Position = p;
				handle.Distance = 12000f;
			}
			else
			{
				handle.ListenLocal = true;
				handle.Position = Vector3.Zero;
				handle.SpacialBlend = 0;
			}
			playing.Handles.Add( handle );
			if ( !voice.Loop ) return;
			while ( handle.IsValid() && handle.IsPlaying && !playing.Stopped ) await GameTask.DelaySeconds( 0.02f );
		}
		while ( !playing.Stopped );
	}
}
