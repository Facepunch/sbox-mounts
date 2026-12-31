using static IWEngine.HudBrush;

namespace IWEngine.CallOfDuty4;

// What killing several in one life is good for: a look at everyone from above, an airstrike and a helicopter
public sealed partial class Match
{
	[Title( "Killstreaks" ), Group( "Call of Duty 4" ), Order( -4 )]
	[ConVar( "cod4.killstreaks", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In matches, 3 kills without dying bring a UAV, 5 an airstrike and 7 a helicopter. The key 6 calls it in." )]
	public static bool HasStreaks { get; set; } = true;

	/// <summary>How many kills each takes, which is also how it's known.</summary>
	const int RadarKills = 3, StrikeKills = 5, HeliKills = 7;
	const string SupportKey = "Slot6";
	const float RadarTime = 30, SweepTime = 4, PlaneGap = 2, PlaneLate = 0.5f;

	/// <summary>What someone can call for, by the kills it took. It stays with them when they die.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Support { get; set; } = new();
	/// <summary>Until when someone or a side sees everyone, by <see cref="RadarOf"/>.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, float> Radars { get; set; } = new();

	readonly Dictionary<Guid, int> _streaks = [];
	/// <summary>When those who aren't players use what they have.</summary>
	readonly Dictionary<Guid, TimeUntil> _botCalls = [];
	TimeUntil _strikeOver = 0;

	/// <summary>A whole side shares what it sees.</summary>
	Guid RadarOf( Guid who ) => IsTeams ? new Guid( (int)TeamOf( who ), 0, 0, new byte[8] ) : who;
	static string TitleOfSupport( int kills ) => kills switch { RadarKills => "UAV", StrikeKills => "Airstrike", _ => "Helicopter" };
	static string IconOfSupport( int kills ) => kills switch { RadarKills => "compass_objpoint_satallite", StrikeKills => "compass_objpoint_airstrike", _ => "compass_objpoint_helicopter" };

	void ForgetStreaks()
	{
		_streaks.Clear();
		_botCalls.Clear();
		Support.Clear();
		Radars.Clear();
		_strikeOver = 0;
		foreach ( var heli in Scene.GetAllComponents<Helicopter>().ToArray() ) heli.GameObject.Destroy();
	}

	/// <summary>Someone who was called in for a kill in an earlier life doesn't help in this one.</summary>
	void AddToStreak( Guid who, GameObject weapon )
	{
		if ( BodyOf( who, true ) is null || weapon.IsValid() && weapon.GetComponent<SupportFire>() is { } support && support.Life != Deaths.GetValueOrDefault( who ) ) return;
		int streak = _streaks[who] = _streaks.GetValueOrDefault( who ) + 1;
		if ( !HasStreaks || streak < RadarKills ) return;
		if ( streak is RadarKills or StrikeKills or HeliKills )
		{
			// A better one that's still there stays
			if ( Support.GetValueOrDefault( who ) > streak || streak == HeliKills && Map?.Helicopters is not { Ins.Length: > 0 } ) return;
			Support[who] = streak;
			if ( Bots.ContainsKey( who ) ) _botCalls[who] = Game.Random.Float( 1, 5 );
			else TellStreak( who, streak, true );
		}
		else if ( streak >= 10 && streak % 5 == 0 ) TellStreak( who, streak, false );
	}

	void TendStreaks()
	{
		foreach ( var (who, when) in _botCalls.ToArray() )
		{
			if ( !when ) continue;
			_botCalls.Remove( who );
			if ( !Support.ContainsKey( who ) || BodyOf( who, true ) is null ) continue;
			var prey = PreyOf( who, Vector3.Zero, float.MaxValue, 0 ).ToArray();
			// Where most of them are
			var at = prey.Length == 0 ? Vector3.Zero : prey.MaxBy( x => prey.Count( y => y.At.Distance( x.At ) < 700 ) + Game.Random.Float( 0.9f ) ).At;
			if ( !CallIn( who, at ) ) _botCalls[who] = 8;
		}
		foreach ( var (side, until) in Radars.ToArray() )
		{
			if ( until > Time.Now ) continue;
			Radars.Remove( side );
			TellSupport( RadarKills, "", side, false );
		}
		foreach ( var heli in Scene.GetAllComponents<Helicopter>() ) if ( !Teams.ContainsKey( heli.Owner ) ) heli.Leave();
	}

	/// <summary>The body of someone, or the last one they had. Whatever they called for still counts for them.</summary>
	/// <param name="alive">Only when they're alive.</param>
	internal GameObject BodyOf( Guid who, bool alive = false )
	{
		if ( _bots.TryGetValue( who, out var bot ) && bot.Soldier.IsValid() ) return bot.Soldier.GameObject;
		if ( Alive( Scene ).FirstOrDefault( x => IdOf( x ) == who ) is { } player ) return player.GameObject;
		return alive ? null : _bodies.LastOrDefault( x => x.Value == who ).Key;
	}

	/// <summary>Everyone that someone's helicopter can shoot at.</summary>
	/// <param name="fresh">Those who started less than this long ago are left alone.</param>
	internal IEnumerable<(GameObject Thing, Vector3 At, int Score)> PreyOf( Guid who, Vector3 from, float reach, float fresh )
	{
		foreach ( var player in Alive( Scene ).ToArray() )
			if ( !(_entries.TryGetValue( IdOf( player ), out var entry ) && entry.SinceBody < fresh) && isPrey( IdOf( player ), player.WorldPosition ) ) yield return (player.GameObject, player.WorldPosition + Vector3.Up * 40, Scores.GetValueOrDefault( IdOf( player ) ));
		foreach ( var (id, bot) in _bots.ToArray() )
			if ( bot.Soldier.IsValid() && !bot.Soldier.IsGone && bot.SinceBack >= fresh && isPrey( id, bot.Soldier.WorldPosition ) ) yield return (bot.Soldier.GameObject, bot.Soldier.Middle, Scores.GetValueOrDefault( id ));

		bool isPrey( Guid id, Vector3 at ) => id != who && (!IsTeams || TeamOf( id ) != TeamOf( who )) && (reach == float.MaxValue || at.Distance( from ) < reach);
	}

	internal bool HasFriendsAt( Guid who, Vector3 at, float reach ) => Places().Any( x => (x.Id == who || IsTeams && TeamOf( x.Id ) == TeamOf( who )) && x.At.Distance( at ) < reach );
	internal void MarkHeli( GameObject attacker, bool kills )
	{
		if ( PlayerFrom( attacker ) is { } player ) ShowMark( player, false, kills );
	}

	/// <summary>Use what someone has, on the host.</summary>
	/// <param name="at">Where the bombs should fall.</param>
	bool CallIn( Guid who, Vector3 at )
	{
		if ( Phase != MatchPhase.Play || BodyOf( who, true ) is null || Downs.GetValueOrDefault( who ) ) return false;
		int kind = Support.GetValueOrDefault( who ), life = Deaths.GetValueOrDefault( who );
		switch ( kind )
		{
			case RadarKills:
				Radars[RadarOf( who )] = Time.Now + RadarTime;
				break;
			case StrikeKills when _strikeOver:
				Strike( who, at, life );
				break;
			case HeliKills when !Scene.GetAllComponents<Helicopter>().Any() && Helicopter.Call( Scene, Map?.Helicopters, who, TeamOf( who ) == Team.Axis, life ):
				break;
			case 0:
				return false;
			default:
				if ( !Bots.ContainsKey( who ) ) Deny( who, kind );
				return false;
		}
		Support.Remove( who );
		Called( who, kind );
		TellSupport( kind, NameOf( who ), RadarOf( who ), true );
		return true;
	}

	[Rpc.Host]
	static void AskFor( Vector3 at ) => Current?.CallIn( Rpc.Caller?.Id ?? MyId, at );

	void Strike( Guid who, Vector3 at, int life )
	{
		var down = Scene.Trace.Ray( at.WithZ( at.z + 400 ), at.WithZ( at.z - 6000 ) ).WithTag( LevelTagOfMap ).Run();
		if ( down.Hit ) at = down.HitPosition;
		// From wherever there is the most open sky
		float yaw = Enumerable.Range( 0, 15 ).Select( _ => Game.Random.Float( 360 ) ).MaxBy( x => Scene.Trace.Ray( at + Vector3.Up * 40, at + Vector3.Up * 40 - (new Angles( 25, x, 0 ).ToRotation().Forward * 1500) ).WithTag( LevelTagOfMap ).Run().Fraction );
		var way = Rotation.FromYaw( yaw ).Forward;
		float wait = 2;
		for ( int i = 0; i < 3; i++ )
		{
			var high = Vector3.Up * (StrikePlane.Height + Game.Random.Float( i == 0 ? 500 : 200 ));
			FlyPlane( who, at - way * StrikePlane.HalfWay + high + Vector3.Random.WithZ( 0 ) * 100, at + way * StrikePlane.HalfWay + high + Vector3.Random.WithZ( 0 ) * 150, wait, life );
			wait += PlaneGap + Game.Random.Float( -PlaneLate, PlaneLate );
		}
		_strikeOver = wait + 6;
	}
	static string LevelTagOfMap => MapFiller.LevelTag;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void FlyPlane( Guid who, Vector3 from, Vector3 to, float wait, int life )
	{
		if ( Current is { } match ) StrikePlane.Fly( match.Scene, from, to, wait, Networking.IsHost ? match.BodyOf( who ) : null, life );
	}

	// What everyone gets to know

	readonly List<(string Text, Color Color, RealTimeSince Since)> _messages = [];
	const float MessageTime = 5;

	void DrawMessages( Painter hud, GameMount mount )
	{
		_messages.RemoveAll( x => x.Since > MessageTime );
		float y = 132 * Unit;
		foreach ( var (text, color, since) in _messages )
		{
			Write( hud, mount, text, 8 * Unit, y, 13 * Unit, color.WithAlpha( MathF.Min( 1, MessageTime - since ) ), 0 );
			y += 15 * Unit;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void TellStreak( Guid who, int streak, bool earns )
	{
		if ( who != MyId || Current is not { } match || Application.IsDedicatedServer ) return;
		var title = Words( $"MP_KILLSTREAK_{streak}", $"{streak} Kill Streak!" );
		if ( !earns )
		{
			match._notices.Enqueue( new( title, "", "", null, null, null ) );
			return;
		}
		match._notices.Enqueue( new( title, $"Press {KeyOfSupport} for {TitleOfSupport( streak ).ToUpperInvariant()}.", "", IconOfSupport( streak ), streak switch { RadarKills => "mp_killstreak_radar", StrikeKills => "mp_killstreak_jet", _ => "mp_killstreak_heli" }, streak switch { RadarKills => "uavrecon", StrikeKills => "airstrike", _ => "helisupport" } ) );
	}

	static string KeyOfSupport => Input.GetButtonOrigin( SupportKey )?.ToUpperInvariant() is { Length: > 0 } key ? key : "6";

	/// <param name="side">Whose it is, by <see cref="RadarOf"/>.</param>
	/// <param name="begins">Whether it's on its way, or over.</param>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void TellSupport( int kind, string who, Guid side, bool begins )
	{
		if ( Current is not { } match || Application.IsDedicatedServer || match.TeamOf( MyId ) == Team.None ) return;
		bool own = match.RadarOf( MyId ) == side;
		var text = !begins ? own ? "UAV Recon is off" : "Enemy UAV is off" : kind == RadarKills ? $"UAV Recon called in by {who} for {RadarTime:0} seconds" : $"{TitleOfSupport( kind )} called in by {who}";
		match._messages.Add( (text, own ? AlliesColor : AxisColor, 0) );
		if ( begins ) Speak( match.NationOf( MyId ), kind switch { RadarKills => own ? "ouruavonline" : "enemyuavair", StrikeKills => own ? "friendlyair" : "enemyair", _ => own ? "friendlyheli" : "enemyheli" } );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Deny( Guid who, int kind )
	{
		if ( who == MyId && Current is { } match ) match._messages.Add( ($"{TitleOfSupport( kind )} not available", Color.White, 0) );
	}

	// Calling for it

	void ReadSupport( PlayerController me )
	{
		if ( !Input.Pressed( SupportKey ) || Phase != MatchPhase.Play || IsDown( me ) ) return;
		int kind = Support.GetValueOrDefault( MyId );
		if ( kind == 0 ) return;
		if ( kind != StrikeKills || Map?.Corners is null ) AskFor( me.WorldPosition );
		else if ( !IsMenuOpen && !IsInLobby )
		{
			_page = MenuPage.Strike;
			_screen = MenuScreen.Open( Scene, Click );
		}
	}

	/// <summary>Whether this player can still pick a place for the bombs.</summary>
	bool CanAimStrike => Phase == MatchPhase.Play && Support.GetValueOrDefault( MyId ) == StrikeKills && Me is { } me && Sandbox.Npcs.BaseNpc.IsLiveTarget( me.GameObject ) && !IsDown( me );

	/// <summary>The map as big as it fits, with north at the top.</summary>
	(Rect Frame, Vector3 NorthWest, Vector3 SouthEast)? StrikeMap
	{
		get
		{
			if ( Map is not { Corners: { } corners } map ) return null;
			var turn = Rotation.FromYaw( map.North ).Inverse;
			var (nw, se) = (turn * corners.NorthWest, turn * corners.SouthEast);
			float wide = MathF.Max( 1, nw.y - se.y ), high = MathF.Max( 1, nw.x - se.x ), scale = 380 * Unit / MathF.Max( wide, high );
			return (new Rect( Screen.Width / 2 - wide * scale / 2, 52 * Unit + (380 * Unit - high * scale) / 2, wide * scale, high * scale ), nw, se);
		}
	}

	void PickStrike( Vector2 mouse )
	{
		if ( StrikeMap is not { } map || !map.Frame.IsInside( mouse ) || Me is not { } me ) return;
		var share = (mouse - map.Frame.Position) / map.Frame.Size;
		var at = Rotation.FromYaw( Map.North ) * new Vector3( MathX.Lerp( map.NorthWest.x, map.SouthEast.x, share.y ), MathX.Lerp( map.NorthWest.y, map.SouthEast.y, share.x ), 0 );
		CloseMenu();
		AskFor( at.WithZ( me.WorldPosition.z ) );
	}

	void DrawStrikeMap( Painter hud, GameMount mount )
	{
		if ( StrikeMap is not { } map ) return;
		Shade( hud, new Rect( 0, 0, Screen.Width, Screen.Height ), Color.Black.WithAlpha( 0.55f ) );
		Write( hud, mount, "Airstrike", Screen.Width / 2, 30 * Unit, 26 * Unit, Color.White, 0.5f );
		DrawWholeMap( hud, map );
		float half = 22 * Unit;
		Picture( hud, "map_artillery_selector", new Rect( Mouse.Position.x - half, Mouse.Position.y - half, half * 2, half * 2 ), Color.White );
		Write( hud, mount, "Click where the bombs should fall.  Esc cancels", Screen.Width / 2, 452 * Unit, 14 * Unit, Grey, 0.5f );
	}

	/// <summary>All of the map with north up, and everyone that the player knows of.</summary>
	void DrawWholeMap( Painter hud, (Rect Frame, Vector3 NorthWest, Vector3 SouthEast) map )
	{
		if ( MapKind.Find( Map.Map ) is not { } kind ) return;
		Picture( hud, $"compass_map_{kind.Zone}", map.Frame, Color.White );
		Picture( hud, $"compass_overlay_map_{kind.Zone}", map.Frame, Color.White );
		var turn = Rotation.FromYaw( Map.North ).Inverse;
		Vector2 spotOf( Vector3 at )
		{
			var place = turn * at;
			return map.Frame.Position + new Vector2( (map.NorthWest.y - place.y) / (map.NorthWest.y - map.SouthEast.y), (map.NorthWest.x - place.x) / (map.NorthWest.x - map.SouthEast.x) ) * map.Frame.Size;
		}
		float north = Map.North;
		static void arrow( Painter hud, string picture, Vector2 spot, float turned, float size )
		{
			using var _ = hud.Scope();
			hud.Translate( spot );
			hud.Rotate( turned );
			Picture( hud, picture, new Rect( -size / 2, -size / 2, size, size ), Color.White );
		}
		foreach ( var (thing, id, at, looks) in Everybody() )
			if ( id != MyId && (IsTeams && TeamOf( id ) == TeamOf( MyId ) || IsPinged( thing )) ) arrow( hud, TeamOf( id ) == TeamOf( MyId ) && IsTeams ? "compassping_friendly" : "compassping_enemy", spotOf( at ), north - looks, 12 * Unit );
		if ( Me is { } me ) arrow( hud, "compassping_player", spotOf( me.WorldPosition ), north - me.EyeAngles.yaw, 14 * Unit );
	}

	/// <summary>Everyone there is on this computer, with where they look.</summary>
	IEnumerable<(GameObject Thing, Guid Id, Vector3 At, float Looks)> Everybody() => Alive( Scene ).Select( x => (x.GameObject, IdOf( x ), x.WorldPosition, x.EyeAngles.yaw) )
		.Concat( Scene.GetAllComponents<EnemySoldier>().Where( x => !x.IsGone && x.Fighter != Guid.Empty ).Select( x => (x.GameObject, x.Fighter, x.WorldPosition, x.State.Eyes.yaw) ) );
	bool IsPinged( GameObject thing ) => _shots.TryGetValue( thing, out var since ) && since < PingTime;

	// The view from above

	/// <summary>Where everyone was when the line last went over them.</summary>
	readonly Dictionary<Guid, (Vector3 At, RealTimeSince Since)> _swept = [];
	float _sweep;

	/// <summary>A line goes over the map again and again, and shows whoever isn't hidden from it.</summary>
	/// <param name="spotOf">Where a place is on the screen, from the middle of the map.</param>
	void DrawSweep( Painter hud, Rect frame, Func<Vector3, Vector2> spotOf )
	{
		if ( !(Radars.GetValueOrDefault( RadarOf( MyId ) ) > Time.Now) )
		{
			_swept.Clear();
			_sweep = 0;
			return;
		}
		float before = _sweep, half = frame.Width / 2, now = before + Time.Delta / SweepTime;
		_sweep = now % 1;
		foreach ( var (_, id, at, _) in Everybody() )
		{
			if ( id == MyId || IsTeams && TeamOf( id ) == TeamOf( MyId ) || Has( id, Perks.Jammer ) ) continue;
			float share = Math.Clamp( (spotOf( at ).x + half) / frame.Width, 0, 1 );
			if ( before == 0 || share >= before && share < now || now > 1 && share < now - 1 ) _swept[id] = (at, 0);
		}
		foreach ( var (at, since) in _swept.Values )
		{
			if ( since > SweepTime ) continue;
			var spot = frame.Center + spotOf( at );
			float size = 5 * Unit;
			Picture( hud, "compassping_enemy", new Rect( spot.x - size, spot.y - size, size * 2, size * 2 ), Color.White.WithAlpha( MathF.Min( 1, 1.4f - since / SweepTime ) ) );
		}
		Picture( hud, "compass_radarline", new Rect( frame.Left + _sweep * frame.Width - 14 * Unit, frame.Top, 14 * Unit, frame.Height ), Color.White.WithAlpha( 0.6f ) );
	}

	/// <summary>What else can be used, at the middle of the lower edge.</summary>
	void DrawItems( Painter hud, GameMount mount, PlayerController me )
	{
		static void item( Painter hud, GameMount mount, string icon, string key, string count, float x )
		{
			float unit = Unit, middle = Screen.Width / 2 + (x + 14) * unit, wide = IsWide( icon ) ? 56 : 28;
			Picture( hud, icon, new Rect( middle - wide / 2 * unit, FromFoot( -43 ), wide * unit, 28 * unit ), Color.White.WithAlpha( 0.65f ) );
			Stand( hud, mount, count, middle + 12 * unit, FromFoot( -16 ), 14 * unit, Color.White.WithAlpha( 0.75f ) );
			if ( HasKeys ) Stand( hud, mount, $"[{key}]", middle, FromFoot( -2 ), 12 * unit, Color.White.WithAlpha( 0.65f ), 0.5f );
		}
		if ( BagOf( me )?.Items.OfType<Held>().FirstOrDefault( x => x.Slot == ItemSlot ) is { Kind: { } kind } held ) item( hud, mount, kind.Weapon.KillIcon, "5", $"{SpareAmmo( me, held ) + (held is Gun gun ? gun.Clip1 : 0)}", -88 );
		if ( Support.GetValueOrDefault( MyId ) is > 0 and var kills ) item( hud, mount, IconOfSupport( kills ), KeyOfSupport, "", 60 );
	}
}
