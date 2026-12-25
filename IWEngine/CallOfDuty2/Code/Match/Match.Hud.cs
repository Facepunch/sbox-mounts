using Sandbox.UI;

namespace CallOfDuty2;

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
	static string ModeTitle( bool teams ) => teams ? "Team Deathmatch" : "Deathmatch";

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
			var text = IsTeams ? (Team)WinnerTeam switch { Team.Allies => Words( "MP_ALLIES_WIN", "Allies Win!" ), Team.Axis => Words( "MP_AXIS_WIN", "Axis Win!" ), _ => Words( "MP_THE_GAME_IS_A_TIE", "The game is a tie!" ) }
				: Winner == Guid.Empty ? Words( "MP_THE_GAME_IS_A_TIE", "The game is a tie!" ) : $"{NameOf( Winner )} Wins!";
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

	/// <summary>The time and the scores are in the upper left corner.</summary>
	void DrawClock( Painter hud, GameMount mount )
	{
		if ( HasEnd ) Write( hud, mount, Clock( Ends ), 8 * Unit, 14 * Unit, 24 * Unit, Color.White, 0 );
		if ( !IsTeams )
		{
			DrawScore( hud, mount, 28, NationOf( MyId ), Scores.GetValueOrDefault( MyId ) );
			return;
		}
		// The side that leads comes first
		bool axis = AxisScore > AlliesScore;
		DrawScore( hud, mount, axis ? 50 : 28, AlliedNation, AlliesScore );
		DrawScore( hud, mount, axis ? 28 : 50, "german", AxisScore );
	}

	void DrawScore( Painter hud, GameMount mount, float y, string nation, int score )
	{
		Picture( hud, $"hudicon_{nation}", new Rect( 6 * Unit, y * Unit, 24 * Unit, 24 * Unit ), Color.White );
		Write( hud, mount, $"{score}/{Limit}", 36 * Unit, (y + 11) * Unit, 24 * Unit, Color.White, 0 );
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
	static bool IsWide( string icon ) => HudPicture.Load( icon ) is { IsValid: true } picture && (picture.Width > picture.Height || Mount?.Guns.Any( x => x.Weapon.KillIcon == icon && x.Weapon.Is( "wideKillIcon" ) ) == true);

	void DrawCompass( Painter hud, GameMount mount, PlayerController me )
	{
		float unit = Unit, size = 160 * unit;
		var middle = new Vector2( (-20 + 80) * unit, (340 + 80) * unit );
		var whole = new Rect( middle.x - size / 2, middle.y - size / 2, size, size );
		float yaw = me.EyeAngles.yaw;
		Picture( hud, "gfx/hud/hud@compassback", whole, Color.White );
		using ( hud.Scope() )
		{
			hud.Translate( middle );
			hud.Rotate( yaw - (Map?.Facts?.North ?? 90) );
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
				Picture( hud, $"headicon_{NationOf( TeamOf( id ) )}", new Rect( middle.x - way.y - 5 * unit, middle.y - way.x - 5 * unit, 10 * unit, 10 * unit ), Color.White );
			}
		Picture( hud, "gfx/hud/hud@compass_arrow", new Rect( middle.x - 20 * unit, middle.y - 30 * unit, 40 * unit, 40 * unit ), Color.White );
		var stance = SoldierMove.Of( me )?.Stance ?? (me.IsDucking ? Stance.Crouched : Stance.Standing);
		Picture( hud, stance switch { Stance.Prone => "stance_prone", Stance.Crouched => "stance_crouch", _ => "stance_stand" }, new Rect( 100 * unit, 410 * unit, 60 * unit, 60 * unit ), Color.White );
	}

	/// <summary>Where everyone is, on this computer.</summary>
	IEnumerable<(Guid Id, Vector3 At)> Seen() => Alive( Scene ).Select( x => (IdOf( x ), x.WorldPosition) ).Concat( Scene.GetAllComponents<EnemySoldier>().Where( x => x.Fighter != Guid.Empty ).Select( x => (x.Fighter, x.WorldPosition) ) );

	/// <summary>Places that count from the right edge, whatever the screen's shape is.</summary>
	static float FromRight( float x ) => Screen.Width - (ScreenWidth - x) * Unit;

	void DrawGun( Painter hud, GameMount mount, PlayerController me )
	{
		if ( BagOf( me )?.ActiveItem is not Held { Kind: { } kind } held ) return;
		float unit = Unit;
		DrawThrown( hud, mount, me, false, 406 );
		DrawThrown( hud, mount, me, true, 366 );
		if ( kind.Weapon.IsBinoculars ) return;
		Picture( hud, "gfx/hud/hud@ammocounterback", new Rect( FromRight( 540 ), 430 * unit, 100 * unit, 50 * unit ), Color.White );
		if ( kind.Weapon["modeIcon"] is { } mode ) Picture( hud, mode, new Rect( FromRight( 525 ), 445 * unit, 20 * unit, 20 * unit ), Color.White );
		Write( hud, mount, kind.Title, FromRight( 520 ), 456 * unit, 17 * unit, Color.White, 1 );
		var text = held is Gun gun ? $"{gun.Clip1} / {SpareAmmo( me, held )}" : SpareAmmo( me, held ).ToString();
		Write( hud, mount, text, FromRight( 590 ), 456 * unit, 20 * unit, Color.White, 0.5f );
	}

	/// <summary>How many grenades of a kind are left, with the key that throws them.</summary>
	static void DrawThrown( Painter hud, GameMount mount, PlayerController me, bool smoke, float y )
	{
		if ( BagOf( me )?.Items.OfType<Throwable>().FirstOrDefault( x => x.Kind?.Weapon.IsSmoke == smoke ) is not { Kind: { } kind } thrown || SpareAmmo( me, thrown ) is var left && left <= 0 ) return;
		float unit = Unit;
		if ( kind.Weapon["hudIcon"] is { } icon ) Picture( hud, icon, new Rect( FromRight( 570 ), y * unit, 20 * unit, 20 * unit ), Color.White );
		Write( hud, mount, left.ToString(), FromRight( 567 ), (y + 11) * unit, 20 * unit, Color.White, 1 );
		if ( HasKeys ) Write( hud, mount, smoke ? SmokeKey : FragKey, FromRight( 594 ), (y + 12) * unit, 13 * unit, Grey, 0 );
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
			Picture( hud, "hud_grenadepointer", new Rect( -12.5f * unit, -(GrenadeOffset + 25) * unit, 25 * unit, 12 * unit ), color );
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
			Picture( hud, $"headicon_{NationOf( own )}", new Rect( spot.x - size / 2, spot.y - size / 2, size, size ), Color.White );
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
