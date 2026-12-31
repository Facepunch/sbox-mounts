using Sandbox.UI;

namespace WorldAtWar;

// What this player sees of it, laid out like in the game's own scripts
public sealed partial class ZombiesMode
{
	/// <summary>Sizes and places are for a screen this high, and count from the edges.</summary>
	const float ScreenHeight = 720;
	const float EdgeX = 40, EdgeY = 28, SandboxEdge = 127;
	const float ChalkSize = 96, PerkSize = 36, PerkGap = 8, PerkTop = 140, PowerSize = 48;
	const float ScoreBottom = 145, ScoreHeight = 30, ScoreWidth = 150;
	const float NameTime = 2, NameFade = 0.5f, FloatTime = 0.9f, FloatWay = 110;
	const float IntroFade = 1, IntroStay = 3, IntroFall = 2, PulseTime = 0.5f;
	/// <summary>The last round that is drawn as tally marks.</summary>
	const int LastTally = 10, MarksPerTally = 5;

	/// <summary>The game's red for chalk and blood.</summary>
	static Color Blood => new( 0.42f, 0, 0 );
	static Color Smear => new( 0.33f, 0, 0 );
	static Color KeyColor => new( 1, 0.85f, 0.2f );

	sealed class Floater
	{
		public int Amount;
		public float Slope, Way;
		public TimeSince Since = 0;
	}

	readonly List<Floater> _floaters = [];
	int? _points;
	(RoundPhase Phase, int Round) _seen;
	TimeSince _sinceSeen = 0, _sinceName = 100;
	Held _named;
	float _hurt;

	void Draw()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		bool classic = ClassicHud && Phase != RoundPhase.Off;
		HideSandbox( classic || IsInLobby || _hidesForMap );
		if ( IsPlaying ) _lasted = SinceBegin;
		if ( _seen != (Phase, Round) )
		{
			_seen = (Phase, Round);
			_sinceSeen = 0;
		}
		if ( IsInLobby || Mount is not { IsMounted: true } mount || !Scene.Camera.IsValid() ) return;
		var me = Me;
		var owned = me.IsValid() ? (Perk)Owned.GetValueOrDefault( IdOf( me ) ) : Perk.None;
		if ( Phase == RoundPhase.Off && owned == Perk.None && !(me.IsValid() && ShopOf( me ) is { IsHidden: false }) )
		{
			_points = null;
			_floaters.Clear();
			return;
		}
		using var hud = Scene.Camera.BeginHud();
		float unit = Screen.Height / ScreenHeight, left = EdgeX * unit, right = Screen.Width - left, bottom = Screen.Height - (classic ? EdgeY : SandboxEdge) * unit;
		if ( IsMenuOpen )
		{
			DrawMenu( hud, mount, unit );
			return;
		}
		if ( _sight.Redness > 0 ) Shade( hud, new Rect( 0, 0, Screen.Width, Screen.Height ), new Color( 0.75f, 0, 0 ).WithAlpha( _sight.Redness * 0.5f ) );
		if ( classic && me.IsValid() ) DrawWounds( hud, mount, me );
		if ( Phase != RoundPhase.Off ) DrawRound( hud, mount, left, bottom, unit );

		float x = left + 10 * unit;
		foreach ( var perk in Perks.All )
		{
			if ( !owned.HasFlag( perk ) ) continue;
			Picture( hud, mount, Perks.Icon( perk ), new Rect( x, bottom - PerkTop * unit, PerkSize * unit, PerkSize * unit ), Color.White );
			x += (PerkSize + PerkGap) * unit;
		}
		if ( Phase == RoundPhase.Off && me.IsValid() ) DrawHint( hud, mount, me, unit );
		if ( Phase == RoundPhase.Off ) return;

		if ( Phase == RoundPhase.Over )
		{
			int survived = Math.Max( 0, Round - 1 );
			Write( hud, mount, "GAME OVER", Screen.Width / 2, Screen.Height * 0.32f, 72 * unit, Color.White, 0.5f );
			Write( hud, mount, $"You Survived {survived} Round{(survived == 1 ? "" : "s")}", Screen.Width / 2, Screen.Height * 0.32f + 58 * unit, 40 * unit, Color.White, 0.5f );
			if ( classic ) DrawBoard( hud, mount, BoardOverTop, unit );
			return;
		}
		if ( me.IsValid() ) DrawPoints( hud, mount, me, right, bottom, unit );
		DrawPowers( hud, mount, bottom, unit );
		DrawClock( hud, mount, unit );
		if ( classic && me.IsValid() ) DrawDowns( hud, mount, me, unit );
		if ( classic && _showsBoard ) DrawBoard( hud, mount, BoardTop, unit );
		if ( !classic || !me.IsValid() || !Sandbox.Npcs.BaseNpc.IsLiveTarget( me.GameObject ) ) return;
		if ( IsOut( me ) ) return;
		DrawGun( hud, mount, me, right, bottom, unit );
		if ( _helping is null && FindFallen( me ) is null ) DrawHint( hud, mount, me, unit );
	}

	/// <summary>Sandbox draws its health, ammo, weapon list and hints on one panel, and who killed what on another.</summary>
	void HideSandbox( bool hide )
	{
		if ( hide == _hides && !hide ) return;
		_hides = hide;
		foreach ( var layer in Scene.GetAllComponents<PanelComponent>() )
			if ( layer.GetType().Name is "HudLayer" or "Feed" && layer.Panel is { } panel ) panel.Style.Display = hide ? DisplayMode.None : null;
		// It also draws a red arc towards whoever hurt someone. The game has its own
		if ( Me is { } me && me.GameObject.Components.GetAll( FindMode.EverythingInSelf ).FirstOrDefault( x => x.GetType().Name == "PlayerDamageIndicators" ) is { } arc && arc.Enabled == hide ) arc.Enabled = !hide;
	}

	bool _hides;

	/// <summary>What the game's own script does with the red edges: how low health has to be, and how long a beat takes.</summary>
	const float WoundedAt = 0.55f, BeatTime = 0.8f;
	/// <summary>How the engine shows where a hit came from, on a screen that is 480 high.</summary>
	const float HitTime = 2, HitWide = 128, HitHigh = 64, HitAway = 128, HitScreen = 480;

	/// <summary>Where hits came from, and when.</summary>
	readonly List<(Vector3 From, RealTimeSince Since)> _hits = [];
	RealTimeSince _beat = 0;

	/// <summary>The edges of the screen turn to blood and beat for as long as someone is badly hurt, and a smear points at whoever did it.</summary>
	void DrawWounds( Painter hud, GameMount mount, PlayerController me )
	{
		float share = PlayerHealth.Of( me ) is { } health && health.Most > 0 ? health.Now / health.Most : 1;
		bool bad = share > 0 && share <= WoundedAt;
		if ( bad && _hurt < 0.01f ) _beat = 0;
		_hurt = _hurt.Approach( bad ? 1 : 0, RealTime.Delta / (bad ? BeatTime * 0.1f : 0.5f) );
		if ( _hurt > 0 ) Redden( hud, mount, _hurt * Beat( _beat % BeatTime / BeatTime ) );

		_hits.RemoveAll( x => x.Since > HitTime );
		float unit = Screen.Height / HitScreen;
		foreach ( var (from, since) in _hits )
		{
			var way = me.EyeAngles.WithPitch( 0 ).ToRotation().Inverse * (from - me.EyeTransform.Position).WithZ( 0 );
			using var _ = hud.Scope();
			hud.Translate( Screen.Size / 2 );
			hud.Rotate( MathF.Atan2( -way.y, way.x ).RadianToDegree() );
			Picture( hud, mount, "hit_direction", new Rect( -HitWide / 2 * unit, -(HitAway + HitHigh / 2) * unit, HitWide * unit, HitHigh * unit ), Color.White.WithAlpha( MathF.Min( 1, (1 - since / HitTime) * 2 ) ) );
		}
	}

	/// <summary>One beat: up at once, there for a moment, then down in two steps.</summary>
	static float Beat( float at ) => at switch
	{
		< 0.1f => MathX.Lerp( 0.77f, 1, at / 0.1f ),
		< 0.38f => 1,
		< 0.57f => MathX.Lerp( 1, 0.89f, (at - 0.38f) / 0.19f ),
		< 0.87f => MathX.Lerp( 0.89f, 0.77f, (at - 0.57f) / 0.3f ),
		_ => 0.77f
	};

	/// <summary>Tell someone where a hit came from.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowHit( PlayerController player, Vector3 from )
	{
		if ( Current is { } mode && mode.Me == player && player.IsValid() ) mode._hits.Add( (from, 0) );
	}

	/// <summary>The game's own picture of blood at the edges of the screen.</summary>
	static void Redden( Painter hud, GameMount mount, float amount ) => Picture( hud, mount, "overlay_low_health", new Rect( 0, 0, Screen.Width, Screen.Height ), Color.White.WithAlpha( amount ) );

	void DrawPoints( Painter hud, GameMount mount, PlayerController me, float right, float bottom, float unit )
	{
		int points = Points.GetValueOrDefault( IdOf( me ) );
		if ( _points is { } before && before != points ) _floaters.Add( new() { Amount = points - before, Slope = Game.Random.Float( -1, 1 ), Way = Game.Random.Float( 0.6f, 1 ) } );
		_points = points;

		float middle = bottom - (ScoreBottom - ScoreHeight / 2) * unit, width = (ScoreWidth + 30) * unit;
		Picture( hud, mount, "scorebar_zom_1", new Rect( right - width, middle - ScoreHeight / 2 * unit, width, ScoreHeight * unit ), Smear, true );
		Write( hud, mount, points.ToString(), right - 14 * unit, middle, 34 * unit, Color.White, 1 );

		_floaters.RemoveAll( x => x.Since > FloatTime );
		foreach ( var floater in _floaters )
		{
			float done = floater.Since / FloatTime, way = MathF.Sqrt( done ) * FloatWay * floater.Way;
			var color = (floater.Amount > 0 ? KeyColor : new Color( 0.75f, 0.05f, 0.03f )).WithAlpha( MathF.Min( 1, (1 - done) * 2 ) );
			Write( hud, mount, $"{(floater.Amount > 0 ? "+" : "")}{floater.Amount}", right - (90 + way) * unit, middle + floater.Slope * way * 0.35f * unit, 26 * unit, color, 1 );
		}
	}

	void DrawPowers( Painter hud, GameMount mount, float bottom, float unit )
	{
		var powers = new List<(string Icon, float Left)>();
		if ( InstaKill ) powers.Add( ("specialty_instakill_zombies", InstaKillEnds) );
		if ( DoublePoints ) powers.Add( ("specialty_doublepoints_zombies", DoublePointsEnds) );
		float x = Screen.Width / 2 - (powers.Count * (PowerSize + PerkGap) - PerkGap) / 2 * unit;
		foreach ( var (icon, time) in powers )
		{
			// Blinks when it's almost over
			if ( time > 6 || time * 3 % 1 > 0.4f ) Picture( hud, mount, icon, new Rect( x, bottom - (PowerSize + 10) * unit, PowerSize * unit, PowerSize * unit ), Color.White );
			x += (PowerSize + PerkGap) * unit;
		}
	}

	void DrawGun( Painter hud, GameMount mount, PlayerController me, float right, float bottom, float unit )
	{
		var item = BagOf( me )?.ActiveItem as Held;
		if ( item != _named )
		{
			_named = item;
			_sinceName = 0;
		}
		float middle = bottom - 40 * unit;
		float seen = Math.Clamp( (NameTime + NameFade - _sinceName) / NameFade, 0, 1 );
		if ( seen > 0 && item.IsValid() ) Write( hud, mount, item.DisplayName, right, middle - 34 * unit, 26 * unit, Color.White.WithAlpha( seen ), 1 );
		DrawGear( hud, mount, me, right, bottom, unit );
		if ( item is not Gun gun ) return;
		// Beats when the magazine is almost empty
		bool low = gun.HasClip && gun.Clip1 <= gun.ClipMaxSize / 4;
		if ( gun.HasClip ) Write( hud, mount, $"{gun.Clip1} / {SpareAmmo( me, gun )}", right, middle, 36 * unit, Color.White.WithAlpha( low ? 0.65f + 0.35f * MathF.Sin( RealTime.Now * 6 ) : 1 ), 1 );
	}

	const float GearSize = 26;

	/// <summary>One picture for each grenade that is left, under the ammo.</summary>
	void DrawGear( Painter hud, GameMount mount, PlayerController me, float right, float bottom, float unit )
	{
		float x = right;
		foreach ( var item in BagOf( me )?.Items.OfType<Throwable>().OrderBy( x => x.GunName ).ToArray() ?? [] )
		{
			int count = SpareAmmo( me, item );
			for ( int i = 0; i < count; i++ )
			{
				x -= GearSize * 0.8f * unit;
				if ( item.DisplayIcon is { IsValid: true } icon ) hud.Texture( icon, new Rect( x, bottom - GearSize * unit, GearSize * unit, GearSize * unit ), Color.White );
			}
			if ( count > 0 ) x -= 12 * unit;
		}
	}

	/// <summary>What the player can buy here, and what to press for it.</summary>
	void DrawHint( Painter hud, GameMount mount, PlayerController me, float unit )
	{
		float y = Screen.Height * 0.64f;
		if ( ShopOf( me ) is { IsHidden: false } machine )
		{
			if ( machine.Offer( me ) is not { } offer ) return;
			if ( offer.Problem is { } problem && problem != NoMoney )
			{
				Write( hud, mount, problem, Screen.Width / 2, y, 28 * unit, Color.White, 0.5f );
				return;
			}
			Press( hud, mount, ClassicRules ? UseKey : "use", $" {machine.Verb} {offer.Title}{(CostNow( offer.Cost ) > 0 ? $" [Cost: {CostNow( offer.Cost )}]" : "")}", y, unit, machine.Press );
		}
		else if ( BagOf( me )?.ActiveItem is Gun { IsReloading: false, HasClip: true } gun && gun.Clip1 <= gun.ClipMaxSize / 4 )
		{
			if ( SpareAmmo( me, gun ) > 0 ) Press( hud, mount, "reload", " to reload", y, unit );
			else if ( gun.Clip1 == 0 ) Write( hud, mount, "No Ammo", Screen.Width / 2, y, 28 * unit, new Color( 0.9f, 0.15f, 0.1f ), 0.5f );
		}
	}

	void Press( Painter hud, GameMount mount, string action, string then, float y, float unit, string first = "Press " )
	{
		var key = Input.GetButtonOrigin( action )?.ToUpperInvariant() ?? "?";
		float size = 28 * unit, x = Screen.Width / 2 - Measure( mount, first + key + then, size ) / 2;
		foreach ( var (text, color) in new[] { (first, Color.White), (key, KeyColor), (then, Color.White) } )
		{
			Write( hud, mount, text, x, y, size, color, 0 );
			x += Measure( mount, text, size );
		}
	}

	void DrawRound( Painter hud, GameMount mount, float left, float bottom, float unit )
	{
		var corner = new Vector2( left, bottom - ChalkSize * unit );
		if ( Phase == RoundPhase.Break && Round == Math.Max( 1, FirstRound ) && _sinceSeen < IntroFade + IntroStay + IntroFall )
		{
			// The first round comes up in the middle, and falls into its corner
			float fall = Math.Clamp( (_sinceSeen - IntroFade - IntroStay) / IntroFall, 0, 1 ), text = MathF.Min( 1, _sinceSeen * 2 ) * (1 - Math.Clamp( fall * 2, 0, 1 ));
			var color = Color.Lerp( Color.White, Blood, Math.Clamp( _sinceSeen / IntroFade - 0.5f, 0, 1 ) );
			var start = new Vector2( (Screen.Width - TallyWidth( mount ) * unit) / 2, Screen.Height * 0.36f );
			if ( text > 0 ) Write( hud, mount, "Round", Screen.Width / 2, start.y - 34 * unit, 80 * unit, color.WithAlpha( text ), 0.5f );
			Tally( hud, mount, Round, Vector2.Lerp( start, corner, fall * fall * (3 - 2 * fall) ), unit, color.WithAlpha( MathF.Min( 1, _sinceSeen * 2 ) ) );
			return;
		}
		// Chalk flashes white while the next round is coming, and the number changes in between
		if ( Phase == RoundPhase.Break && Round > Math.Max( 1, FirstRound ) )
		{
			float beat = _sinceSeen / PulseTime / 2;
			bool old = beat < 3;
			var color = Color.Lerp( Blood, Color.White, 0.5f - 0.5f * MathF.Cos( beat * MathF.Tau ) );
			float seen = beat < 2.5f ? 1 : beat < 3 ? (3 - beat) * 2 : MathF.Min( 1, (beat - 3) * 2 );
			Tally( hud, mount, old ? Round - 1 : Round, corner, unit, (beat < 6 ? color : Blood).WithAlpha( seen ) );
			return;
		}
		Tally( hud, mount, Round, corner, unit, Blood );
	}

	float TallyWidth( GameMount mount ) => Round > LastTally ? Measure( mount, Round.ToString(), 120 ) : (Round > MarksPerTally ? 2.05f : 1) * ChalkSize;

	void Tally( Painter hud, GameMount mount, int round, Vector2 at, float unit, Color color )
	{
		if ( round > LastTally )
		{
			Write( hud, mount, round.ToString(), at.x, at.y + ChalkSize / 2 * unit, 120 * unit, color, 0 );
			return;
		}
		for ( int left = round; left > 0; left -= MarksPerTally )
		{
			Picture( hud, mount, $"hud_chalk_{Math.Min( left, MarksPerTally )}", new Rect( at.x, at.y, ChalkSize * unit, ChalkSize * unit ), color );
			at.x += ChalkSize * 1.05f * unit;
		}
	}

	static float Measure( GameMount mount, string text, float size ) => mount.Font?.Measure( text, size ) ?? text.Sum( WidthOf ) * size;

	/// <param name="middle">Where the middle of the line is.</param>
	/// <param name="align">0 starts at the place, 1 ends there and 0.5 is around it.</param>
	static void Write( Painter hud, GameMount mount, string text, float x, float middle, float size, Color color, float align )
	{
		x -= Measure( mount, text, size ) * align;
		float shadow = MathF.Max( 1, size / 24 );
		if ( mount.Font is { } font )
		{
			font.Write( hud, text, x + shadow, middle - size / 2 + shadow, size, Color.Black.WithAlpha( color.a * 0.75f ) );
			font.Write( hud, text, x, middle - size / 2, size, color );
			return;
		}
		// Text that doesn't fit its box isn't shown at all
		foreach ( var (away, tint) in new[] { (shadow, Color.Black.WithAlpha( color.a * 0.75f )), (0, color) } )
		{
			hud.TextStyle = new TextStyle( "Poppins", size * 0.75f ) { FontWeight = 700, Color = tint, Alignment = TextFlag.LeftCenter | TextFlag.SingleLine };
			hud.Text( text, new Rect( x + away, middle - size + away, Screen.Width, size * 2 ) );
		}
	}

	/// <summary>About how wide a letter is for its height.</summary>
	static float WidthOf( char letter ) => letter switch { ' ' => 0.2f, 'i' or 'l' or 'I' or '.' or ',' or ':' or '\'' or '/' => 0.24f, 'm' or 'w' or 'M' or 'W' => 0.7f, 'f' or 't' or 'r' or 'j' or '-' or '[' or ']' => 0.32f, >= 'A' and <= 'Z' => 0.55f, _ => 0.47f };

	/// <param name="mirrored">Left becomes right.</param>
	static void Picture( Painter hud, GameMount mount, string name, Rect rect, Color tint, bool mirrored = false )
	{
		if ( Texture.Load( HudPicture.UrlOf( mount, name ) ) is not { IsValid: true } texture ) return;
		if ( !mirrored )
		{
			hud.Texture( texture, rect, tint );
			return;
		}
		var before = hud.Transform;
		hud.Transform = Matrix.CreateScale( new Vector3( -1, 1, 1 ) ) * Matrix.CreateTranslation( new Vector3( rect.Left + rect.Right, 0, 0 ) ) * before;
		hud.Texture( texture, rect, tint );
		hud.Transform = before;
	}
}
