using Sandbox.UI;

namespace CallOfDuty;

// What this player sees of it, laid out like in the game's own menu files
public sealed partial class Match
{
	/// <summary>The game's own screen is this big, wherever its menu files put things.</summary>
	const float ScreenWidth = 640, ScreenHeight = 480;
	const float HitTime = 2, FeedTime = 6, NameReach = 3000, IconReach = 2500;
	const int FeedRows = 5;

	static Color AlliesColor => new( 0.45f, 0.75f, 0.45f );
	static Color AxisColor => new( 0.85f, 0.45f, 0.4f );
	static Color Grey => new( 0.75f, 0.75f, 0.72f );
	/// <summary>What the game's menus show the chosen one in.</summary>
	static Color Gold => new( 0.98f, 0.96f, 0.39f );

	readonly List<(Vector3 From, RealTimeSince Since)> _hits = [];
	readonly List<(string Killer, Team KillerTeam, string Victim, Team VictimTeam, string Icon, RealTimeSince Since)> _feed = [];
	bool _hides, _hidesFeed;

	static float Unit => Screen.Height / ScreenHeight;
	Color ColorOf( Team team ) => !IsTeams ? Color.White : team switch { Team.Allies => AlliesColor, Team.Axis => AxisColor, _ => Color.White };
	/// <summary>The game's own text in the player's language.</summary>
	static string Words( string name, string otherwise = "" ) => Mount?.TextOf( name ) is { Length: > 0 } text ? text : otherwise;
	static string ModeTitle( MatchMode mode ) => ModeRules.For( mode ).Title;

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

	/// <summary>Whether something else is on the whole screen.</summary>
	internal static bool HidesScreen => Current is { } match && (match.IsInLobby || match.IsMenuOpen || match._hidesForMap || match.Phase == MatchPhase.Over || Replay.Current is { IsOn: true });
	internal static string UseKeyName => Input.GetButtonOrigin( UseKey )?.ToUpperInvariant() ?? "F";
	/// <summary>Write a line around a place, in the game's own letters.</summary>
	internal static void WriteLine( Painter hud, GameMount mount, string text, float x, float y, float size, Color color ) => Write( hud, mount, text, x, y, size, color, 0.5f );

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
			var text = Rules.ScoresTeams ? (Team)WinnerTeam switch { Team.Allies => Words( "MPSCRIPT_ALLIES_WIN", "Allies Win!" ), Team.Axis => Words( "MPSCRIPT_AXIS_WIN", "Axis Win!" ), _ => Words( "MPSCRIPT_THE_GAME_IS_A_TIE", "The game is a tie!" ) }
				: Winner == Guid.Empty ? Words( "MPSCRIPT_THE_GAME_IS_A_TIE", "The game is a tie!" ) : $"{NameOf( Winner )} Wins!";
			Write( hud, mount, text, Screen.Width / 2, 60 * Unit, 34 * Unit, Color.White, 0.5f );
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
		DrawGoals( hud, mount );
		DrawCredit( hud, mount, 130 );
		DrawKilled( hud, mount );
		var me = Me;
		bool lives = me.IsValid() && Sandbox.Npcs.BaseNpc.IsLiveTarget( me.GameObject );
		if ( classic && lives )
		{
			DrawIcons( hud, mount, me );
			DrawHits( hud, mount, me );
			DrawCompass( hud, mount, me );
			DrawGun( hud, mount, me );
			DrawHealth( hud, mount, me );
			DrawRank( hud, mount, me );
			DrawFriend( hud, mount, me );
			if ( ClassicRules && LootOf( me ) is { } loot ) Write( hud, mount, $"Press {Input.GetButtonOrigin( UseKey )?.ToUpperInvariant() ?? "F"} to swap for {loot.Title}", Screen.Width / 2, 345 * Unit, 13 * Unit, Color.White, 0.5f );
		}
		DrawNotes( hud, mount );
		if ( classic && _showsBoard ) DrawBoard( hud, mount, 70 );
		else if ( classic && !lives && Replay.Current is not { IsBusy: true } ) DrawDead( hud, mount );
	}

	void DrawDead( Painter hud, GameMount mount )
	{
		var text = !Waits.TryGetValue( MyId, out int wait ) ? "Press Jump or Attack to respawn" : wait < 0 ? "You're out until the next round" : $"You're back in {Math.Max( 1, wait )}";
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

	void DrawClock( Painter hud, GameMount mount )
	{
		float middle = Screen.Width / 2, y = 458 * Unit;
		if ( HasEnd ) Write( hud, mount, Clock( Ends ), middle, y, 24 * Unit, Ends < 30 ? Gold : Color.White, 0.5f );
		if ( Rules.ScoresTeams )
		{
			float size = 14 * Unit;
			Picture( hud, $"gfx/hud/headicon@{AlliedNation}", new Rect( middle - 78 * Unit, y - 8 * Unit, 16 * Unit, 16 * Unit ), Color.White );
			Write( hud, mount, AlliesScore.ToString(), middle - 40 * Unit, y, size, AlliesColor, 1 );
			Picture( hud, "gfx/hud/headicon@german", new Rect( middle + 62 * Unit, y - 8 * Unit, 16 * Unit, 16 * Unit ), Color.White );
			Write( hud, mount, AxisScore.ToString(), middle + 40 * Unit, y, size, AxisColor, 0 );
			return;
		}
		var sorted = Everyone().OrderByDescending( x => x.Score ).ToArray();
		int own = Array.FindIndex( sorted, x => x.Id == MyId );
		if ( own >= 0 ) Write( hud, mount, $"{sorted[own].Score}  (#{own + 1})", middle, y - 20 * Unit, 14 * Unit, Grey, 0.5f );
	}

	/// <summary>How the flags and bases are, and what there is to do where this player stands.</summary>
	void DrawGoals( Painter hud, GameMount mount )
	{
		var goals = Scene.GetAllComponents<Goal>().OrderBy( x => x.Owner == Team.Axis && Rules is BaseRules ? 1 : 0 ).ThenBy( x => x.GameObject.Name ).ToArray();
		var row = goals.Where( x => x.RowIcon is not null ).ToArray();
		float unit = Unit, size = 28 * unit, step = 38 * unit, left = Screen.Width / 2 - step * row.Length / 2;
		var team = TeamOf( MyId );
		for ( int i = 0; i < row.Length; i++ )
		{
			var place = new Rect( left + i * step + (step - size) / 2, 8 * unit, size, size );
			// Those that somebody is just taking blink
			Picture( hud, row[i].RowIcon, place, Color.White.WithAlpha( row[i].Progress > 0 ? 0.55f + 0.45f * MathF.Sin( RealTime.Now * 9 ) : 1 ) );
			float share = row[i].Condition >= 0 ? row[i].Condition : row[i].Progress;
			if ( row[i].Condition < 0 && share <= 0 ) continue;
			Shade( hud, new Rect( place.Left, place.Bottom + 2 * unit, size, 3 * unit ), Color.Black.WithAlpha( 0.6f ) );
			Shade( hud, new Rect( place.Left, place.Bottom + 2 * unit, size * Math.Clamp( share, 0, 1 ), 3 * unit ), row[i].Condition >= 0 ? Color.Lerp( Color.Red, Color.Green, share ) : row[i].WorkingTeam == (int)Team.Axis ? AxisColor : AlliesColor );
		}
		if ( Me is not { } me || !Sandbox.Npcs.BaseNpc.IsLiveTarget( me.GameObject ) ) return;
		foreach ( var goal in goals )
		{
			var area = goal.AreaOn( Map );
			bool near = area is not null ? area.Holds( me.WorldPosition + Vector3.Up * 8 ) : goal.Reach > 0 && (me.WorldPosition + Vector3.Up * 20).Distance( goal.WorldPosition ) < goal.Reach + 10;
			if ( goal.Progress > 0 && goal.Work is { } work && (goal.Worker == MyId || near && goal.WorkingTeam == (int)team) )
			{
				DrawWork( hud, mount, work, goal.Progress );
				return;
			}
			if ( goal.Progress > 0 && goal.WorkingTeam != 0 && goal.WorkingTeam != (int)team && goal.Owner == team && Rules is HeadquartersRules ) DrawWork( hud, mount, Text( "HQ_LOSING_RADIO" ), 1 - goal.Progress, true );
			if ( !near || goal.Carrier != Guid.Empty || Vehicle.SeatOf( me ).IsValid() || (team == Team.Axis ? goal.AxisHint : goal.AlliesHint) is not { Length: > 0 } hint ) continue;
			Write( hud, mount, hint.Replace( "[{+activate}]", HasKeys ? UseKeyName : Input.GetButtonOrigin( "use" )?.ToUpperInvariant() ?? "E" ), Screen.Width / 2, 345 * unit, 13 * unit, Color.White, 0.5f );
		}
		if ( goals.FirstOrDefault( x => x.Carrier == MyId ) is { } own ) Write( hud, mount, Rules is FlagRules ? Text( $"GMI_CTF_U_R_CARRYING_{(team == Team.Axis ? "AXIS" : "ALLIES")}" ) : Text( "RE_U_R_CARRYING", own.GameObject.Name ), Screen.Width / 2, 60 * unit, 14 * unit, Gold, 0.5f );
	}

	/// <summary>A bar for something that takes a moment.</summary>
	internal static void DrawWork( Painter hud, GameMount mount, string text, float share, bool bad = false )
	{
		float unit = Unit, left = Screen.Width / 2 - 125 * unit, y = (bad ? 402 : 380) * unit;
		Shade( hud, new Rect( left - 2 * unit, y - 2 * unit, 254 * unit, 14 * unit ), Color.Black.WithAlpha( 0.5f ) );
		Shade( hud, new Rect( left, y, 250 * unit * Math.Clamp( share, 0, 1 ), 10 * unit ), bad ? new Color( 0.8f, 0, 0 ) : Color.White );
		Write( hud, mount, text, Screen.Width / 2, y - 10 * unit, 12 * unit, Color.White, 0.5f );
	}

	void DrawNotes( Painter hud, GameMount mount )
	{
		_notes.RemoveAll( x => x.Since > NoteTime );
		float y = 96 * Unit;
		foreach ( var (text, since) in _notes )
		{
			Write( hud, mount, text, Screen.Width / 2, y, 14 * Unit, Color.White.WithAlpha( Math.Clamp( NoteTime - since, 0, 1 ) ), 0.5f );
			y += 17 * Unit;
		}
	}

	/// <summary>Who killed whom, above the compass.</summary>
	void DrawFeed( Painter hud, GameMount mount )
	{
		_feed.RemoveAll( x => x.Since > FeedTime );
		float y = 330 * Unit, size = 12 * Unit;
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
	static bool IsWide( string icon ) => HudPicture.Load( icon ) is { IsValid: true } picture && (picture.Width > picture.Height || Mount?.Guns.Any( x => x.Weapon.KillIcon == icon && x.Weapon.Is( "wideKillIcon" ) ) == true || Mount?.Vehicles.Any( x => new[] { x.MainGun, x.SideGun, x.TopGun }.Any( y => y?.KillIcon == icon && y.Is( "wideKillIcon" ) ) ) == true);

	void DrawCompass( Painter hud, GameMount mount, PlayerController me )
	{
		float unit = Unit, size = 160 * unit;
		var middle = new Vector2( (-25 + 80) * unit, (345 + 80) * unit );
		var whole = new Rect( middle.x - size / 2, middle.y - size / 2, size, size );
		float yaw = me.EyeAngles.yaw;
		Picture( hud, "gfx/hud/hud@compassback", whole, Color.White );
		using ( hud.Scope() )
		{
			hud.Translate( middle );
			hud.Rotate( yaw - 90 );
			Picture( hud, "gfx/hud/hud@compassface", new Rect( -size / 2, -size / 2, size, size ), Color.White );
		}
		Picture( hud, "gfx/hud/hud@compasshighlight", whole, Color.White );
		if ( IsTeams )
			foreach ( var (id, at) in Seen() )
			{
				if ( id == MyId || TeamOf( id ) != TeamOf( MyId ) ) continue;
				var way = Rotation.FromYaw( yaw ).Inverse * (at - me.WorldPosition).WithZ( 0 );
				float far = MathF.Min( 1, way.Length / 2000 ) * 40 * unit;
				if ( way.Length > 1 ) way = way.Normal * far;
				Picture( hud, "gfx/hud/hud@objective_friendly", new Rect( middle.x - way.y - 5 * unit, middle.y - way.x - 5 * unit, 10 * unit, 10 * unit ), Color.White );
			}
		foreach ( var goal in Scene.GetAllComponents<Goal>() )
		{
			if ( goal.IconFor( TeamOf( MyId ) ) is not { } icon ) continue;
			var at = BodyOf( goal.Carrier )?.WorldPosition ?? goal.WorldPosition;
			var way = Rotation.FromYaw( yaw ).Inverse * (at - me.WorldPosition).WithZ( 0 );
			float far = MathF.Min( 1, way.Length / 2000 ) * 54 * unit;
			if ( way.Length > 1 ) way = way.Normal * far;
			Picture( hud, icon, new Rect( middle.x - way.y - 9 * unit, middle.y - way.x - 9 * unit, 18 * unit, 18 * unit ), Color.White );
		}
		Picture( hud, "gfx/hud/hud@compass_arrow", new Rect( middle.x - 20 * unit, middle.y - 30 * unit, 40 * unit, 40 * unit ), Color.White );
		var stance = SoldierMove.Of( me )?.Stance ?? (me.IsDucking ? Stance.Crouched : Stance.Standing);
		Picture( hud, stance switch { Stance.Prone => "gfx/hud/stance_prone", Stance.Crouched => "gfx/hud/stance_crouch", _ => SoldierMove.Of( me ) is { IsSprinting: true } ? "gfx/hud/stance_sprint" : "gfx/hud/stance_stand" }, new Rect( 100 * unit, 434.4f * unit, 40 * unit, 40 * unit ), Color.White );
	}

	/// <summary>Where everyone is, on this computer.</summary>
	IEnumerable<(Guid Id, Vector3 At)> Seen() => Alive( Scene ).Select( x => (IdOf( x ), x.WorldPosition) ).Concat( Scene.GetAllComponents<EnemySoldier>().Where( x => x.Fighter != Guid.Empty ).Select( x => (x.Fighter, x.WorldPosition) ) );

	/// <summary>Places that count from the right edge, whatever the screen's shape is.</summary>
	static float FromRight( float x ) => Screen.Width - (ScreenWidth - x) * Unit;

	void DrawGun( Painter hud, GameMount mount, PlayerController me )
	{
		if ( BagOf( me )?.ActiveItem is not Held { Kind: { } kind } held ) return;
		float unit = Unit;
		Picture( hud, "gfx/hud/hud@weaponnameback", new Rect( FromRight( 242.5f ), 431 * unit, 320 * unit, 20 * unit ), Color.White );
		Picture( hud, "gfx/hud/hud@ammocounterback", new Rect( FromRight( 557.5f ), 421.6f * unit, 80 * unit, 40 * unit ), Color.White );
		if ( kind.Weapon["modeIcon"] is { } mode ) Picture( hud, mode, new Rect( FromRight( 537.5f ), 430.4f * unit, 20 * unit, 20 * unit ), Color.White );
		Write( hud, mount, kind.Title, FromRight( 533 ), 441 * unit, 15 * unit, Color.White, 1 );
		if ( kind.Weapon.IsSpotter ) return;
		var text = held is Gun { Kind.Weapon.IsFlamethrower: true } tank ? tank.Clip1.ToString() : held is Gun gun ? $"{gun.Clip1} / {SpareAmmo( me, held )}" : SpareAmmo( me, held ).ToString();
		Write( hud, mount, text, FromRight( 597.5f ), 441 * unit, 16 * unit, Color.White, 0.5f );
	}

	static void DrawHealth( Painter hud, GameMount mount, PlayerController me )
	{
		if ( PlayerHealth.Of( me ) is not { Most: > 0 } health ) return;
		float unit = Unit, share = Math.Clamp( health.Now / health.Most, 0, 1 );
		Picture( hud, "gfx/hud/hud@health_back", new Rect( FromRight( 501 ), 460 * unit, 130 * unit, 12 * unit ), Color.White );
		Picture( hud, "gfx/hud/hud@health_bar", new Rect( FromRight( 502 ), 461 * unit, 128 * share * unit, 10 * unit ), Color.Lerp( new( 0.8f, 0.05f, 0 ), new( 0.7f, 0.4f, 0 ), share ) );
		Picture( hud, "gfx/hud/hud@health_cross", new Rect( FromRight( 488 ), 460 * unit, 12 * unit, 12 * unit ), Color.White );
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
			Picture( hud, "gfx/hud/hit_direction", new Rect( -64 * Unit, -160 * Unit, 128 * Unit, 64 * Unit ), Color.White.WithAlpha( MathF.Min( 1, (1 - since / HitTime) * 2 ) ) );
		}
	}

	bool IsInView( Vector3 at, GameObject whose, PlayerController me ) => !Scene.Trace.Ray( Scene.Camera.WorldPosition, at ).IgnoreGameObjectHierarchy( me.GameObject ).IgnoreGameObjectHierarchy( whose ).WithoutTags( "trigger", "playerclip", "playercontroller", "projectile" ).Run().Hit;

	/// <summary>The flag of their country floats over everyone on the same side.</summary>
	void DrawIcons( Painter hud, GameMount mount, PlayerController me )
	{
		if ( !IsTeams ) return;
		var own = TeamOf( MyId );
		var eye = Scene.Camera.WorldPosition;
		foreach ( var (thing, id, at) in Alive( Scene ).Select( x => (x.GameObject, IdOf( x ), x.WorldPosition + Vector3.Up * (x.CurrentHeight + 14)) ).Concat( Scene.GetAllComponents<EnemySoldier>().Select( x => (x.GameObject, x.Fighter, x.WorldPosition + Vector3.Up * 86) ) ) )
		{
			if ( id == MyId || id == Guid.Empty || TeamOf( id ) != own || at.Distance( eye ) is var far && far > IconReach || Vector3.Dot( at - eye, Scene.Camera.WorldRotation.Forward ) < 10 || !IsInView( at, thing, me ) ) continue;
			var spot = Scene.Camera.PointToScreenPixels( at );
			float size = Math.Clamp( 5000 / far, 7, 22 ) * Unit;
			Picture( hud, $"gfx/hud/headicon@{NationOf( own )}", new Rect( spot.x - size / 2, spot.y - size / 2, size, size ), Color.White );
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
