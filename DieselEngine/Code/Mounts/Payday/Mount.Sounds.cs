namespace Diesel;

public sealed partial class PaydayMount
{
	/// <summary>Event name → short bank name for registered named events.</summary>
	internal Dictionary<string, string> SoundEventBanks { get; } = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, WwiseBank> soundBanks = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<(string Event, float Distance), List<SoundEvent>> loopLayers = [];
	Dictionary<ulong, string> subtitleStrings;
	internal SubtitleTrack CreateSubtitles( IEnumerable<WwiseBank.Cue> cues ) =>
		PaydaySubtitles.Create( cues, subtitleStrings ??= StringTable.ReadAll( Database ) );

	/// <summary>Native looping sounds, one per simultaneous Wwise layer. Main thread only.</summary>
	internal List<SoundEvent> GetLoopLayers( string eventName, float distance )
	{
		if ( string.IsNullOrEmpty( eventName ) ) return null;
		string name = eventName.ToLowerInvariant();
		var key = (name, distance);
		if ( loopLayers.TryGetValue( key, out var cached ) ) return cached;
		List<SoundEvent> result = null;
		if ( SoundEventBanks.TryGetValue( name, out var bankName ) && soundBanks.TryGetValue( bankName, out var bank ) )
		{
			try
			{
				var takes = bank.RenderLoopLayers( WwiseBank.Hash( name ), name );
				result = takes.Select( ( wav, i ) => new SoundEvent
				{
					Sounds = [SoundFile.FromWav( $"{PaydaySoundEventLoader.EventPath( bankName, name )}/loop-{i}.vsnd", wav, new SoundFile.LoadOptions { Loop = true } )],
					Volume = 1, Pitch = 1,
					DistanceAttenuation = true, Distance = distance,
					ReverbEnabled = true, AirAbsorption = false
				} ).ToList();
				if ( result.Count == 0 ) result = null;
			}
			catch ( Exception e ) { Log.Warning( $"PAYDAY loop {eventName}: {e.Message}" ); }
		}
		return loopLayers[key] = result;
	}

	internal string SoundPath( string eventName ) =>
		!string.IsNullOrEmpty( eventName ) && SoundEventBanks.TryGetValue( eventName, out var bank )
			? $"mount://payday/{PaydaySoundEventLoader.EventPath( bank, eventName.ToLowerInvariant() )}" : null;

	/// <summary>Index each bank once, shared by general events and weapon audio.</summary>
	void RegisterSounds( MountContext context, List<string> bankPaths, List<string> levelDirectories )
	{
		var started = DateTime.UtcNow;
		Dictionary<uint, string> names;
		try { names = SoundNames.Collect( Database, levelDirectories ); }
		catch ( Exception e )
		{
			IndexError( context, "sound event names (events remain available by hash)", e );
			names = [];
		}
		int events = 0, named = 0, unreadable = 0;
		foreach ( var bankPath in bankPaths.OrderBy( p => p, StringComparer.Ordinal ) )
		{
			string bankName = SoundNames.BankShortName( bankPath );
			try
			{
				var bank = new WwiseBank( Database.Find( "bnk", bankPath ),
					id => Database.Find( "stream", $"soundbanks/streamed/{bankName}/{id}" ) );
				soundBanks[bankName] = bank;
				foreach ( uint id in bank.EventIds.ToList() )
				{
					if ( !bank.IsPlayable( id ) ) continue;
					string label = names.GetValueOrDefault( id );
					if ( label is not null ) { named++; SoundEventBanks.TryAdd( label, bankName ); }
					label ??= $"event_{id:x8}";
					context.Add( ResourceType.GameResource, PaydaySoundEventLoader.EventPath( bankName, label ), new PaydaySoundEventLoader( bank, id, label ) );
					events++;
				}
			}
			catch ( Exception e ) { unreadable++; IndexError( context, $"sound bank {bankPath}", e ); }
		}
		// Preserve the published resource path for saved scenes.
		if ( soundBanks.TryGetValue( "lvl_hos_sfx", out var hospital ) && hospital.HasEvent( "hos_icu_doors_open" ) )
			context.Add( ResourceType.GameResource, "sounds/doors/hos_icu_doors_open.sound",
				new PaydayWeaponSoundLoader( "hos_icu_doors_open", hospital ) );
		Log.Info( $"PAYDAY: registered {events} sound events ({named} named) from {bankPaths.Count - unreadable} of {bankPaths.Count} banks "
			+ $"in {(DateTime.UtcNow - started).TotalSeconds:0.0}s ({names.Count} candidate names)." );
	}

	void ClearSounds()
	{
		SoundEventBanks.Clear();
		soundBanks.Clear();
		loopLayers.Clear();
		subtitleStrings = null;
	}
}
