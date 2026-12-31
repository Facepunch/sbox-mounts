using Sandbox.UI;

namespace ModernWarfareTwo;

// What this player sees of it, laid out like in the game's own menu files
public sealed partial class Match
{
	/// <summary>The game's own screen is this big, wherever its menu files put things.</summary>
	const float ScreenWidth = 640, ScreenHeight = 480;
	const float HitTime = 2, FeedTime = 6, NameReach = 3000, IconReach = 2500;
	const int FeedRows = 5;

	/// <summary>The own side is green and the other one red, whichever they are.</summary>
	static Color AlliesColor => new( 0.55f, 0.85f, 0.5f );
	static Color AxisColor => new( 0.9f, 0.4f, 0.35f );
	static Color Grey => new( 0.75f, 0.75f, 0.72f );
	/// <summary>What the game's menus show the chosen one in.</summary>
	static Color Gold => new( 0.98f, 0.96f, 0.39f );

	readonly List<(Vector3 From, RealTimeSince Since)> _hits = [];
	readonly List<(string Killer, Team KillerTeam, string Victim, Team VictimTeam, string Icon, RealTimeSince Since)> _feed = [];
	bool _hides, _hidesFeed;

	static float Unit => Screen.Height / ScreenHeight;
	Color ColorOf( Team team ) => !IsTeams || team == Team.None ? Color.White : team == TeamOf( MyId ) ? AlliesColor : AxisColor;
	/// <summary>The game's own text in the player's language.</summary>
	static string Words( string name, string otherwise = "" ) => Mount?.TextOf( name ) is { Length: > 0 } text ? text : otherwise;

	/// <summary>Tell someone where a hit came from.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowHit( PlayerController player, Vector3 from )
	{
		if ( Current is { } match && player.IsValid() && match.Me == player ) match._hits.Add( (from, 0) );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowKill( string killer, int killerTeam, string victim, int victimTeam, string icon )
	{
		if ( Current is not { } match ) return;
		match._feed.Add( (killer, (Team)killerTeam, victim, (Team)victimTeam, icon, 0) );
		if ( match._feed.Count > FeedRows ) match._feed.RemoveAt( 0 );
	}

	void Draw()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		bool classic = ClassicHud && Phase != MatchPhase.Off;
		HideSandbox( classic || IsInLobby || _hidesForMap );
		if ( _marked < MarkTime && !IsInLobby && !IsMenuOpen && Scene.Camera.IsValid() )
		{
			using var marks = Scene.Camera.BeginHud();
			DrawMark( marks );
		}
		if ( Phase == MatchPhase.Off || IsInLobby || Mount is not { IsMounted: true } mount || !Scene.Camera.IsValid() ) return;
		using var hud = Scene.Camera.BeginHud();
		if ( IsMenuOpen )
		{
			DrawMenu( hud, mount );
			return;
		}
		if ( Phase == MatchPhase.Over )
		{
			bool? wins = IsTeams ? WinnerTeam == 0 ? null : (Team)WinnerTeam == TeamOf( MyId ) : Winner == Guid.Empty ? null : Winner == MyId;
			Write( hud, mount, wins switch { true => Words( "MP_VICTORY", "Victory!" ), false => Words( "MP_DEFEAT", "Defeat!" ), _ => Words( "MP_DRAW", "Draw!" ) }, Screen.Width / 2, 44 * Unit, 38 * Unit, wins switch { true => AlliesColor, false => AxisColor, _ => Color.White }, 0.5f );
			Write( hud, mount, IsTeams && WinnerTeam != 0 ? $"{SoldierKind.NationTitle( NationOf( (Team)WinnerTeam ) )} won the match" : !IsTeams && Winner != Guid.Empty ? $"{NameOf( Winner )} won the match" : "", Screen.Width / 2, 74 * Unit, 16 * Unit, Color.White, 0.5f );
			DrawBoard( hud, mount, 108 );
			if ( _bonus > 0 ) Write( hud, mount, $"Match Bonus: {_bonus}", Screen.Width / 2, 92 * Unit, 14 * Unit, Gold, 0.5f );
			return;
		}
		if ( _remote is not null )
		{
			DrawRemote( hud, mount );
			DrawFeed( hud, mount );
			DrawMark( hud );
			DrawPoints( hud, mount );
			if ( !DrawNotice( hud, mount ) ) DrawSplash( hud, mount );
			DrawMessages( hud, mount );
			DrawNuke( hud, mount );
			return;
		}
		if ( Replay.Current is { IsOn: true } replay )
		{
			ReadCopy();
			DrawKillcam( hud, mount, replay );
			DrawFeed( hud, mount );
			DrawClock( hud, mount );
			if ( classic && _showsBoard ) DrawBoard( hud, mount, 118 );
			return;
		}
		DrawLost( hud );
		DrawRound( hud, mount );
		DrawFeed( hud, mount );
		if ( !Hardcore ) DrawClock( hud, mount );
		DrawCredit( hud, mount, 130, Screen.Width / 2 );
		DrawPoints( hud, mount );
		if ( !DrawNotice( hud, mount ) ) DrawSplash( hud, mount );
		DrawMessages( hud, mount );
		DrawNuke( hud, mount );
		if ( classic ) DrawProgress( hud );
		var me = Me;
		bool lives = me.IsValid() && Sandbox.Npcs.BaseNpc.IsLiveTarget( me.GameObject );
		if ( classic && lives )
		{
			_copied = false;
			DrawShield( hud );
			DrawDrug( hud, mount );
			if ( ClassicRules ) DrawWounds( hud, me );
			DrawIcons( hud, mount, me );
			DrawFallen( hud );
			DrawHits( hud, mount, me );
			bool isOff = IsEmped( MyId );
			if ( !_showsBoard && !isOff && (!Hardcore || RadarsOf( MyId ) > 0) ) DrawCompass( hud, mount, me );
			if ( !Hardcore && !isOff ) DrawGun( hud, mount, me );
			DrawSwap( hud, mount );
			DrawBag( hud );
			if ( SoldierMove.Of( me ) is { CanClimb: true } ) Picture( hud, "hint_mantle", new Rect( Screen.Width / 2 - 20 * Unit, 268 * Unit, 40 * Unit, 40 * Unit ), Color.White.WithAlpha( 0.9f ) );
			DrawGoals( hud, mount, me );
			DrawSupply( hud, mount, me );
			DrawGrenades( hud, me );
			DrawBombs( hud, me );
			DrawDown( hud, mount, me );
			DrawFriend( hud, mount, me );
			if ( ClassicRules && !IsDown( me ) && !IsPlacing && CrateAt( me ) is null && LootOf( me ) is { } loot ) Write( hud, mount, $"Press [{Input.GetButtonOrigin( UseKey )?.ToUpperInvariant() ?? "F"}] to swap for {loot.Title}", Screen.Width / 2, 345 * Unit, 13 * Unit, Color.White, 0.5f );
		}
		if ( classic && _showsBoard )
		{
			DrawStanding( hud, mount );
			DrawBoard( hud, mount, 46 );
		}
		else if ( classic && !lives && Replay.Current is not { IsBusy: true } ) DrawDead( hud, mount );
	}

	void DrawDead( Painter hud, GameMount mount )
	{
		if ( IsBetween ) return;
		var text = MayReturn( MyId ) ? "Press Jump or Attack to respawn" : Played == MatchMode.Headquarters ? Words( "MP_WAITING_FOR_HQ", "Waiting for HQ to be destroyed..." ) : Words( "MP_SPAWN_NEXT_ROUND", "You will respawn next round." );
		Write( hud, mount, text, Screen.Width / 2, 70 * Unit, 18 * Unit, Color.White, 0.5f );
	}

	/// <summary>Sandbox draws its health, ammo, weapon list and hints on one panel, and who killed what on another.</summary>
	void HideSandbox( bool hide )
	{
		HideFeed( hide || Phase != MatchPhase.Off );
		if ( hide == _hides && !hide ) return;
		_hides = hide;
		foreach ( var layer in Scene.GetAllComponents<PanelComponent>() )
			if ( layer.GetType().Name is "HudLayer" && layer.Panel is { } panel ) panel.Style.Display = hide ? DisplayMode.None : null;
		if ( Me is { } me && me.GameObject.Components.GetAll( FindMode.EverythingInSelf ).FirstOrDefault( x => x.GetType().Name == "PlayerDamageIndicators" ) is { } arc && arc.Enabled == hide ) arc.Enabled = !hide;
	}

	/// <summary>Matches tell who killed whom by themselves, whatever the rest of the screen looks like.</summary>
	void HideFeed( bool hide )
	{
		if ( hide == _hidesFeed && !hide ) return;
		_hidesFeed = hide;
		foreach ( var feed in Scene.GetAllComponents<PanelComponent>() )
			if ( feed.GetType().Name == "Feed" && feed.Panel is { } panel ) panel.Style.Display = hide ? DisplayMode.None : null;
	}

	static string Clock( float seconds ) => TimeSpan.FromSeconds( Math.Max( 0, MathF.Ceiling( seconds ) ) ) is var time ? $"{(int)time.TotalMinutes}:{time:ss}" : "";

	/// <summary>Text that stands on a line, the way the game's menus put it.</summary>
	static void Stand( Painter hud, GameMount mount, string text, float x, float line, float size, Color color, float align = 0 ) => Write( hud, mount, text, x, line - size * 0.36f, size, color, align );

	static float FromFoot( float y ) => Screen.Height + (y + HudRise) * Unit;
	/// <summary>How far the score is from the very edge.</summary>
	const float HudRise = -20, HudSide = 4;
	Color TimeColor => Ends > 60 ? Color.White : Ends > 30 ? new( 1, 0.75f, 0 ) : new( 1, 0.5f, 0 );

	static readonly Color OwnBar = new( 0.63f, 0.86f, 0.6f ), OtherBar = new( 0.78f, 0.28f, 0.24f );

	/// <summary>The scores are in the lower left corner: the player's side on top, the others below, with the time and who's ahead over them.</summary>
	void DrawClock( Painter hud, GameMount mount )
	{
		float unit = Unit;
		var (own, best, nation, _) = Standing;
		Picture( hud, "hud_scorebar", new Rect( 0, FromFoot( -62.67f ), 341.33f * unit, 42.67f * unit ), Color.White.WithAlpha( 0.65f ) );
		DrawScore( hud, mount, own, "top", -44, 12, OwnBar );
		DrawScore( hud, mount, best, "bottom", -30.67f, 10.67f, OtherBar );
		Picture( hud, SoldierKind.FlagOf( nation ), new Rect( 5.33f * unit, FromFoot( -58.67f ), 54.67f * unit, 54.67f * unit ), Color.White );
		var (text, color) = own == best ? (Words( "MP_TIED_CAPS", "TIED" ), new Color( 1, 0.85f, 0.4f )) : own > best ? (Words( "MP_WINNING_CAPS", "WINNING" ), OwnBar) : (Words( "MP_LOSING_CAPS", "LOSING" ), OtherBar);
		Write( hud, mount, text, 65 * unit, FromFoot( -53 ), 13 * unit, color, 0 );
		if ( HasEnd ) Write( hud, mount, Ends > 30 ? Clock( Ends ) : $"0:{MathF.Max( 0, Ends ).ToString( "00.0", System.Globalization.CultureInfo.InvariantCulture )}", 214 * unit, FromFoot( -53 ), 13 * unit, TimeColor, 1 );
	}

	/// <summary>The player's score and that of the best of the others, with who they fight for.</summary>
	(int Own, int Best, string Nation, string Others) Standing
	{
		get
		{
			var nation = NationOf( MyId );
			if ( !IsTeams ) return (Scores.GetValueOrDefault( MyId ), Everyone().Where( x => x.Id != MyId ).Select( x => x.Score ).DefaultIfEmpty( 0 ).Max(), nation, NationOf( nation == NationOf( Team.Allies ) ? Team.Axis : Team.Allies ));
			return TeamOf( MyId ) == Team.Axis ? (AxisScore, AlliesScore, nation, NationOf( Team.Allies )) : (AlliesScore, AxisScore, nation, NationOf( Team.Axis ));
		}
	}

	/// <summary>A bar that gets longer up to the score that wins, with a slanted end and the score before it.</summary>
	void DrawScore( Painter hud, GameMount mount, int score, string side, float y, float high, Color color )
	{
		const float Wide = 128, Cap = 12;
		float unit = Unit, left = 88 * unit, top = FromFoot( y ), share = Math.Clamp( (float)score / Math.Max( 1, Limit ), 0, 1 );
		var whole = new Rect( left, top, (Wide - Cap) * unit, high * unit );
		Picture( hud, $"hud_scorebar_{side}bar_bg", whole, Color.White.WithAlpha( 0.8f ) );
		Picture( hud, $"hud_scorebar_{side}cap_bg", new Rect( whole.Right, top, Cap * unit, high * unit ), Color.White.WithAlpha( 0.8f ) );
		if ( share > 0 )
		{
			float wide = whole.Width * share;
			Picture( hud, $"hud_scorebar_{side}bar", new Rect( left, top, wide, high * unit ), color );
			Picture( hud, $"hud_scorebar_{side}cap", new Rect( left + wide, top, Cap * unit, high * unit ), color );
		}
		Write( hud, mount, score.ToString(), left - 4 * unit, top + high * unit / 2, (high + 3) * unit, Color.White, 1 );
	}

	/// <summary>Who killed whom, above the scores.</summary>
	void DrawFeed( Painter hud, GameMount mount )
	{
		_feed.RemoveAll( x => x.Since > FeedTime );
		float y = 388 * Unit, size = 12.5f * Unit;
		foreach ( var line in _feed.AsEnumerable().Reverse() )
		{
			float seen = Math.Clamp( FeedTime - line.Since, 0, 1 ), x = 8 * Unit;
			Write( hud, mount, line.Killer, x, y, size, ColorOf( line.KillerTeam ).WithAlpha( seen ), 0 );
			x += Measure( mount, line.Killer, size ) + (line.Killer == "" ? 0 : 5 * Unit);
			float wide = IsWide( line.Icon ) ? 32 : 16;
			Picture( hud, line.Icon, new Rect( x, y - 8 * Unit, wide * Unit, 16 * Unit ), Color.White.WithAlpha( seen ) );
			Write( hud, mount, line.Victim, x + (wide + 5) * Unit, y, size, ColorOf( line.VictimTeam ).WithAlpha( seen ), 0 );
			y -= 16 * Unit;
		}
	}

	/// <summary>Long guns have pictures twice as wide as high.</summary>
	static bool IsWide( string icon ) => HudPicture.Load( icon ) is { IsValid: true } picture && picture.Width > picture.Height;

	const float MapSize = 100, MapLeft = 6, MapTop = 6, MapReach = 1100, PingTime = 2;
	/// <summary>Where someone shot from without a silencer, which gives them away.</summary>
	readonly Dictionary<GameObject, RealTimeSince> _shots = [];

	/// <summary>Someone can be heard.</summary>
	internal static void Ping( GameObject shooter )
	{
		if ( Current is { Phase: MatchPhase.Play } match && shooter.IsValid() ) match._shots[shooter] = 0;
	}

	/// <summary>The map from above in the upper left corner, turned so that the player looks up.</summary>
	void DrawCompass( Painter hud, GameMount mount, PlayerController me )
	{
		if ( Map is not { } map ) return;
		float unit = Unit, size = MapSize * unit, scale = size / 2 / MapReach;
		var frame = new Rect( (MapLeft + HudSide) * unit, (MapTop + HudSide) * unit, size, size );
		var middle = frame.Center;
		float yaw = me.EyeAngles.yaw;
		Shade( hud, frame.Grow( MathF.Max( 1, unit * 0.7f ) ), Color.White.WithAlpha( 0.35f ) );
		Shade( hud, frame, Color.Black.WithAlpha( 0.75f ) );
		Picture( hud, "minimap_background", frame, Color.White );
		using ( hud.Scope() )
		{
			hud.Clip( frame, 0 );
			if ( map.Corners is { } corners && MapKind.Find( map.Map ) is { } kind )
			{
				var north = Rotation.FromYaw( map.North ).Inverse;
				var (nw, se, at) = (north * corners.NorthWest, north * corners.SouthEast, north * me.WorldPosition);
				using var _ = hud.Scope();
				hud.Translate( middle );
				hud.Rotate( yaw - map.North );
				Picture( hud, $"compass_map_{kind.Zone}", new Rect( (at.y - nw.y) * scale, (at.x - nw.x) * scale, (nw.y - se.y) * scale, (nw.x - se.x) * scale ), Color.White.WithAlpha( 0.9f ) );
			}
			foreach ( var gone in _shots.Where( x => !x.Key.IsValid() || x.Value > PingTime ).Select( x => x.Key ).ToArray() ) _shots.Remove( gone );
			Vector2 spotOf( Vector3 at )
			{
				var way = Rotation.FromYaw( yaw ).Inverse * (at - me.WorldPosition).WithZ( 0 ) * scale;
				return new( -way.y, -way.x );
			}
			DrawSweep( hud, frame, spotOf );
			foreach ( var goal in HasGoals ? Goals : [] )
			{
				if ( IconOf( goal, TeamOf( MyId ) ) is not { } icon ) continue;
				var spot = spotOf( goal.WorldPosition );
				float half = 7 * unit, most = size / 2 - half;
				spot = new( Math.Clamp( spot.x, -most, most ), Math.Clamp( spot.y, -most, most ) );
				Picture( hud, icon, new Rect( middle.x + spot.x - half, middle.y + spot.y - half, half * 2, half * 2 ), Color.White );
			}
			foreach ( var (picture, at, turned, wide) in CraftOnMap() )
			{
				float half = wide / 2 * unit;
				var spot = spotOf( at );
				// Those that are further away stay at the edge
				if ( wide > 16 ) spot = new( Math.Clamp( spot.x, -size / 2, size / 2 ), Math.Clamp( spot.y, -size / 2, size / 2 ) );
				using var _ = hud.Scope();
				hud.Translate( middle + spot );
				if ( turned is { } way ) hud.Rotate( yaw - way );
				Picture( hud, picture, new Rect( -half, -half, half * 2, half * 2 ), Color.White );
			}
			foreach ( var (thing, id, at, looks) in Everybody() )
			{
				if ( id == MyId ) continue;
				bool friend = IsTeams && TeamOf( id ) == TeamOf( MyId );
				float seen = friend ? 1 : _shots.TryGetValue( thing, out var since ) ? MathF.Min( 1, PingTime - since ) : 0;
				if ( seen <= 0 ) continue;
				var way = Rotation.FromYaw( yaw ).Inverse * (at - me.WorldPosition).WithZ( 0 ) * scale;
				using var _ = hud.Scope();
				hud.Translate( new Vector2( middle.x - way.y, middle.y - way.x ) );
				if ( friend ) hud.Rotate( yaw - looks );
				Picture( hud, friend ? "compassping_friendly_mp" : "compassping_enemy", new Rect( -5 * unit, -5 * unit, 10 * unit, 10 * unit ), Color.White.WithAlpha( seen ) );
			}
		}
		if ( IsScrambled( me ) ) Picture( hud, "ac130_overlay_grain", frame, Color.White );
		Picture( hud, "minimap_scanlines", frame, Color.White.WithAlpha( 0.5f ) );
		Picture( hud, "compassping_player", new Rect( middle.x - 6 * unit, middle.y - 6 * unit, 12 * unit, 12 * unit ), Color.White );
	}

	const float ScrambleReach = 700;

	/// <summary>An enemy with a jammer is close, or another plane is in the way.</summary>
	bool IsScrambled( PlayerController me ) => Scene.GetAllComponents<SpyPlane>().Any( x => x.Jams && AreFoes( x.Owner, MyId ) ) || Everybody().Any( x => x.Id != MyId && AreFoes( x.Id, MyId ) && Has( x.Id, Perks.Scrambler ) && x.At.Distance( me.WorldPosition ) < ScrambleReach );

	/// <summary>Where everyone is, on this computer.</summary>
	internal IEnumerable<(Guid Id, Vector3 At)> Seen() => Alive( Scene ).Select( x => (IdOf( x ), x.WorldPosition) ).Concat( Scene.GetAllComponents<EnemySoldier>().Where( x => x.Fighter != Guid.Empty ).Select( x => (x.Fighter, x.WorldPosition) ) );

	/// <summary>Places that count from the right edge, whatever the screen's shape is.</summary>
	static float FromRight( float x ) => Screen.Width - (ScreenWidth - x) * Unit;

	Held _named;
	RealTimeSince _sinceNamed;
	const float NameTime = 3;

	/// <summary>What's in the hands and in the pockets, in the lower right corner.</summary>
	void DrawGun( Painter hud, GameMount mount, PlayerController me )
	{
		float unit = Unit, right = Screen.Width;
		Rect at( float x, float y, float wide, float high ) => new( right + x * unit, FromFoot( y ), wide * unit, high * unit );
		Picture( hud, "hud_weaponbar", at( -349.33f, -76, 349.33f, 56 ), Color.White.WithAlpha( 0.65f ) );
		var circle = at( -108, -97, 126, 126 );
		float turn = me.EyeAngles.yaw - (Map?.North ?? 0);
		for ( int i = 0; i < 8; i++ )
		{
			// They fade away from where the player looks
			float way = turn + i * 45, shown = MathF.Max( 0, MathF.Cos( way.DegreeToRadian() ) );
			if ( shown < 0.05f ) continue;
			using var _ = hud.Scope();
			hud.Translate( circle.Center );
			hud.Rotate( way );
			var tint = Color.White.WithAlpha( shown * 0.9f );
			if ( i % 2 == 0 ) Write( hud, mount, "NESW"[i / 2].ToString(), 0, -50 * unit, 11 * unit, tint, 0.5f );
			else Shade( hud, new Rect( -0.6f * unit, -52 * unit, 1.2f * unit, 5 * unit ), tint );
		}
		DrawThrown( hud, mount, me, GrenadeSlot, at( -108, -76, 18.67f, 18.67f ), FragKey );
		DrawThrown( hud, mount, me, SpecialSlot, at( -133, -76, 18.67f, 18.67f ), SpecialKey );
		if ( HasKeys && SupportOf( MyId ).FirstOrDefault() is { } id )
		{
			// The reward that the key calls for, and how many more there are behind it
			var kind = Bare( id );
			var pad = at( -61, -50, 32, 32 );
			PictureIn( hud, kind == SentryItem ? "dpad_killstreak_sentry_gun" : Streak.Get( kind )?.PadIcon, pad, Color.White );
			Write( hud, mount, $"[{KeyOfSupport}]", pad.Center.x, pad.Bottom + 5 * unit, 10 * unit, MenuGold, 0.5f );
			if ( SupportOf( MyId ).Length is > 1 and var more ) Write( hud, mount, $"+{more - 1}", pad.Right, pad.Top + 4 * unit, 10 * unit, Color.White, 0 );
		}
		if ( BagOf( me )?.ActiveItem is not Held { Kind: { } own } held ) return;
		if ( held is Gun { CanSteady: true } ) Write( hud, mount, $"Hold {Input.GetButtonOrigin( "run" )?.ToUpperInvariant() ?? "SHIFT"} to steady", Screen.Width / 2, 400 * unit, 13 * unit, Color.White, 0.5f );
		if ( held != _named ) (_named, _sinceNamed) = (held, 0);
		// Only seen for a while after it was taken out
		float seen = Math.Clamp( NameTime - _sinceNamed, 0, 1 );
		if ( seen > 0 && !own.Id.StartsWith( "killstreak_" ) ) Write( hud, mount, own.Title, right - 142 * unit, FromFoot( -67 ), 14 * unit, Color.White.WithAlpha( seen ), 1 );
		if ( held is not Gun { ClipMaxSize: > 0 } gun ) return;
		bool low = gun.Clip1 <= gun.ClipMaxSize / 4;
		int spare = SpareAmmo( me, held );
		WriteBig( hud, mount, gun.Clip1.ToString(), right - 134 * unit, FromFoot( -42 ), 24 * unit, low ? AxisColor : Color.White, 1 );
		Write( hud, mount, spare.ToString(), right - 129 * unit, FromFoot( -39 ), 14 * unit, spare == 0 ? AxisColor : Color.White.WithAlpha( 0.85f ), 0 );
		DrawClip( hud, own, gun.Clip1, own.Weapon.ClipSize, own.IsPair ? -40 : -34 );
		if ( own.IsPair ) DrawClip( hud, own, gun.Clip2, own.Weapon.ClipSize, -52 );
	}

	/// <summary>Every round that's left in the gun, from right to left. The gaps are those that were fired.</summary>
	static void DrawClip( Painter hud, GunKind kind, int left, int whole, float foot )
	{
		const float Most = 130, From = 172;
		int count = Math.Max( left, whole );
		var (picture, wide, high, rows) = kind.Weapon.ClipLook switch
		{
			2 => ("ammo_counter_riflebullet_mp", 5f, 10f, count > 30 ? 2 : 1),
			3 => ("ammo_counter_shotgunshell_mp", 7f, 12f, 1),
			4 => ("ammo_counter_rocket_mp", 28f, 9f, 1),
			_ => ("ammo_counter_bullet_mp", 4f, 9f, count > 40 ? 2 : 1)
		};
		if ( kind.IsPair || count > 100 ) high = 5;
		if ( count > 100 ) rows = 4;
		float unit = Unit;
		float step = MathF.Min( wide, Most / Math.Max( 1, (count + rows - 1) / rows ) );
		for ( int i = 0; i < count; i++ )
		{
			// Whole columns empty one after the other
			int column = i / rows, row = i % rows;
			var place = new Rect( Screen.Width - (From + (column + 1) * step) * unit, FromFoot( foot - (row + 1) * high ), MathF.Max( step, 2 ) * unit, high * unit );
			Picture( hud, picture, place, i < left ? Color.White.WithAlpha( 0.85f ) : Color.Black.WithAlpha( 0.35f ) );
		}
	}

	/// <summary>How many grenades of a kind are left, with the key that throws them.</summary>
	void DrawThrown( Painter hud, GameMount mount, PlayerController me, int slot, Rect place, string key )
	{
		string icon;
		int left = 1;
		if ( slot == GrenadeSlot && Has( MyId, Perks.BlastShield ) ) icon = "equipment_blast_shield";
		else
		{
			if ( BagOf( me )?.Items.OfType<Throwable>().FirstOrDefault( y => y.Slot == slot && !y.IsDevice && !y.IsMarker ) is not { } thrown ) return;
			left = thrown.Left;
			icon = thrown.GunName switch { GunKind.Frag => "equipment_frag", GunKind.Semtex => "equipment_semtex", GunKind.ThrowingKnife => "equipment_throwing_knife", GunKind.C4 => "equipment_c4", GunKind.Claymore => "equipment_claymore", GunKind.Flare => "equipment_flare", "flash_grenade_mp" => "weapon_flashbang", "concussion_grenade_mp" => "weapon_concgrenade", _ => "weapon_smokegrenade" };
			if ( left <= 0 && !(thrown.GunName == GunKind.C4 && Charge.Of( Scene, MyId, GunKind.C4 ).Any()) ) return;
		}
		PictureIn( hud, icon, place, Color.White.WithAlpha( 0.9f ) );
		if ( left > 1 ) Write( hud, mount, left.ToString(), place.Right, place.Bottom - 3 * Unit, 11 * Unit, Color.White, 0.5f );
		if ( HasKeys ) Write( hud, mount, $"[{key}]", place.Center.x, place.Top - 5 * Unit, 9 * Unit, Color.White.WithAlpha( 0.65f ), 0.5f );
	}

	const float GrenadeNear = 250, GrenadeOffset = 50;

	/// <summary>Grenades that lie close by are shown around the middle of the screen.</summary>
	void DrawGrenades( Painter hud, PlayerController me )
	{
		float unit = Unit;
		foreach ( var grenade in Scene.GetAllComponents<Grenade>() )
		{
			if ( !grenade.IsLive || grenade.WorldPosition.Distance( me.WorldPosition ) is var far && far > GrenadeNear ) continue;
			var way = Rotation.FromYaw( me.EyeAngles.yaw ).Inverse * (grenade.WorldPosition - me.WorldPosition).WithZ( 0 );
			var color = Color.White.WithAlpha( MathF.Min( 1, (1 - far / GrenadeNear) * 4 ) );
			var side = new Vector2( -way.y, -way.x ).Normal;
			var middle = Screen.Size / 2 + side * GrenadeOffset * unit;
			Picture( hud, "hud_grenadeicon", new Rect( middle.x - 12.5f * unit, middle.y - 12.5f * unit, 25 * unit, 25 * unit ), color );
			using var _ = hud.Scope();
			hud.Translate( Screen.Size / 2 );
			hud.Rotate( MathF.Atan2( -way.y, way.x ).RadianToDegree() );
			hud.Fill = color;
			hud.Triangle( new Vector2( 0, -(GrenadeOffset + 24) * unit ), new Vector2( -6 * unit, -(GrenadeOffset + 16) * unit ), new Vector2( 6 * unit, -(GrenadeOffset + 16) * unit ) );
		}
	}

	readonly List<(Team Team, Vector3 At, RealTimeSince Since)> _fallen = [];
	const float FallenTime = 5;

	/// <summary>Show a side where one of them died.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowDead( int team, Vector3 at ) => Current?._fallen.Add( ((Team)team, at + Vector3.Up * 54, 0) );

	void DrawFallen( Painter hud )
	{
		_fallen.RemoveAll( x => x.Since > FallenTime );
		if ( !IsTeams ) return;
		foreach ( var (team, at, _) in _fallen )
		{
			if ( team != TeamOf( MyId ) || Vector3.Dot( at - Scene.Camera.WorldPosition, Scene.Camera.WorldRotation.Forward ) < 10 ) continue;
			var spot = Scene.Camera.PointToScreenPixels( at );
			float size = 12 * Unit;
			Picture( hud, "headicon_dead", new Rect( spot.x - size / 2, spot.y - size / 2, size, size ), Color.White.WithAlpha( 0.61f ) );
		}
	}

	void DrawHits( Painter hud, GameMount mount, PlayerController me )
	{
		_hits.RemoveAll( x => x.Since > HitTime );
		foreach ( var (from, since) in _hits )
		{
			var way = Rotation.FromYaw( me.EyeAngles.yaw ).Inverse * (from - me.EyeTransform.Position).WithZ( 0 );
			using var _ = hud.Scope();
			hud.Translate( Screen.Size / 2 );
			hud.Rotate( MathF.Atan2( -way.y, way.x ).RadianToDegree() );
			Picture( hud, "hit_direction", new Rect( -64 * Unit, -160 * Unit, 128 * Unit, 64 * Unit ), Color.White.WithAlpha( MathF.Min( 1, (1 - since / HitTime) * 2 ) ) );
		}
	}

	bool IsInView( Vector3 at, GameObject whose, PlayerController me ) => !Scene.Trace.Ray( Scene.Camera.WorldPosition, at ).IgnoreGameObjectHierarchy( me.GameObject ).IgnoreGameObjectHierarchy( whose ).WithoutTags( "trigger", "playerclip", "playercontroller", "projectile" ).Run().Hit;

	/// <summary>The names of everyone on the same side float over them.</summary>
	void DrawIcons( Painter hud, GameMount mount, PlayerController me )
	{
		if ( !IsTeams ) return;
		var own = TeamOf( MyId );
		var eye = Scene.Camera.WorldPosition;
		foreach ( var (thing, id, at) in Alive( Scene ).Select( x => (x.GameObject, IdOf( x ), x.WorldPosition + Vector3.Up * (x.CurrentHeight + 14)) ).Concat( Scene.GetAllComponents<EnemySoldier>().Select( x => (x.GameObject, x.Fighter, x.WorldPosition + Vector3.Up * 86) ) ) )
		{
			if ( id == MyId || id == Guid.Empty || TeamOf( id ) != own || at.Distance( eye ) is var far && far > IconReach || Vector3.Dot( at - eye, Scene.Camera.WorldRotation.Forward ) < 10 || !IsInView( at, thing, me ) ) continue;
			var spot = Scene.Camera.PointToScreenPixels( at );
			Write( hud, mount, NameOf( id ), spot.x, spot.y, Math.Clamp( 5000 / far, 8, 13 ) * Unit, AlliesColor.WithAlpha( 0.9f ), 0.5f );
		}
	}

	/// <summary>An enemy is right in the middle of the screen, and lets it show.</summary>
	internal static bool AimsAtFoe { get; private set; }

	/// <summary>The name of whoever is in the middle of the screen.</summary>
	void DrawFriend( Painter hud, GameMount mount, PlayerController me )
	{
		var camera = Scene.Camera;
		AimsAtFoe = false;
		var hit = Scene.Trace.Ray( camera.WorldPosition, camera.WorldPosition + camera.WorldRotation.Forward * NameReach ).IgnoreGameObjectHierarchy( me.GameObject ).WithoutTags( "trigger", "playerclip" ).Run();
		if ( !hit.Hit || FighterOf( hit.GameObject ) is var id && (id == Guid.Empty || id == MyId) ) return;
		bool foe = AreFoes( id, MyId );
		if ( foe && Has( id, Perks.SpyGame ) ) return;
		AimsAtFoe = foe;
		Write( hud, mount, NameOf( id ), Screen.Width / 2, 285 * Unit, 14 * Unit, foe ? AxisColor : AlliesColor, 0.5f );
	}

	// Drawing

	static float Measure( GameMount mount, string text, float size ) => mount.Font?.Measure( text, size ) ?? text.Length * size * 0.5f;

	/// <param name="middle">Where the middle of the line is.</param>
	/// <param name="align">0 starts at the place, 1 ends there and 0.5 is around it.</param>
	static void Write( Painter hud, GameMount mount, string text, float x, float middle, float size, Color color, float align )
	{
		if ( string.IsNullOrEmpty( text ) ) return;
		x -= Measure( mount, text, size ) * align;
		float shadow = MathF.Max( 1, size / 18 );
		if ( mount.Font is { } font )
		{
			font.Write( hud, text, x + shadow, middle - size / 2 + shadow, size, Color.Black.WithAlpha( color.a * 0.8f ) );
			font.Write( hud, text, x, middle - size / 2, size, color );
			return;
		}
		// Text that doesn't fit its box isn't shown at all
		hud.TextStyle = new TextStyle( "Poppins", size * 0.75f ) { FontWeight = 700, Color = color, Alignment = TextFlag.LeftCenter | TextFlag.SingleLine };
		hud.Text( text, new Rect( x, middle - size, Screen.Width, size * 2 ) );
	}

	static void Picture( Painter hud, string name, Rect rect, Color tint )
	{
		if ( HudPicture.Load( name ) is { IsValid: true } texture ) hud.Texture( texture, rect, tint );
	}

	static void Shade( Painter hud, Rect rect, Color color ) => hud.Texture( Texture.White, rect, color );

	/// <summary>Cut off what is too long.</summary>
	static string Fit( GameMount mount, string text, float size, float width )
	{
		if ( Measure( mount, text, size ) <= width ) return text;
		while ( text.Length > 1 && Measure( mount, text + "...", size ) > width ) text = text[..^1];
		return text + "...";
	}
}
