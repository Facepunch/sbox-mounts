namespace UnrealEngine5.Wwise;

internal readonly record struct Media( int File, int Offset = 0, int Size = int.MaxValue );

/// <summary>Join Wwise v150 bank indexes with the names retained in the cooked asset registry.</summary>
internal sealed class SoundIndex( AssetRegistry registry )
{
	readonly int shortId = registry.Key( "WwiseShortId" );
	readonly int name = registry.Key( "WwiseName" );
	readonly Dictionary<int, string> events = [], switches = [];

	bool TryId( string path, long tags, out int id )
	{
		id = 0;
		return path.StartsWith( "/Game/", StringComparison.Ordinal ) && int.TryParse( registry.Text( tags, shortId ), out id );
	}

	public void AddEvent( string path, long tags )
	{
		if ( TryId( path, tags, out int id ) ) events[id] = path[6..];
	}

	public void AddSwitch( string path, long tags )
	{
		if ( TryId( path, tags, out int id ) && registry.Text( tags, name ) is { } label ) switches[id] = label;
	}

	public IEnumerable<(string Path, Media Media)> Read( PakFile pak, Dictionary<string, int> directory )
	{
		if ( events.Count == 0 ) yield break;
		var media = new Dictionary<int, Media>();
		var parents = new Dictionary<int, int>();
		var actions = new Dictionary<int, int>();
		var labels = new Dictionary<int, int>();
		var sources = new List<(int Object, int Media)>();
		var plays = new List<(string Name, int Action)>();
		var bank = new Bank( events );
		foreach ( var (path, file) in directory )
		{
			if ( path.EndsWith( ".bnk", StringComparison.OrdinalIgnoreCase ) )
			{
				try
				{
					bank.Read( pak, file );
				}
				catch ( Exception e ) when ( e is InvalidDataException or IOException or ArithmeticException or NotSupportedException )
				{
					Log.Warning( $"Skipping Wwise bank '{path}': {e.Message}" );
					continue;
				}

				// Only publish entries after the whole bank index has parsed.
				foreach ( var (id, location) in bank.Media ) media.TryAdd( id, location );
				foreach ( var (id, parent) in bank.Parents ) parents[id] = parent;
				foreach ( var (id, target) in bank.Actions ) actions[id] = target;
				foreach ( var (id, label) in bank.Labels ) labels.TryAdd( id, label );
				sources.AddRange( bank.Sources );
				plays.AddRange( bank.Plays );
			}
			else if ( path.EndsWith( ".wem", StringComparison.OrdinalIgnoreCase ) &&
				int.TryParse( Path.GetFileNameWithoutExtension( path.AsSpan() ), out int mediaId ) )
				media[mediaId] = new Media( file );
		}

		// A clip can be shared by several events. Prefer the nearest play target and
		// register it once, keeping switch names and disambiguating random variants.
		var targets = new Dictionary<int, string>();
		foreach ( var (path, action) in plays )
			if ( actions.TryGetValue( action, out int target ) ) targets.TryAdd( target, path );

		var names = new Dictionary<int, string>();
		foreach ( var (source, id) in sources )
		{
			int node = source;
			string suffix = "";
			for ( int i = 0; node != 0 && i <= parents.Count; i++ )
			{
				if ( targets.TryGetValue( node, out var path ) )
				{
					names.TryAdd( id, path + suffix );
					break;
				}
				if ( labels.TryGetValue( node, out var label ) && switches.TryGetValue( label, out var value ) )
					suffix = "/" + value + suffix;
				node = parents.GetValueOrDefault( node );
			}
		}

		foreach ( var group in media.GroupBy( pair => names.GetValueOrDefault( pair.Key ), StringComparer.OrdinalIgnoreCase ) )
		{
			foreach ( var (id, location) in group )
			{
				string path = group.Key is null ? $"Media/{id}" : group.Count() == 1 ? group.Key : $"{group.Key}/{id}";
				yield return (path, location);
			}
		}
	}
}

// Reuse the same scratch lists across banks during registration.
file sealed class Bank( Dictionary<int, string> events )
{
	public readonly List<(int Id, Media Location)> Media = [];
	public readonly List<(int Id, int Parent)> Parents = [];
	public readonly List<(int Id, int Target)> Actions = [];
	public readonly List<(int Id, int Label)> Labels = [];
	public readonly List<(int Object, int Media)> Sources = [];
	public readonly List<(string Name, int Action)> Plays = [];

	public void Read( PakFile pak, int file )
	{
		Media.Clear();
		Parents.Clear();
		Actions.Clear();
		Labels.Clear();
		Sources.Clear();
		Plays.Clear();

		var bank = new UnrealReader( pak.Read( file, 0, 512 ) );
		if ( !bank.Take( 4 ).SequenceEqual( "BKHD"u8 ) || bank.Slice( bank.Int32() ).Int32() != 150 ) return;

		int offsetInFile = 0;
		while ( bank.Remaining > 0 )
		{
			var type = bank.Take( 4 );
			int size = bank.Int32();
			if ( size < 0 ) throw new InvalidDataException( "Invalid Wwise chunk size." );
			if ( type.SequenceEqual( "HIRC"u8 ) )
			{
				var index = size <= bank.Remaining ? bank.Slice( size ) : new UnrealReader( pak.Read( file, checked(offsetInFile + bank.Position), size ) );
				if ( index.Remaining != size ) throw new EndOfStreamException();
				ReadHierarchy( index );
				return;
			}
			if ( !type.SequenceEqual( "DIDX"u8 ) ) return;

			// The embedded media directory is followed by DATA. Skip its payload.
			int directory = checked(offsetInFile + bank.Position);
			int start = checked(directory + size + 8);
			var table = size + 8 <= bank.Remaining ? bank.Slice( size + 8 ) : new UnrealReader( pak.Read( file, directory, size + 8 ) );
			var entries = table.Slice( size );
			if ( !table.Take( 4 ).SequenceEqual( "DATA"u8 ) ) throw new InvalidDataException( "Missing Wwise media." );
			int length = table.Int32();
			if ( length < 0 ) throw new InvalidDataException( "Invalid Wwise media size." );
			while ( entries.Remaining > 0 )
			{
				int id = entries.Int32(), offset = entries.Int32(), bytes = entries.Int32();
				if ( offset < 0 || bytes <= 0 || offset > length - bytes ) throw new InvalidDataException( "Invalid Wwise media range." );
				Media.Add( (id, new Media( file, checked(start + offset), bytes )) );
			}
			offsetInFile = checked(start + length);
			bank = new UnrealReader( pak.Read( file, offsetInFile, 512 ) );
		}
	}

	void ReadHierarchy( UnrealReader index )
	{
		int count = index.Count( 9 );
		for ( int i = 0; i < count; i++ )
		{
			int type = index.Byte();
			var item = index.Slice( index.Int32() );
			int id = item.Int32();
			switch ( type )
			{
				case 3: // Action
					item.Byte();
					if ( item.Byte() == 4 ) Actions.Add( (id, item.Int32()) ); // Play
					break;
				case 4: // Event
					if ( events.TryGetValue( id, out var path ) )
					{
						int actionCount = item.Byte();
						for ( int j = 0; j < actionCount; j++ ) Plays.Add( (path, item.Int32()) );
					}
					break;
				case 2 or 5 or 6 or 7 or 9 or 10 or 11 or 12 or 13:
					if ( type >= 10 ) item.Byte(); // Music flags
					if ( type is 2 or 11 ) ReadSources( item, id, type == 11 );
					item.Byte(); // Override effects
					int effects = item.Byte();
					if ( effects != 0 ) item.Take( 1 + 6 * effects );
					item.Byte(); // Override metadata
					item.Take( 6 * item.Byte() );
					item.Int32(); // Output bus
					Parents.Add( (id, item.Int32()) );
					if ( type == 6 ) ReadSwitch( item );
					break;
			}
		}
	}

	void ReadSources( UnrealReader item, int id, bool music )
	{
		int count = music ? item.Count( 14 ) : 1;
		for ( int i = 0; i < count; i++ )
		{
			int plugin = item.Int32();
			item.Byte(); // Stream type
			int source = item.Int32();
			item.Take( 5 ); // In-memory size and flags
			if ( (plugin & 15) == 2 ) item.SkipArray( 1 ); // Synthesizer
			else if ( plugin == 0x40001 ) Sources.Add( (id, source) ); // Vorbis
		}
		if ( !music ) return;

		int clips = item.Count( 44 );
		if ( clips > 0 ) item.Take( checked(clips * 44 + 4) );
		int curves = item.Count( 12 );
		for ( int i = 0; i < curves; i++ )
		{
			item.Take( 8 );
			item.SkipArray( 12 );
		}
	}

	void ReadSwitch( UnrealReader item )
	{
		item.Byte(); // Priority flags
		item.Take( 5 * item.Byte() ); // Properties
		item.Take( 9 * item.Byte() ); // Ranges
		if ( (item.Byte() & 3) == 3 ) item.Byte(); // 3D positioning
		if ( (item.Byte() & 8) != 0 ) item.Take( 16 ); // Aux buses
		item.Take( 10 ); // Reflections bus and voice limits
		if ( item.Int32() != 0 ) return; // State or RTPC overrides

		item.Take( 10 ); // Group, default switch and playback flags
		item.SkipArray( 4 ); // Children
		int count = item.Count( 8 );
		for ( int i = 0; i < count; i++ )
		{
			int label = item.Int32();
			int children = item.Count( 4 );
			for ( int j = 0; j < children; j++ ) Labels.Add( (item.Int32(), label) );
		}
	}
}
