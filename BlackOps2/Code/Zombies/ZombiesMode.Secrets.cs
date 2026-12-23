namespace BlackOps2;

// Hidden songs, number tubes, the bank, the weapon locker and the fountain
public sealed partial class ZombiesMode
{
	internal const int BankStep = 1000, BankFee = 100, MostSavings = 250000;
	const float SecretReach = 200, TubePause = 0.4f, TubeStay = 4;
	const string SecondSong = "mus_zmb_secret_song_2", ScaryVoice = "vox_brutus_scary_voice_";
	const float SecondLength = 140;
	const float FountainStrength = 1000, LeastBlast = 50;
	const string FountainFlash = "maps/zombie_buried/fx_buried_teleport_flash", FountainBreak = "maps/zombie_buried/fx_buried_fountain_break";

	/// <summary>What the tubes show.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<int, int> Digits { get; set; } = new();
	/// <summary>What everyone has in the bank. That stays for the next game.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Savings { get; set; } = new();
	/// <summary>The names of the guns in the locker.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, string> Locked { get; set; } = new();

	readonly Dictionary<Guid, (string Gun, int Clip, int Spare)> _locker = [];
	TimeUntil _tubesRest;
	TimeSince _sinceTube = 10;
	float _fountainLeft = FountainStrength;
	int _nextEnd;

	internal static string NameOf( SongPlan song, int index ) => $"song {song.Id} {index}";
	int FoundOf( SongPlan song ) => Enumerable.Range( 0, song.All.Length ).Count( x => IsOpen( NameOf( song, x ) ) );

	/// <summary>Only one song at a time, and some of what belongs to it has to wait.</summary>
	internal bool CanTouch( SongPlan song, int index ) => IsPlaying && !IsSinging && FoundOf( song ) < song.Needed && (index < song.Spots.Length || FoundOf( song ) >= song.Spots.Length);

	void ResetSecrets()
	{
		Digits.Clear();
		_fountainLeft = FountainStrength;
		if ( IsSinging ) Sing( null, 0 );
	}

	[Rpc.Host]
	internal static void TouchSong( PlayerController player, string id, int index )
	{
		if ( Current is not { } mode || !IsFrom( player ) || IsDown( player ) || mode.Map?.Layout.Songs.FirstOrDefault( x => x.Id == id ) is not { } song || index < 0 || index >= song.All.Length ) return;
		if ( mode.IsOpen( NameOf( song, index ) ) || !mode.CanTouch( song, index ) || song.All[index].Distance( player.WorldPosition ) > SecretReach ) return;
		mode.Opened[NameOf( song, index )] = true;
		if ( mode.FoundOf( song ) >= song.Needed ) Sing( song.Sound, song.Length );
	}

	// Everyone hears the song, and it ends with the game

	SoundHandle _song;
	RealTimeUntil _songEnd;
	bool _sings;

	/// <summary>Whether some hidden song is playing.</summary>
	internal bool IsSinging => _sings && !_songEnd;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Sing( string sound, float length )
	{
		if ( Current is not { } mode ) return;
		mode.Hush();
		if ( sound is null ) return;
		mode._sings = true;
		mode._songEnd = length;
		if ( !Application.IsDedicatedServer ) mode._song = Mount?.Sounds?.StartFlat( sound );
	}

	void Hush()
	{
		if ( _song.IsValid() ) _song.Stop( 1 );
		_song = null;
		_sings = false;
	}

	void TendSong()
	{
		if ( _sings && (_songEnd || !IsPlaying) ) Hush();
	}

	// Numbers

	internal int DigitOf( int tube ) => Digits.GetValueOrDefault( tube );

	/// <summary>The dead turned one of the tubes.</summary>
	void TurnTube( int tube )
	{
		if ( !_tubesRest || _sinceTube < TubePause ) return;
		_sinceTube = 0;
		Digits[tube] = (DigitOf( tube ) + 1) % 10;
		int number = DigitOf( 0 ) * 100 + DigitOf( 1 ) * 10 + DigitOf( 2 );
		if ( number is not (115 or 935) ) return;
		if ( number == 935 && !IsSinging ) Sing( SecondSong, SecondLength );
		else if ( Map?.Layout.Tubes is { Length: > 0 } tubes ) HearAt( ScaryVoice + Game.Random.Int( 0, 2 ), tubes[0].At.Position );
		int shown = number == 935 ? 7 : 6;
		for ( int i = 0; i < 3; i++ ) Digits[i] = shown;
		_tubesRest = TubeStay;
	}

	// The bank

	internal int SavingsOf( PlayerController player ) => Savings.GetValueOrDefault( IdOf( player ) );
	internal bool CanBank( PlayerController player, bool back ) => back ? SavingsOf( player ) >= BankStep : Points.GetValueOrDefault( IdOf( player ) ) >= BankStep && SavingsOf( player ) < MostSavings;

	[Rpc.Host]
	internal static void UseBank( PlayerController player, bool back )
	{
		if ( Current is not { IsPlaying: true } mode || !IsFrom( player ) || IsDown( player ) || !mode.CanBank( player, back ) ) return;
		if ( mode.Map?.Layout is not { } layout || !(back ? layout.Withdrawals : layout.Deposits).Any( x => x.Distance( player.WorldPosition ) < SecretReach ) ) return;
		var id = IdOf( player );
		mode.Savings[id] = mode.SavingsOf( player ) + (back ? -BankStep : BankStep);
		mode.Points[id] = Math.Max( 0, mode.Points.GetValueOrDefault( id ) + (back ? BankStep - BankFee : -BankStep) );
		HearAt( back ? "zmb_vault_bank_withdraw" : "zmb_vault_bank_deposit", player.WorldPosition + Vector3.Up * 40 );
	}

	// The locker

	internal string LockedOf( PlayerController player ) => Locked.GetValueOrDefault( IdOf( player ) );

	internal string WhyNoLocker( PlayerController player )
	{
		var held = BagOf( player )?.ActiveItem as Gun;
		bool full = GunsOf( player ).Count() >= MostGunsOf( player );
		if ( LockedOf( player ) is null || full ) return held.IsValid() && !HoldsMine && held.GunName?.EndsWith( "_zm" ) == true ? null : "You can't store this weapon";
		return null;
	}

	[Rpc.Host]
	internal static void UseLocker( PlayerController player )
	{
		if ( Current is not { IsPlaying: true } mode || !IsFrom( player ) || IsDown( player ) || BagOf( player ) is not { } bag ) return;
		if ( mode.Map?.Layout.Lockers.Any( x => x.Distance( player.WorldPosition ) < SecretReach ) != true ) return;
		var id = IdOf( player );
		bool had = mode._locker.TryGetValue( id, out var kept ), full = GunsOf( player ).Count() >= MostGunsOf( player );
		var held = bag.ActiveItem as Gun;
		// Nobody can have two of a kind
		if ( had && GunsOf( player ).Any( x => PlainName( x ) == kept.Gun.Replace( LauncherEnd, "_zm" ).Replace( UpgradedEnd, "_zm" ) && (!full || x != held) ) ) return;
		if ( !had || full )
		{
			if ( !held.IsValid() || held.GunName?.EndsWith( "_zm" ) != true ) return;
			mode._locker[id] = (held.GunName, held.Clip1, SpareAmmo( player, held ));
			mode.Locked[id] = Mount?.GetGun( held.GunName )?.Title ?? held.GunName;
			mode.HealthOf( player ).Guns.Remove( held );
			bag.Remove( held );
		}
		else
		{
			mode._locker.Remove( id );
			mode.Locked.Remove( id );
		}
		HearAt( had ? "evt_fridge_locker_open" : "evt_fridge_locker_close", player.WorldPosition + Vector3.Up * 40 );
		if ( had )
		{
			if ( Give( player, kept.Gun ) is not { } gun ) return;
			mode._refund = (player, gun, kept.Clip, kept.Spare);
		}
		else if ( !GunsOf( player ).Any( x => x != held ) ) Give( player, StartingGun );
	}

	/// <summary>A gun from the locker has only what it had before. New ones are filled first.</summary>
	(PlayerController Player, Gun Gun, int Clip, int Spare)? _refund;

	void TendLocker()
	{
		if ( _refund is not { } refund ) return;
		if ( refund.Player.IsValid() && refund.Gun.IsValid() && HealthOf( refund.Player ) is { } state && ClassicRules && !state.Guns.Contains( refund.Gun ) ) return;
		_refund = null;
		if ( !refund.Player.IsValid() || !refund.Gun.IsValid() ) return;
		refund.Gun.Clip1 = refund.Clip;
		if ( refund.Gun.PrimaryAmmoType is { } ammo ) BagOf( refund.Player )?.SetAmmo( ammo, refund.Spare );
	}

	// The fountains

	/// <summary>Something exploded. Only that breaks a fountain.</summary>
	internal void Shatter( Vector3 at, float radius, float most, float edge )
	{
		if ( Map?.Layout.Fountain is not { } fountain || IsOpen( MapLayout.MazeFountain ) || !IsPlaying ) return;
		float distance = fountain.Solid.ClosestPoint( at ).Distance( at );
		if ( distance > radius || MathX.Lerp( most, edge, distance / radius ) is var hurt && hurt < LeastBlast ) return;
		_fountainLeft -= hurt;
		if ( _fountainLeft > 0 ) return;
		Opened[MapLayout.MazeFountain] = true;
		ShowBreak( fountain.Solid.Center.WithZ( fountain.Solid.Mins.z ) );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowBreak( Vector3 at )
	{
		if ( Current is { } mode ) EffectSystem.Play( mode.Scene, FountainBreak, at );
	}

	void TendFountain( PlayerController[] players )
	{
		if ( Map?.Layout.Fountain is not { Ends.Length: > 0 } fountain ) return;
		if ( IsOpen( fountain.Other ) && !IsOpen( MapLayout.TownFountain ) ) Opened[MapLayout.TownFountain] = true;
		if ( !IsOpen( MapLayout.TownFountain ) || !IsOpen( MapLayout.MazeFountain ) ) return;
		foreach ( var player in players.Where( x => fountain.Water.Contains( x.WorldPosition ) || fountain.Water.Contains( x.WorldPosition + Vector3.Up * 40 ) ) )
		{
			var end = fountain.Ends[_nextEnd++ % fountain.Ends.Length];
			Move( player, end.Position + Vector3.Up );
			Face( player, end.Rotation.Yaw() );
			ShowTrip( player, end.Position );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowTrip( PlayerController player, Vector3 to )
	{
		if ( Current is not { } mode ) return;
		EffectSystem.Play( mode.Scene, FountainFlash, to + Vector3.Up * 40 );
		Mount?.Sounds?.PlayAt( "zmb_buried_teleport", to );
		if ( mode.Me == player ) mode.Fade( Color.White, 0.1f, 0.7f );
	}
}
