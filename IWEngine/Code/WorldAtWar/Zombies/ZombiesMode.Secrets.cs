namespace IWEngine.WorldAtWar;

// Red barrels, radios and everything else that the makers of the maps have hidden, which the host keeps track of
public sealed partial class ZombiesMode
{
	internal const string TrapSecret = "trig_ee_flytrap";
	const string AllRadios = "attic", Seeking = "seek";
	const float RemarkGap = 15, RadioGap = 1, StoneReach = 1096, SongFade = 1.5f;
	const int RemarkChance = 35, GiantRounds = 5, GiantChance = 2;

	[Sync( SyncFlags.FromHost )] NetDictionary<int, int> Barrels { get; set; } = new();
	/// <summary>How far players have come with each secret.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<string, int> Secrets { get; set; } = new();

	/// <summary>Until when something is busy, on the host.</summary>
	readonly Dictionary<string, TimeUntil> _busy = [];
	internal TimeSince SinceBarrel { get; private set; } = 100;
	TimeUntil _nextGiant;
	SoundHandle _song, _tune;
	/// <summary>Counts what was asked for, as songs take a moment to unpack.</summary>
	int _songs, _tunes;
	/// <summary>Which song the radios play next, on the host.</summary>
	int _nextTune;
	bool _tuneStarted;

	/// <summary>Whether zombies come out of water here.</summary>
	internal static bool IsWet( Vector3 place, float reach ) => Current?.Map?.Layout?.Spawns.Where( x => x.Rises ).MinBy( x => x.At.Distance( place ) ) is { Wet: true } spawn && spawn.At.WithZ( 0 ).Distance( place.WithZ( 0 ) ) < reach;

	internal BarrelState BarrelOf( int number ) => Barrels.TryGetValue( number, out int state ) ? (BarrelState)state : BarrelState.Whole;

	internal void SetBarrel( int number, BarrelState state )
	{
		Barrels[number] = (int)state;
		if ( state == BarrelState.Burst ) SinceBarrel = 0;
	}

	/// <summary>A bullet hit a barrel, on a machine that isn't the host.</summary>
	[Rpc.Host]
	internal static void StrikeBarrel( PlayerController player, int number, float damage )
	{
		if ( Current is not { } mode || !player.IsValid() || Rpc.Caller is { } caller && player.Network.Owner is { } owner && owner != caller || IsDown( player ) || !(damage > 0) ) return;
		mode.Scene.GetAllComponents<Barrel>().FirstOrDefault( x => x.Number == number )?.Hit( damage, player.GameObject );
	}

	internal int StepOf( string secret ) => Secrets.TryGetValue( secret, out int step ) ? step : 0;
	internal bool HearsAttic => StepOf( AllRadios ) > 0;

	/// <summary>Whether there is still something to find.</summary>
	internal bool CanFind( SecretPlan plan ) => plan.Kind switch
	{
		SecretKind.Flush => StepOf( plan.Id ) < 3,
		SecretKind.Phone => StepOf( plan.Id ) < 5,
		SecretKind.Chair or SecretKind.Remark or SecretKind.Radio => true,
		SecretKind.Treat => StepOf( Seeking ) > 0 && StepOf( plan.Id ) == 0,
		_ => StepOf( plan.Id ) == 0
	};

	[Rpc.Host]
	internal static void Shoot( PlayerController player, string id, bool upgraded )
	{
		if ( Current is not { } mode || !player.IsValid() || Rpc.Caller is { } caller && player.Network.Owner is { } owner && owner != caller || IsDown( player ) ) return;
		if ( mode.Map?.Layout?.Life.Secrets.FirstOrDefault( x => x.Id == id && x.Shot ) is { } plan && mode.CanFind( plan ) ) mode.Find( player, plan, upgraded );
	}

	void Later( float delay, Action then ) => _padPlans.Add( (delay, then) );

	/// <summary>Someone has used or shot something, on the host.</summary>
	/// <param name="upgraded">With a gun from the Pack-a-Punch.</param>
	internal bool Find( PlayerController player, SecretPlan plan, bool upgraded )
	{
		if ( _busy.TryGetValue( plan.Id, out var free ) && !free ) return false;
		int step = StepOf( plan.Id ) + 1;
		int count( SecretKind kind ) => Map.Layout.Life.Secrets.Count( x => x.Kind == kind && StepOf( x.Id ) > 0 );
		switch ( plan.Kind )
		{
			case SecretKind.Radio:
				_busy[plan.Id] = RadioGap;
				Tune();
				return true;
			case SecretKind.Trap when !upgraded:
				return false;
			case SecretKind.Stone when !player.IsValid() || player.WorldPosition.Distance( plan.From ) > StoneReach:
				return false;
			case SecretKind.Remark:
				_busy[plan.Id] = RemarkGap;
				Remark( player, plan.Id );
				return true;
		}
		Secrets[plan.Id] = step;
		switch ( plan.Kind )
		{
			case SecretKind.Flush:
				AnnounceAt( "toilet_flush", plan.From );
				float flush = LengthOf( "toilet_flush", 4 );
				_busy[plan.Id] = flush;
				if ( step == 3 ) Later( flush, () => Reward( plan.From ) );
				break;
			case SecretKind.Chair when step >= 3:
				Secrets[plan.Id] = 0;
				AnnounceAt( "chair", plan.From );
				break;
			case SecretKind.Phone:
				Dial( player, plan, step );
				break;
			case SecretKind.Static when count( SecretKind.Static ) >= 3:
				Secrets[AllRadios] = 1;
				Later( 2, () => AnnounceAt( "secret_message", Map.Layout.Life.Attic ) );
				Later( 2 + LengthOf( "secret_message", 20 ), () =>
				{
					foreach ( var radio in Map.Layout.Life.Secrets.Where( x => x.Kind == SecretKind.Static ) ) AnnounceAt( "static", radio.From );
				} );
				break;
			case SecretKind.Once:
				AnnounceAt( plan.Sound, plan.From );
				if ( plan.Sound == "maniac_l" ) AnnounceAt( "maniac_r", plan.From + new Vector3( 150, 137, 0 ) );
				break;
			case SecretKind.Phono:
				AnnounceAt( count( SecretKind.Phono ) switch { 1 => "phono_one", 2 => "phono_two", _ => "phono_three" }, plan.From );
				break;
			case SecretKind.Message:
				AnnounceAt( plan.Sound, plan.From );
				break;
			case SecretKind.Meteor:
				AnnounceAt( "meteor_affirm", player.WorldPosition + Vector3.Up * 40 );
				if ( count( SecretKind.Meteor ) >= 3 ) PlaySong();
				break;
			case SecretKind.Stone:
				Talk( player, "vox_gen_meteor", 0.25f );
				break;
			case SecretKind.Trap:
				AnnounceAt( "flytrap_hit", plan.From );
				AnnounceAt( "flytrap_creeper", plan.From );
				Announce( "sam_fly_laugh" );
				Later( 9, () => Announce( "sam_fly_act_0" ) );
				Later( 15, () =>
				{
					Announce( "sam_fly_act_1" );
					Secrets[Seeking] = 1;
				} );
				break;
			case SecretKind.Treat:
				AnnounceAt( "object_hit", plan.From );
				Announce( count( SecretKind.Treat ) switch { 1 => "sam_fly_first", 2 => "sam_fly_second", _ => "sam_fly_last" } );
				break;
		}
		return true;
	}

	static float LengthOf( string sound, float otherwise ) => Mount?.Sounds?.LengthOf( sound ) is > 0 and var length ? length : otherwise;

	void Dial( PlayerController player, SecretPlan plan, int step )
	{
		void ring( string sound, float delay ) => Later( delay, () => AnnounceAt( sound, plan.From ) );
		_busy[plan.Id] = 0.5f;
		if ( step == 3 ) _busy[plan.Id] = LengthOf( "dial_9", 0.5f );
		if ( step == 4 ) _busy[plan.Id] = LengthOf( "dial_1", 0.5f );
		if ( step is 3 or 4 ) ring( step == 3 ? "dial_9" : "dial_1", 0 );
		if ( step < 5 ) return;
		ring( "dial_1", 0 );
		ring( "riiing", 0.5f );
		ring( "riiing", 1.5f );
		ring( "toilet_flush", 2.5f );
		Later( 2.5f + LengthOf( "toilet_flush", 4 ), () =>
		{
			Reward( plan.From );
			if ( player.IsValid() ) Talk( player, "vox_audio_secret", 0 );
		} );
	}

	void Reward( Vector3 at )
	{
		AnnounceAt( "cha_ching", at );
		PlaySong();
	}

	/// <summary>What a character thinks of something. Only some of them have an opinion on everything.</summary>
	void Remark( PlayerController player, string id )
	{
		int who = CharacterOf( player ) - Survivor.Dempsey;
		if ( Game.Random.Int( 1, 99 ) > RemarkChance )
		{
			Talk( player, "vox_gen_sigh", 0.25f );
			return;
		}
		var line = id switch
		{
			"vox_teddy" when who != 2 => "vox_resp_teddy",
			"vox_fieldop" when who is not (1 or 3) => "vox_resp_fieldop",
			"vox_maxis" or "vox_illumi_1" or "vox_illumi_2" when who == 3 => "vox_resp_maxis",
			_ when id.StartsWith( "vox_corkboard" ) => "vox_resp_corkmap",
			_ => null
		};
		if ( line is not null ) Talk( player, line, 0.25f );
	}

	/// <summary>What people say now and then, on the host.</summary>
	void TendSecrets()
	{
		if ( _tuneStarted && _nextTune > 0 && _tune is { IsPlaying: false } ) Tune();
		if ( !IsPlaying || Round > GiantRounds || !_nextGiant ) return;
		_nextGiant = Game.Random.Float( 60, 240 );
		if ( Map?.Layout?.Teleport is not null && Game.Random.Int( 1, 99 ) <= GiantChance && Game.Random.FromArray( Alive( Scene ).ToArray() ) is { } player ) Talk( player, "vox_gen_giant", 0.25f );
	}

	void Greet()
	{
		_nextGiant = 10;
		float wait = 3;
		foreach ( var player in Alive( Scene ).ToArray() )
		{
			if ( !IsMarine( player ) ) Talk( player, "vox_level_start", 6 );
			else Talk( player, "vox_start", wait );
			wait += 0.7f;
		}
	}

	void ResetSecrets()
	{
		if ( Barrels.Count > 0 ) Barrels.Clear();
		if ( Secrets.Count > 0 ) Secrets.Clear();
		_busy.Clear();
		StopSong();
	}

	/// <summary>Whoever finds a song gets to hear it.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void PlaySong()
	{
		if ( Current is { } mode ) _ = mode.Sing( ScenePlan.Song );
	}

	async Task Sing( string name )
	{
		int number = ++_songs;
		if ( Application.IsDedicatedServer || Mount?.Sounds is not { } sounds ) return;
		await sounds.Ready( name );
		if ( number != _songs || !Scene.IsValid() ) return;
		_song?.Stop( SongFade );
		_song = sounds.StartFlat( name );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void StopSong()
	{
		if ( Current is not { } mode ) return;
		mode._songs++;
		mode._song?.Stop( SongFade );
		mode._song = null;
	}

	/// <summary>Turn the radios to their next song. After the last one they are quiet.</summary>
	void Tune()
	{
		if ( Map?.Layout?.Life.Songs is not { Length: > 0 } songs ) return;
		_tuneStarted = false;
		PlayTune( _nextTune < songs.Length ? songs[_nextTune] : null );
		_nextTune = (_nextTune + 1) % (songs.Length + 1);
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void PlayTune( string name )
	{
		if ( Current is { } mode ) _ = mode.Broadcast( name );
	}

	async Task Broadcast( string name )
	{
		int number = ++_tunes;
		_tune?.Stop( 1 );
		_tune = null;
		if ( Application.IsDedicatedServer || Mount?.Sounds is not { } sounds || Map?.Layout?.Life.Secrets.Where( x => x.Kind == SecretKind.Radio ).ToArray() is not { Length: > 0 } radios ) return;
		foreach ( var radio in radios ) sounds.PlayAt( "static", radio.From );
		if ( name is null ) return;
		var pause = GameTask.DelaySeconds( 1 );
		await sounds.Ready( name );
		await pause;
		if ( number != _tunes || !Scene.IsValid() || !Map.IsValid() ) return;
		// Only the closest one can be heard anyway
		var ear = Sound.Listener.Position;
		_tune = sounds.Play( name, Map.GameObject, Map.WorldTransform.PointToLocal( radios.MinBy( x => x.From.Distance( ear ) ).From ) );
		_tuneStarted = _tune is not null;
	}

	/// <summary>The song moves along to whichever radio is closest.</summary>
	void FollowTune()
	{
		if ( _tune is not { IsPlaying: true } || !Map.IsValid() ) return;
		var ear = Sound.Listener.Position;
		if ( Map.Layout.Life.Secrets.Where( x => x.Kind == SecretKind.Radio ).MinBy( x => x.From.Distance( ear ) ) is { } radio ) _tune.LocalTransform = new Transform( Map.WorldTransform.PointToLocal( radio.From ) );
	}
}
