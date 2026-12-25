using Sandbox.UI;

namespace ModernWarfare;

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
	static string ModeTitle( bool teams ) => teams ? Words( "MPUI_WAR", "Team Deathmatch" ) : Words( "MPUI_DEATHMATCH", "Free-for-all" );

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
			return;
		}
		if ( Replay.Current is { IsOn: true } replay )
		{
			DrawKillcam( hud, mount, replay );
			DrawFeed( hud, mount );
			DrawClock( hud, mount );
			if ( classic && _showsBoard ) DrawBoard( hud, mount, 118 );
			return;
		}
		DrawFeed( hud, mount );
		DrawClock( hud, mount );
		DrawCredit( hud, mount, 130, Screen.Width / 2 );
		DrawKilled( hud, mount );
		var me = Me;
		bool lives = me.IsValid() && Sandbox.Npcs.BaseNpc.IsLiveTarget( me.GameObject );
		if ( classic && lives )
		{
			if ( ClassicRules ) DrawWounds( hud, me );
			DrawIcons( hud, mount, me );
			DrawFallen( hud );
			DrawHits( hud, mount, me );
			DrawCompass( hud, mount, me );
			DrawGun( hud, mount, me );
			DrawGrenades( hud, me );
			DrawFriend( hud, mount, me );
			if ( ClassicRules && LootOf( me ) is { } loot ) Write( hud, mount, $"Press {Input.GetButtonOrigin( UseKey )?.ToUpperInvariant() ?? "F"} to swap for {loot.Title}", Screen.Width / 2, 345 * Unit, 13 * Unit, Color.White, 0.5f );
		}
		if ( classic && _showsBoard ) DrawBoard( hud, mount, 70 );
		else if ( classic && !lives && Replay.Current is not { IsBusy: true } ) DrawDead( hud, mount );
	}

	static void DrawDead( Painter hud, GameMount mount ) => Write( hud, mount, "Press Jump or Attack to respawn", Screen.Width / 2, 70 * Unit, 18 * Unit, Color.White, 0.5f );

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

	/// <summary>The scores are in the lower left corner, with the time and how it goes.</summary>
	void DrawClock( Painter hud, GameMount mount )
	{
		float unit = Unit, left = 52 * unit;
		var nation = NationOf( MyId );
		Shade( hud, new Rect( 0, 420 * unit, 190 * unit, 52 * unit ), Color.Black.WithAlpha( 0.35f ) );
		Picture( hud, SoldierKind.FlagOf( nation ), new Rect( 6 * unit, 424 * unit, 42 * unit, 42 * unit ), Color.White );
		if ( HasEnd ) Write( hud, mount, Clock( Ends ), 184 * unit, 430 * unit, 16 * unit, Ends < TickTime ? AxisColor : Color.White, 1 );
		int own, best;
		if ( IsTeams ) (own, best) = TeamOf( MyId ) == Team.Axis ? (AxisScore, AlliesScore) : (AlliesScore, AxisScore);
		else (own, best) = (Scores.GetValueOrDefault( MyId ), Everyone().Where( x => x.Id != MyId ).Select( x => x.Score ).DefaultIfEmpty( 0 ).Max());
		var (state, color) = own > best ? ("Winning", AlliesColor) : own < best ? ("Losing", AxisColor) : ("Tied", Gold);
		Write( hud, mount, state, left, 430 * unit, 15 * unit, color, 0 );
		DrawScore( hud, mount, 440, own, AlliesColor );
		DrawScore( hud, mount, 455, best, AxisColor );
	}

	/// <summary>A bar that gets longer up to the score that wins.</summary>
	void DrawScore( Painter hud, GameMount mount, float y, int score, Color color )
	{
		float unit = Unit, most = 96;
		Shade( hud, new Rect( 52 * unit, y * unit, most * unit, 11 * unit ), Color.Black.WithAlpha( 0.5f ) );
		Shade( hud, new Rect( 52 * unit, y * unit, most * unit * Math.Clamp( (float)score / Math.Max( 1, Limit ), 0.01f, 1 ), 11 * unit ), color.WithAlpha( 0.6f ) );
		Write( hud, mount, score.ToString(), 154 * unit, (y + 5.5f) * unit, 14 * unit, Color.White, 0 );
	}

	/// <summary>Who killed whom, above the scores.</summary>
	void DrawFeed( Painter hud, GameMount mount )
	{
		_feed.RemoveAll( x => x.Since > FeedTime );
		float y = 408 * Unit, size = 12 * Unit;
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

	const float MapSize = 108, MapLeft = 8, MapReach = 1100, PingTime = 2;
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
		var frame = new Rect( MapLeft * unit, MapLeft * unit, size, size );
		var middle = frame.Center;
		float yaw = me.EyeAngles.yaw;
		Shade( hud, frame.Grow( unit ), Color.Black.WithAlpha( 0.55f ) );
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
			foreach ( var (thing, id, at, looks) in Alive( Scene ).Select( x => (x.GameObject, IdOf( x ), x.WorldPosition, x.EyeAngles.yaw) ).Concat( Scene.GetAllComponents<EnemySoldier>().Where( x => !x.IsGone && x.Fighter != Guid.Empty ).Select( x => (x.GameObject, x.Fighter, x.WorldPosition, x.State.Eyes.yaw) ) ) )
			{
				if ( id == MyId ) continue;
				bool friend = IsTeams && TeamOf( id ) == TeamOf( MyId );
				float seen = friend ? 1 : _shots.TryGetValue( thing, out var since ) ? MathF.Min( 1, PingTime - since ) : 0;
				if ( seen <= 0 ) continue;
				var way = Rotation.FromYaw( yaw ).Inverse * (at - me.WorldPosition).WithZ( 0 ) * scale;
				using var _ = hud.Scope();
				hud.Translate( new Vector2( middle.x - way.y, middle.y - way.x ) );
				if ( friend ) hud.Rotate( yaw - looks );
				Picture( hud, friend ? "compassping_friendly" : "compassping_enemy", new Rect( -5 * unit, -5 * unit, 10 * unit, 10 * unit ), Color.White.WithAlpha( seen ) );
			}
		}
		Picture( hud, "compassping_player", new Rect( middle.x - 6 * unit, middle.y - 6 * unit, 12 * unit, 12 * unit ), Color.White );
	}

	/// <summary>Where everyone is, on this computer.</summary>
	IEnumerable<(Guid Id, Vector3 At)> Seen() => Alive( Scene ).Select( x => (IdOf( x ), x.WorldPosition) ).Concat( Scene.GetAllComponents<EnemySoldier>().Where( x => x.Fighter != Guid.Empty ).Select( x => (x.Fighter, x.WorldPosition) ) );

	/// <summary>Places that count from the right edge, whatever the screen's shape is.</summary>
	static float FromRight( float x ) => Screen.Width - (ScreenWidth - x) * Unit;

	void DrawGun( Painter hud, GameMount mount, PlayerController me )
	{
		if ( BagOf( me )?.ActiveItem is not Held { Kind: { } kind } held ) return;
		float unit = Unit;
		DrawThrown( hud, mount, me, true, 560 );
		DrawThrown( hud, mount, me, false, 526 );
		Write( hud, mount, kind.Title, FromRight( 632 ), 462 * unit, 13 * unit, Grey, 1 );
		var text = held is Gun gun ? $"{gun.Clip1} / {SpareAmmo( me, held )}" : held is Throwable ? SpareAmmo( me, held ).ToString() : "";
		Write( hud, mount, text, FromRight( 632 ), 440 * unit, 24 * unit, held is Gun { Clip1: var clip, ClipMaxSize: var most } && clip <= most / 4 ? AxisColor : Color.White, 1 );
	}

	/// <summary>How many grenades of a kind are left, with the key that throws them.</summary>
	static void DrawThrown( Painter hud, GameMount mount, PlayerController me, bool frag, float x )
	{
		if ( BagOf( me )?.Items.OfType<Throwable>().FirstOrDefault( y => (y.GunName == GunKind.Frag) == frag ) is not { Kind: { } kind } thrown || SpareAmmo( me, thrown ) is var left && left <= 0 ) return;
		float unit = Unit;
		var icon = kind.Weapon.IsFlash ? "hud_us_flashgrenade" : kind.Weapon.IsStun ? "hud_us_stungrenade" : kind.Weapon.IsSmoke ? "hud_us_smokegrenade" : "hud_us_grenade";
		Picture( hud, icon, new Rect( FromRight( x - 26 ), 396 * unit, 24 * unit, 24 * unit ), Color.White );
		Write( hud, mount, left > 1 ? $"x{left}" : "", FromRight( x + 6 ), 412 * unit, 12 * unit, Color.White, 1 );
		if ( HasKeys ) Write( hud, mount, frag ? FragKey : SpecialKey, FromRight( x - 14 ), 390 * unit, 10 * unit, Grey, 0.5f );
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
			Picture( hud, "hud_us_grenade", new Rect( middle.x - 12.5f * unit, middle.y - 12.5f * unit, 25 * unit, 25 * unit ), color );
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

	/// <summary>The name of whoever on the same side is in the middle of the screen.</summary>
	void DrawFriend( Painter hud, GameMount mount, PlayerController me )
	{
		var camera = Scene.Camera;
		var hit = Scene.Trace.Ray( camera.WorldPosition, camera.WorldPosition + camera.WorldRotation.Forward * NameReach ).IgnoreGameObjectHierarchy( me.GameObject ).WithoutTags( "trigger", "playerclip" ).Run();
		if ( !hit.Hit || FighterOf( hit.GameObject ) is var id && (id == Guid.Empty || id == MyId) ) return;
		if ( !IsTeams || TeamOf( id ) == TeamOf( MyId ) ) Write( hud, mount, NameOf( id ), Screen.Width / 2, 285 * Unit, 14 * Unit, ColorOf( TeamOf( id ) ), 0.5f );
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
