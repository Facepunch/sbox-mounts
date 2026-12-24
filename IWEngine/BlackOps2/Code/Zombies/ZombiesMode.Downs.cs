namespace BlackOps2;

// Going down, getting revived and bleeding out, on the host
public sealed partial class ZombiesMode
{
	/// <summary>How long someone lies there, and how long until they get up by themselves when they play alone.</summary>
	const float BleedTime = 45, AloneTime = 10;
	const float ReviveTime = 3, QuickReviveTime = 1.5f;
	/// <summary>How far away someone can be to help, and how much further they can get while they do.</summary>
	const float ReviveReach = 62, ReviveSlack = 25;
	/// <summary>What it costs to go down, and to let someone die.</summary>
	const float DownPenalty = 0.05f, DeathPenalty = 0.1f;
	/// <summary>Everyone sees the last one fall before the game is over.</summary>
	const float LastFall = 2.5f;
	/// <summary>Anything that hurts this much isn't part of the game, like the console command to kill yourself.</summary>
	const float Certain = 1e6f;
	const float ShareStep = 0.25f;
	const float Out = -1;
	const int SpareMagazines = 2, PistolSlot = MostGunsWithPerk;
	const string LonePistol = "m1911_upgraded_zm";

	/// <summary>From worst to best, like in the game's script.</summary>
	static string[] Pistols => ["m1911_zm", "c96_zm", "cz75_zm", "kard_zm", "fiveseven_zm", "beretta93r_zm", "rnma_zm", "python_zm", "judge_zm", "cz75_upgraded_zm", "kard_upgraded_zm", "fiveseven_upgraded_zm",
		LonePistol, "c96_upgraded_zm", "beretta93r_upgraded_zm", "rnma_upgraded_zm", "python_upgraded_zm", "judge_upgraded_zm", "ray_gun_zm", "raygun_mark2_zm", "ray_gun_upgraded_zm", "raygun_mark2_upgraded_zm"];

	/// <summary>Everyone on the ground, with the seconds they have left. Those who have none are out until the next round.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, float> Bleeding { get; set; } = new();
	/// <summary>Who helps whom, and how far they are from 0 to 1.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, Guid> Helpers { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, float> Helped { get; set; } = new();

	internal static bool IsDown( PlayerController player ) => player.IsValid() && Current is { } mode && mode.Bleeding.ContainsKey( IdOf( player ) );
	internal static bool IsDown( GameObject thing ) => Current is { Bleeding.Count: > 0 } && IsDown( PlayerFrom( thing ) );
	/// <summary>Nobody can help this one any more.</summary>
	internal static bool IsOut( PlayerController player ) => player.IsValid() && Current is { } mode && mode.Bleeding.TryGetValue( IdOf( player ), out float left ) && left < 0;
	internal static bool IsHelping( PlayerController player ) => player.IsValid() && Current is { } mode && mode.Helpers.Count > 0 && mode.Helpers.Any( x => x.Value == IdOf( player ) );

	bool IsSolo => Connection.All.Count <= 1 && Alive( Scene ).Take( 2 ).Count() <= 1;

	PlayerController Find( Guid id ) => Alive( Scene ).FirstOrDefault( x => IdOf( x ) == id );

	void GoDown( PlayerController player )
	{
		var (id, state) = (IdOf( player ), HealthOf( player ));
		if ( Bleeding.ContainsKey( id ) ) return;
		Count( Downs, player );
		EndHalf( id );
		state.Grave = Has( player, Perk.Tombstone ) ? Save( player ) : null;
		if ( Has( player, Perk.Cherry ) ) Shock( player, DownSparkRadius, DownSparkDamage, int.MaxValue, "down" );
		state.GetsUp = IsSolo && Has( player, Perk.QuickRevive ) && Revives.GetValueOrDefault( id ) < MostRevives;
		state.Haunts = IsSolo && !state.GetsUp && state.Grave is not null;
		state.Left = state.GetsUp || state.Haunts ? AloneTime : BleedTime;
		state.Help = 0;
		state.Tended = 0;
		state.Lost = InTens( Points.GetValueOrDefault( id ) * DownPenalty );
		Points[id] = Math.Max( 0, Points.GetValueOrDefault( id ) - state.Lost );
		StopDrinking( id, state );
		Lose( player );
		PlayerHealth.Of( player )?.SetNow( Perks.NormalHealth );
		Bleeding[id] = state.Left;
		TakePistol( player, state );
		ShowDown( player );
	}

	static int InTens( float points ) => (int)MathF.Ceiling( points / 10 ) * 10;

	/// <summary>Someone on the ground only has a pistol: the best of their own, or one they get for now.</summary>
	void TakePistol( PlayerController player, Health state )
	{
		if ( BagOf( player ) is not { } bag ) return;
		while ( state.Guns.Count > MostGunsOf( player ) ) Discard( bag, state, state.Guns.MaxBy( x => x.Slot ) );
		var pistols = Pistols;
		int Rank( Gun gun ) => Array.IndexOf( pistols, gun.GunName );
		var usual = IsSolo && Mount.GetGun( LonePistol ) is not null ? LonePistol : StartingGun;
		var own = state.Guns.Where( x => x.IsValid() && Rank( x ) >= Array.IndexOf( pistols, usual ) && x.Clip1 + SpareAmmo( player, x ) > 0 ).MaxBy( Rank );
		if ( own is not null )
		{
			bag.Switch( own );
			return;
		}
		if ( Give( player, usual ) is not { } pistol ) return;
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
			if ( Helpers.TryGetValue( id, out var helper ) )
			{
				if ( Find( helper ) is { } friend && CanHelp( friend, player, ReviveSlack ) )
				{
					state.Help += Math.Min( state.Tended, 0.5f ) / (Has( friend, Perk.QuickRevive ) ? QuickReviveTime : ReviveTime);
					state.Tended = 0;
					if ( state.Help >= 1 ) GetUp( player, friend );
					else if ( state.Help - Helped.GetValueOrDefault( id ) > ShareStep / ReviveTime ) Helped[id] = state.Help;
					continue;
				}
				StopHelp( id );
				state.Tended = 0;
			}
			// By the clock, as the game itself falls behind when it stutters
			state.Left -= Math.Min( state.Tended, 0.5f );
			state.Tended = 0;
			if ( state.Left > 0 )
			{
				if ( Bleeding[id] - state.Left > ShareStep ) Bleeding[id] = state.Left;
			}
			else if ( state.GetsUp ) GetUp( player, player );
			else
			{
				BleedOut( player, state );
				if ( state.Haunts ) Resurrect( player, PlaceAwayFrom( player.WorldPosition ) );
			}
		}
	}

	internal static bool CanHelp( PlayerController helper, PlayerController fallen, float slack = 0 ) =>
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
		state.Safe = SafeTime;
		state.SinceHurt = 0;
		state.Grave = null;
		state.Haunts = false;
		PlayerHealth.Of( player )?.SetNow( Perks.NormalHealth );
		ReturnPistol( player, state );
		Count( Revives, helper );
		// Those who help get what it cost to go down
		if ( helper != player ) Points[IdOf( helper )] = Points.GetValueOrDefault( IdOf( helper ) ) + state.Lost;
		ShowUp( player );
	}

	/// <summary>Nobody came. They are back in the next round, with nothing but a pistol.</summary>
	void BleedOut( PlayerController player, Health state )
	{
		var id = IdOf( player );
		StopHelp( id );
		Bleeding[id] = Out;
		if ( state.Grave is not null ) Bury( player, player.WorldPosition );
		Blades.Remove( id );
		LoseGrenades( id );
		foreach ( var other in Alive( Scene ) )
			if ( other != player && !IsOut( other ) ) Points[IdOf( other )] = Math.Max( 0, Points.GetValueOrDefault( IdOf( other ) ) - InTens( Points.GetValueOrDefault( IdOf( other ) ) * DeathPenalty ) );
	}

	/// <summary>A new round brings back those who are out, next to someone who isn't.</summary>
	void BringBack()
	{
		var friend = Alive( Scene ).FirstOrDefault( x => !IsDown( x ) );
		foreach ( var player in Alive( Scene ).Where( IsOut ).ToArray() )
			Resurrect( player, friend.IsValid() ? PlaceBy( friend.WorldPosition ) : null );
	}

	/// <summary>Someone who was out starts over, with nothing but a pistol.</summary>
	void Resurrect( PlayerController player, Vector3? place )
	{
		var state = HealthOf( player );
		Forget( IdOf( player ) );
		state.Pistol = null;
		state.Armed = state.Haunts = false;
		state.Safe = SafeTime;
		PlayerHealth.Of( player )?.SetNow( Perks.NormalHealth );
		if ( place is { } there ) Move( player, there );
		ShowUp( player );
	}

	/// <summary>Somewhere close, but not inside whoever is there.</summary>
	Vector3 PlaceBy( Vector3 friend )
	{
		for ( int i = 0; i < 12 && Scene.NavMesh.IsEnabled; i++ )
			if ( Scene.NavMesh.GetRandomPoint( friend, 150 ) is { } place && place.Distance( friend ) is > 50 and < 250 && Alive( Scene ).All( x => x.WorldPosition.Distance( place ) > 40 ) ) return place;
		return friend;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Move( PlayerController player, Vector3 place )
	{
		if ( !player.IsValid() || player.IsProxy ) return;
		player.WorldPosition = place;
		player.GameObject.Transform.ClearInterpolation();
		if ( player.Body.IsValid() ) player.Body.Velocity = Vector3.Zero;
	}

	/// <summary>Everyone gets up for a new game.</summary>
	void ForgetDowns()
	{
		foreach ( var player in Alive( Scene ).Where( IsDown ).ToArray() )
		{
			if ( HealthOf( player ).Pistol is { IsValid: true } pistol ) BagOf( player )?.Remove( pistol );
			PlayerHealth.Of( player )?.SetNow( Perks.NormalHealth );
		}
		Bleeding.Clear();
		Helpers.Clear();
		Helped.Clear();
		Drinking.Clear();
	}
}
