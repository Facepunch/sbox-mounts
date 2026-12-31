namespace IWEngine.WorldAtWar;

// Going down, getting revived and bleeding out, on the host
public sealed partial class ZombiesMode
{
	/// <summary>How long someone lies there, and how long it takes to help them.</summary>
	const float BleedTime = 45, ReviveTime = 3, QuickReviveTime = 1.5f;
	/// <summary>How long those who are alone lie there before Quick Revive gets them up, how often it does and what it costs them. All of it is from Black Ops II.</summary>
	const float AloneTime = 10;
	const int MostSelfRevives = 3, AloneReviveCost = 500;
	/// <summary>How far away someone can be to help, and how much further they can get while they do.</summary>
	const float ReviveReach = 62, ReviveSlack = 25;
	/// <summary>What it costs to go down and to let someone die, and the most that helping pays.</summary>
	const float DownPenalty = 0.05f, DeathPenalty = 0.1f;
	const int MostForHelp = 300;
	/// <summary>Everyone sees the last one fall before the game is over.</summary>
	const float LastFall = 2.5f;
	const float ShareStep = 0.25f, Out = -1;
	const int SpareMagazines = 2;

	[Title( "Solo Self-Revive" ), Group( "World at War" ), Order( -6 )]
	[ConVar( "waw.self_revive", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In Zombies Mode, those who play alone get back up by themselves when they have Quick Revive, up to three times in a game, like in Black Ops II. Without it, going down alone ends the game, like in the original." )]
	public static bool SelfRevive { get; set; } = true;

	/// <summary>From worst to best, like in the game's script.</summary>
	static string[] Pistols => [StartingGun, "walther", "zombie_sw_357", "zombie_colt_upgraded", "zombie_sw_357_upgraded", "ray_gun", "ray_gun_upgraded"];

	/// <summary>Everyone on the ground, with the seconds they have left. Those who have none are out until the next round.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, float> Bleeding { get; set; } = new();
	/// <summary>Who helps whom, and how far they are from 0 to 1.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, Guid> Helpers { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, float> Helped { get; set; } = new();

	internal static bool IsDown( PlayerController player ) => player.IsValid() && Current is { } mode && mode.Bleeding.ContainsKey( IdOf( player ) );
	internal static bool IsDown( GameObject thing ) => Current is { Bleeding.Count: > 0 } && IsDown( PlayerFrom( thing ) );
	/// <summary>Nobody can help this one any more.</summary>
	internal static bool IsOut( PlayerController player ) => player.IsValid() && Current is { } mode && mode.Bleeding.TryGetValue( IdOf( player ), out float left ) && left < 0;

	/// <summary>Busy getting someone back up.</summary>
	internal static bool IsHelping( PlayerController player ) => player.IsValid() && Current is { Helpers.Count: > 0 } mode && mode.Helpers.Values.Contains( IdOf( player ) );

	/// <summary>Whether Quick Revive is for the one who has it, as there's nobody else.</summary>
	bool IsAloneRevive => SelfRevive && Connection.All.Count <= 1 && Alive( Scene ).Take( 2 ).Count() <= 1;

	/// <summary>Quick Revive will get this one up. Only the host knows, but those who are alone are the host.</summary>
	bool GetsUp( PlayerController player ) => IsDown( player ) && _health.TryGetValue( IdOf( player ), out var state ) && state.GetsUp;

	PlayerController Find( Guid id ) => Alive( Scene ).FirstOrDefault( x => IdOf( x ) == id );

	void GoDown( PlayerController player )
	{
		var (id, state) = (IdOf( player ), HealthOf( player ));
		Count( Downs, player );
		state.GetsUp = IsAloneRevive && Has( player, Perk.QuickRevive ) && state.SelfRevives < MostSelfRevives;
		(state.Left, state.Help, state.Tended) = (state.GetsUp ? AloneTime : BleedTime, 0, 0);
		state.Lost = InTens( Points.GetValueOrDefault( id ) * DownPenalty );
		Points[id] = Math.Max( 0, Points.GetValueOrDefault( id ) - state.Lost );
		Lose( player );
		StopDrinking( player );
		PlayerHealth.Of( player )?.SetNow( Perks.NormalHealth );
		Bleeding[id] = state.Left;
		TakePistol( player, state );
		Talk( player, "vox_down_gen", 0.5f );
		ShowDown( player );
	}

	static int InTens( float points ) => (int)MathF.Ceiling( points / 10 ) * 10;

	/// <summary>Someone on the ground only has a pistol: the best of their own, or one they get for now.</summary>
	void TakePistol( PlayerController player, Health state )
	{
		if ( BagOf( player ) is not { } bag ) return;
		var pistols = Pistols;
		int rank( Gun gun ) => Array.IndexOf( pistols, gun.GunName );
		if ( state.Guns.Where( x => x.IsValid() && rank( x ) >= 0 && x.Clip1 + SpareAmmo( player, x ) > 0 ).MaxBy( rank ) is { } own )
		{
			bag.Switch( own );
			return;
		}
		if ( Give( player, StartingGun ) is not { } pistol ) return;
		pistol.Slot = PistolSlot;
		if ( pistol.PrimaryAmmoType is { } ammo ) bag.SetAmmo( ammo, pistol.ClipMaxSize * SpareMagazines );
		state.Pistol = pistol;
	}

	void ReturnPistol( PlayerController player, Health state )
	{
		if ( BagOf( player ) is not { } bag ) return;
		if ( state.Pistol.IsValid() ) bag.Remove( state.Pistol );
		state.Pistol = null;
		if ( state.Held.IsValid() && state.Guns.Contains( state.Held ) ) bag.Switch( state.Held );
		else if ( state.Guns.FirstOrDefault( x => x.IsValid() ) is { } gun ) bag.Switch( gun );
	}

	void TendDowns()
	{
		foreach ( var id in Bleeding.Keys.ToArray() )
		{
			if ( Find( id ) is not { } player || HealthOf( player ).Body != player.GameObject )
			{
				Forget( id );
				continue;
			}
			var state = HealthOf( player );
			if ( !IsPlaying || Bleeding[id] < 0 ) continue;
			// By the clock, as the game itself falls behind when it stutters
			float passed = Math.Min( state.Tended, 0.5f );
			state.Tended = 0;
			if ( Helpers.TryGetValue( id, out var helper ) )
			{
				if ( Find( helper ) is { } friend && CanHelp( friend, player, ReviveSlack ) )
				{
					state.Help += passed / (Has( friend, Perk.QuickRevive ) ? QuickReviveTime : ReviveTime);
					if ( state.Help >= 1 ) GetUp( player, friend );
					else if ( state.Help - Helped.GetValueOrDefault( id ) > ShareStep / ReviveTime ) Helped[id] = state.Help;
					continue;
				}
				StopHelp( id );
			}
			state.Left -= passed;
			if ( state.Left <= 0 && state.GetsUp )
			{
				state.SelfRevives++;
				GetUp( player, player );
			}
			else if ( state.Left <= 0 ) BleedOut( player );
			else if ( Bleeding[id] - state.Left > ShareStep ) Bleeding[id] = state.Left;
		}
	}

	static bool CanHelp( PlayerController helper, PlayerController fallen, float slack = 0 ) =>
		helper != fallen && IsDown( fallen ) && !IsOut( fallen ) && !IsDown( helper ) && helper.WorldPosition.Distance( fallen.WorldPosition ) < ReviveReach + slack;

	/// <summary>Start helping someone, or stop when it's nobody.</summary>
	[Rpc.Host]
	static void Help( PlayerController helper, PlayerController fallen )
	{
		if ( Current is not { } mode || !helper.IsValid() || Rpc.Caller is { } caller && helper.Network.Owner is { } owner && owner != caller ) return;
		foreach ( var (id, who) in mode.Helpers.ToArray() )
			if ( who == IdOf( helper ) && (!fallen.IsValid() || id != IdOf( fallen )) ) mode.StopHelp( id );
		if ( !fallen.IsValid() || !mode.IsPlaying || mode.Helpers.ContainsKey( IdOf( fallen ) ) || !CanHelp( helper, fallen, ReviveSlack ) ) return;
		mode.HealthOf( fallen ).Help = 0;
		mode.Helped[IdOf( fallen )] = 0;
		mode.Helpers[IdOf( fallen )] = IdOf( helper );
	}

	void StopHelp( Guid id )
	{
		Helpers.Remove( id );
		Helped.Remove( id );
		if ( _health.TryGetValue( id, out var state ) ) state.Help = 0;
	}

	void Forget( Guid id )
	{
		StopHelp( id );
		Bleeding.Remove( id );
	}

	void GetUp( PlayerController player, PlayerController helper )
	{
		var state = HealthOf( player );
		Forget( IdOf( player ) );
		state.GetsUp = false;
		state.Safe = SafeTime;
		state.SinceHurt = 0;
		PlayerHealth.Of( player )?.SetNow( Perks.NormalHealth );
		ReturnPistol( player, state );
		Count( Revives, helper );
		// Those who help get what it cost to go down
		if ( helper != player ) Points[IdOf( helper )] = Points.GetValueOrDefault( IdOf( helper ) ) + Math.Min( MostForHelp, state.Lost );
		ShowUp( player );
		if ( helper != player ) Talk( player, "vox_revived", 0.5f );
	}

	/// <summary>Nobody came. They are back in the next round, with nothing but a pistol.</summary>
	void BleedOut( PlayerController player )
	{
		var id = IdOf( player );
		StopHelp( id );
		Bleeding[id] = Out;
		_miners.Remove( id );
		foreach ( var other in Alive( Scene ) )
			if ( other != player && !IsOut( other ) ) Points[IdOf( other )] = Math.Max( 0, Points.GetValueOrDefault( IdOf( other ) ) - InTens( Points.GetValueOrDefault( IdOf( other ) ) * DeathPenalty ) );
	}

	/// <summary>A new round brings back those who are out, next to someone who isn't.</summary>
	void BringBack()
	{
		var friend = Alive( Scene ).FirstOrDefault( x => !IsDown( x ) );
		foreach ( var player in Alive( Scene ).Where( IsOut ).ToArray() )
		{
			var state = HealthOf( player );
			Forget( IdOf( player ) );
			(state.Pistol, state.Armed, state.Safe) = (null, false, SafeTime);
			PlayerHealth.Of( player )?.SetNow( Perks.NormalHealth );
			if ( friend.IsValid() ) Move( player, PlaceBy( friend.WorldPosition ), null );
			ShowUp( player );
		}
	}

	/// <summary>Somewhere close, but not inside whoever is there.</summary>
	Vector3 PlaceBy( Vector3 friend )
	{
		for ( int i = 0; i < 12 && Scene.NavMesh.IsEnabled; i++ )
			if ( Scene.NavMesh.GetRandomPoint( friend, 150 ) is { } place && place.Distance( friend ) is > 50 and < 250 && Alive( Scene ).All( x => x.WorldPosition.Distance( place ) > 40 ) ) return place;
		return friend;
	}

	/// <summary>Everyone gets up for a new game.</summary>
	void ForgetDowns()
	{
		foreach ( var state in _health.Values ) (state.GetsUp, state.SelfRevives) = (false, 0);
		foreach ( var player in Alive( Scene ).Where( IsDown ).ToArray() )
		{
			if ( HealthOf( player ).Pistol is { IsValid: true } pistol ) BagOf( player )?.Remove( pistol );
			PlayerHealth.Of( player )?.SetNow( Perks.NormalHealth );
		}
		Bleeding.Clear();
		Helpers.Clear();
		Helped.Clear();
		_miners.Clear();
	}

	(string Name, TimeSince Since)? _call;

	static string NameOf( PlayerController player ) => player.Network.Owner?.DisplayName ?? "A survivor";

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowDown( PlayerController player )
	{
		if ( Current is not { } mode || !player.IsValid() ) return;
		if ( mode.Me != player ) mode._call = (NameOf( player ), 0);
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowUp( PlayerController player )
	{
		if ( Current?.Me == player ) Mount?.Sounds?.PlayFlat( "revive_gasp" );
	}
}
