using static IWEngine.HudBrush;

namespace IWEngine.ModernWarfare2;

// What killing several in one life is good for. Everyone picks three rewards, and keeps what they earned until it's used
public sealed partial class Match
{
	[Title( "Killstreaks" ), Group( "Modern Warfare 2" ), Order( -4 )]
	[ConVar( "mw2.killstreaks", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In matches, killing several without dying brings the three rewards that everyone picks in the menu. The key 4 uses the last one." )]
	public static bool HasStreaks { get; set; } = true;

	const string SupportKey = "Slot4";
	/// <summary>Goes behind the name of what came out of a crate. Its kills don't count for the next reward.</summary>
	const char FromCrate = '*';
	const float EmpWait = 5, EmpTime = 60, NukeTime = 10, NukeDeath = 1.5f, StreakGap = 5;
	const int MostSupport = 12;

	/// <summary>What someone can call for, the last one first, with a plus between. It stays with them when they die.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, string> Support { get; set; } = new();
	/// <summary>Who switched off everything electric of their enemies, and for how long.</summary>
	[Sync( SyncFlags.FromHost )] Guid EmpBy { get; set; }
	[Sync( SyncFlags.FromHost )] TimeUntil EmpEnds { get; set; }
	/// <summary>Whose bomb ends everything, and when.</summary>
	[Sync( SyncFlags.FromHost )] Guid NukeBy { get; set; }
	[Sync( SyncFlags.FromHost )] TimeUntil NukeFalls { get; set; }

	readonly Dictionary<Guid, int> _streaks = [];
	/// <summary>What those who aren't players picked, and when they use what they have.</summary>
	readonly Dictionary<Guid, string[]> _botStreaks = [];
	readonly Dictionary<Guid, TimeUntil> _botCalls = [];
	TimeUntil _strikeOver = 0;
	TimeUntil? _empFires;
	Guid _empFrom;
	bool _nukeDone;
	int _nukeBeeps;

	string[] SupportOf( Guid who ) => Support.GetValueOrDefault( who ) is { Length: > 0 } text ? text.Split( '+' ) : [];
	static string Bare( string id ) => id?.TrimEnd( FromCrate );
	static string TitleOfSupport( string id ) => Streak.Get( id )?.Title ?? Words( "KILLSTREAKS_SENTRY", "Sentry Gun" );
	/// <summary>Whether two people don't fight for the same side.</summary>
	/// <summary>Whether a thing belongs to someone that this player fights.</summary>
	internal bool IsFoe( GameObject thing ) => thing.IsValid() && FighterOf( thing ) is var id && id != Guid.Empty && AreFoes( id, MyId );
	internal bool AreFoes( Guid one, Guid other ) => one != other && (!IsTeams || TeamOf( one ) != TeamOf( other ));
	/// <summary>Someone whose radar, sights and helicopters don't work right now.</summary>
	internal bool IsEmped( Guid who ) => EmpBy != Guid.Empty && EmpEnds > 0 && AreFoes( who, EmpBy );
	bool IsNuked => NukeBy != Guid.Empty;

	void ForgetStreaks()
	{
		_streaks.Clear();
		_botCalls.Clear();
		_botStreaks.Clear();
		Support.Clear();
		_strikeOver = 0;
		_empFires = null;
		(EmpBy, NukeBy, _nukeDone) = (Guid.Empty, Guid.Empty, false);
		foreach ( var craft in Scene.GetAllComponents<SupportCraft>().ToArray() ) craft.GameObject.Destroy();
		foreach ( var crate in Scene.GetAllComponents<SupplyCrate>().ToArray() ) crate.GameObject.Destroy();
		foreach ( var missile in Scene.GetAllComponents<RemoteMissile>().ToArray() ) missile.GameObject.Destroy();
	}

	/// <summary>One more kill in this life.</summary>
	void AddToStreak( Guid who, GameObject weapon )
	{
		// Someone who was called in for a kill in an earlier life doesn't help in this one
		if ( BodyOf( who, true ) is null || weapon.IsValid() && weapon.GetComponent<SupportFire>() is { } support && support.Life != Deaths.GetValueOrDefault( who ) ) return;
		int streak = _streaks[who] = _streaks.GetValueOrDefault( who ) + 1;
		if ( streak >= 5 && streak % 5 == 0 ) TellStreak( who, streak );
		if ( !HasStreaks || Kits.GetValueOrDefault( who ) is not { } text ) return;
		int less = Has( who, Perks.Hardline ) ? 1 : 0;
		var picked = Kit.Read( text ).StreakList;
		foreach ( var id in picked ) if ( Streak.Get( id ) is { } reward && reward.Kills - less == streak ) Earn( who, id, streak );
		JudgeStreak( who, streak, picked );
	}

	void Earn( Guid who, string id, int streak )
	{
		if ( SupportOf( who ).Length >= MostSupport ) return;
		Support[who] = string.Join( '+', [id, .. SupportOf( who )] );
		if ( Bots.ContainsKey( who ) ) _botCalls[who] = Game.Random.Float( 1, 5 );
		else TellEarned( who, Bare( id ), streak );
	}

	/// <summary>Someone took this out of a crate.</summary>
	internal void Find( Guid who, string id ) => Earn( who, id + FromCrate, 0 );

	void TendStreaks()
	{
		foreach ( var (who, when) in _botCalls.ToArray() )
		{
			if ( !when ) continue;
			_botCalls.Remove( who );
			if ( SupportOf( who ).FirstOrDefault() is not { } id || BodyOf( who, true ) is not { } body ) continue;
			var prey = PreyOf( who, Vector3.Zero, float.MaxValue, 0 ).ToArray();
			// Where most of them are, except for what has to be picked up
			var at = Bare( id ) is Streak.Airdrop or Streak.MegaAirdrop or Streak.Sentry or SentryItem || prey.Length == 0 ? body.WorldPosition : prey.MaxBy( x => prey.Count( y => y.At.Distance( x.At ) < 700 ) + Game.Random.Float( 0.9f ) ).At;
			if ( !CallIn( who, id, at, Game.Random.Float( 360 ) ) || SupportOf( who ).Length > 0 ) _botCalls[who] = 8;
		}
		foreach ( var craft in Scene.GetAllComponents<SupportCraft>().ToArray() ) if ( !Teams.ContainsKey( craft.Owner ) ) craft.Leave();
		if ( EmpBy != Guid.Empty && EmpEnds <= 0 ) EmpBy = Guid.Empty;
		if ( _empFires is { } fires && fires ) Blackout();
		if ( IsNuked && !_nukeDone && NukeFalls <= -NukeDeath ) Obliterate();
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

		// Nothing that aims by itself finds those with cold blood
		bool isPrey( Guid id, Vector3 at ) => AreFoes( id, who ) && (reach == float.MaxValue || at.Distance( from ) < reach && !Has( id, Perks.ColdBlooded ));
	}

	internal bool HasFriendsAt( Guid who, Vector3 at, float reach ) => Places().Any( x => !AreFoes( x.Id, who ) && x.At.Distance( at ) < reach );
	internal void MarkCraft( GameObject attacker, bool kills )
	{
		if ( PlayerFrom( attacker ) is { } player ) ShowMark( player, false, kills );
	}

	// Calling for it

	/// <summary>Why someone can't have something now, or null when they can.</summary>
	string RefusalOf( Guid who, string id )
	{
		if ( IsNuked ) return "";
		if ( IsOut( who ) ) return Words( "MP_UNAVAILABLE_WHEN_INCAP", "Killstreak unavailable when incapacitated." );
		if ( IsEmped( who ) ) return Words( "MP_UNAVAILABLE_WHEN_EMP", "Killstreak unavailable during EMP." );
		var crowded = Words( "MP_AIR_SPACE_TOO_CROWDED", "Air space too crowded." );
		return id switch
		{
			Streak.Gunship when Scene.GetAllComponents<Gunship>().Any() || Map?.Corners is null => Words( "MP_AC130_NOT_AVAILABLE", "Airspace is occupied.  Try again soon..." ),
			Streak.Heli or Streak.PaveLow or Streak.Gunner when Map?.Helicopters is not { Ins.Length: > 0 } || Scene.GetAllComponents<Helicopter>().Any() => crowded,
			Streak.Harrier when Scene.GetAllComponents<HarrierJet>().Any() => crowded,
			Streak.Airdrop or Streak.Sentry or Streak.MegaAirdrop when Scene.GetAllComponents<SupplyPlane>().Count() >= SupplyPlane.Most => crowded,
			_ => null
		};
	}

	/// <summary>Use what someone has, on the host.</summary>
	/// <param name="at">Where it should go.</param>
	bool CallIn( Guid who, string id, Vector3 at, float yaw )
	{
		var kind = Bare( id );
		if ( Phase != MatchPhase.Play || BodyOf( who, true ) is not { } body || !SupportOf( who ).Contains( id ) ) return false;
		bool bot = Bots.ContainsKey( who );
		if ( RefusalOf( who, kind ) is { } refusal )
		{
			if ( !bot && refusal != "" ) Deny( who, refusal );
			return false;
		}
		// Kills with what came out of a crate don't count for anything
		int life = id.EndsWith( FromCrate ) ? -1 : Deaths.GetValueOrDefault( who );
		bool works = kind switch
		{
			Streak.Uav => SpyPlane.Call( Scene, who, false, MiddleOfMap ),
			Streak.CounterUav => SpyPlane.Call( Scene, who, true, MiddleOfMap ),
			Streak.Predator => RemoteMissile.Fire( Scene, who, bot, life, body.WorldPosition, yaw, Map?.Sky ),
			Streak.Airstrike or Streak.Stealth or Streak.Harrier => Strike( kind, who, at, yaw, life ),
			Streak.Heli or Streak.PaveLow or Streak.Gunner => Helicopter.Call( Scene, Map.Helicopters, kind, who, TeamOf( who ) == Team.Axis, life ),
			Streak.Gunship => Gunship.Call( Scene, who, MiddleOfMap, life ),
			Streak.Airdrop or Streak.Sentry or Streak.MegaAirdrop => SupplyPlane.Call( Scene, kind, who, at, Map?.Sky ),
			SentryItem => Sentry.Place( Scene, who, at, yaw, life ),
			Streak.Emp => PlanBlackout( who ),
			Streak.Nuke => PlanNuke( who ),
			_ => false
		};
		if ( !works )
		{
			if ( !bot ) Deny( who, Words( "MP_AIR_SPACE_TOO_CROWDED", "Air space too crowded." ) );
			return false;
		}
		var left = SupportOf( who ).ToList();
		left.Remove( id );
		if ( left.Count == 0 ) Support.Remove( who );
		else Support[who] = string.Join( '+', left );
		Called( who, kind );
		if ( kind != SentryItem ) Reward( who, Streak.Get( kind )?.Score ?? 0 );
		TellSupport( kind, who );
		return true;
	}

	/// <summary>What is in a crate for a sentry gun, which can be put down anywhere.</summary>
	internal const string SentryItem = "sentry";

	[Rpc.Host]
	static void AskFor( string id, Vector3 at, float yaw ) => Current?.CallIn( Rpc.Caller?.Id ?? MyId, id, at, yaw );

	/// <summary>A marker for a crate went off, on the host.</summary>
	internal void Marked( GameObject by, string marker, Vector3 at )
	{
		var who = FighterOf( by );
		if ( SupportOf( who ).FirstOrDefault( x => Streak.Get( Bare( x ) )?.Weapon == marker ) is { } id ) CallIn( who, id, at, Game.Random.Float( 360 ) );
	}

	Vector3 MiddleOfMap => Map is { Corners: { } corners } ? (corners.NorthWest + corners.SouthEast) / 2 : (Me?.WorldPosition ?? Vector3.Zero).WithZ( 0 );

	// The radar of a side, which others can jam

	/// <summary>How many planes look for the enemies of someone, or none while they are jammed.</summary>
	int RadarsOf( Guid who )
	{
		if ( IsEmped( who ) ) return 0;
		var planes = Scene.GetAllComponents<SpyPlane>().Where( x => x.IsUp ).ToArray();
		return planes.Any( x => x.Jams && AreFoes( x.Owner, who ) ) ? 0 : planes.Count( x => !x.Jams && !AreFoes( x.Owner, who ) );
	}

	/// <summary>One of the planes over the map is gone.</summary>
	internal void Expired( SpyPlane plane ) => TellExpired( plane.Owner, plane.Jams );

	// EMP

	bool PlanBlackout( Guid who )
	{
		(_empFrom, _empFires) = (who, EmpWait);
		return true;
	}

	void Blackout()
	{
		_empFires = null;
		(EmpBy, EmpEnds) = (_empFrom, EmpTime);
		foreach ( var craft in Scene.GetAllComponents<SupportCraft>().Where( x => AreFoes( x.Owner, _empFrom ) ).ToArray() ) craft.Break( BodyOf( _empFrom ) );
		ShowBlackout( _empFrom, MiddleOfMap + Vector3.Up * 14000 );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowBlackout( Guid by, Vector3 at )
	{
		if ( Current is not { } match || Application.IsDedicatedServer ) return;
		Effects.Play( match.Scene, "explosions/emp_flash_mp", at, Vector3.Down );
		Mount?.Sounds?.PlayFlat( "emp_activate" );
		match._sinceFlash = 0;
	}

	RealTimeSince _sinceFlash = 100;

	// The bomb that ends the game

	bool PlanNuke( Guid who )
	{
		(NukeBy, NukeFalls, _nukeDone) = (who, NukeTime, false);
		return true;
	}

	/// <summary>Nobody lives through this, and whoever called it wins.</summary>
	void Obliterate()
	{
		_nukeDone = true;
		var body = BodyOf( NukeBy );
		// It takes everyone, and whoever called it last
		foreach ( var (id, _) in Places().OrderBy( x => x.Item1 == NukeBy ).ToArray() )
		{
			if ( BodyOf( id, true ) is not { } thing ) continue;
			if ( AreFoes( id, NukeBy ) ) Did( id, "ch_radiationsickness" );
			var end = new DamageInfo { Damage = Certain / 2, Attacker = AreFoes( id, NukeBy ) ? body : thing, Position = thing.WorldPosition, Origin = thing.WorldPosition + Vector3.Up * 4000 };
			end.Tags.Add( "explosion" );
			end.Tags.Add( NukeTag );
			thing.GetComponentInChildren<Component.IDamageable>()?.OnDamage( end );
		}
		if ( IsTeams && (TeamOf( NukeBy ) == Team.Allies ? AlliesScore < AxisScore : AxisScore < AlliesScore) ) Did( NukeBy, "ch_wopr" );
		if ( IsTeams ) (AlliesScore, AxisScore) = TeamOf( NukeBy ) == Team.Allies ? (Math.Max( AlliesScore, AxisScore + 1 ), AxisScore) : (AlliesScore, Math.Max( AxisScore, AlliesScore + 1 ));
		else Scores[NukeBy] = Math.Max( Scores.GetValueOrDefault( NukeBy ), Scores.Values.DefaultIfEmpty( 0 ).Max() + 1 );
		Finish();
	}
	const string NukeTag = "mw2_nuke";

	/// <summary>The seconds before the bomb, on every computer.</summary>
	void HearNuke()
	{
		if ( !IsNuked || Phase == MatchPhase.Off )
		{
			_nukeBeeps = 0;
			return;
		}
		// Every second, then its way down, the blast and the wave
		int step = NukeFalls > 0 ? (int)(NukeTime - NukeFalls) + 1 : 100;
		if ( step <= _nukeBeeps || Mount?.Sounds is not { } sounds ) return;
		if ( _nukeBeeps == 0 ) sounds.PlayFlat( "nuke_music" );
		(_nukeBeeps, var before) = (step, _nukeBeeps);
		if ( step < 100 )
		{
			sounds.PlayFlat( "ui_mp_nukebomb_timer" );
			if ( before < 7 && step >= 7 ) sounds.PlayFlat( "nuke_incoming" );
			return;
		}
		sounds.PlayFlat( "nuke_explosion" );
		sounds.PlayFlat( "nuke_wave" );
		_sinceBlast = 0;
		var eye = Scene.Camera.IsValid() ? Scene.Camera.WorldPosition : Vector3.Zero;
		var way = Scene.Camera.IsValid() ? Scene.Camera.WorldRotation.Forward.WithZ( 0 ).Normal : Vector3.Forward;
		Effects.Play( Scene, "explosions/player_death_nuke", eye + way * 5000, -way );
		StrikePlane.Shake( Scene, eye, 4000 );
	}

	RealTimeSince _sinceBlast = 100;

	void DrawNuke( Painter hud, GameMount mount )
	{
		if ( _sinceFlash < 1.5f ) Shade( hud, new Rect( 0, 0, Screen.Width, Screen.Height ), Color.White.WithAlpha( 1 - _sinceFlash / 1.5f ) );
		if ( _sinceBlast < 4 ) Shade( hud, new Rect( 0, 0, Screen.Width, Screen.Height ), new Color( 1, 0.85f, 0.6f, MathF.Min( 0.9f, 1.2f - _sinceBlast / 4 ) ) );
		if ( !IsNuked || NukeFalls <= 0 ) return;
		PictureIn( hud, "specialty_nuke", AtMiddle( -20, 58, 40, 40 ), Color.White );
		WriteBig( hud, mount, ((float)NukeFalls).ToString( "0.0", System.Globalization.CultureInfo.InvariantCulture ), Screen.Width / 2, 110 * Unit, 26 * Unit, AreFoes( MyId, NukeBy ) ? MenuRed : MenuGold, 0.5f );
	}

	// What everyone gets to know

	readonly List<(string Text, Color Color, RealTimeSince Since)> _messages = [];
	const float MessageTime = 5, CalledTime = 4;
	(Guid Who, string Text, RealTimeSince Since) _called = (Guid.Empty, "", 100);

	void DrawMessages( Painter hud, GameMount mount )
	{
		_messages.RemoveAll( x => x.Since > MessageTime );
		float y = 132 * Unit;
		foreach ( var (text, color, since) in _messages )
		{
			Write( hud, mount, text, 8 * Unit, y, 13 * Unit, color.WithAlpha( MathF.Min( 1, MessageTime - since ) ), 0 );
			y += 15 * Unit;
		}
		if ( _called.Since > CalledTime ) return;
		// The card of whoever called comes in from the right
		float seen = MathF.Min( 1, MathF.Min( _called.Since * 4, CalledTime - _called.Since ) ), left = Screen.Width / Unit - 216 + (1 - MathF.Min( 1, _called.Since * 4 )) * 220;
		DrawCard( hud, mount, _called.Who, NameOf( _called.Who ), left * Unit, 60 * Unit, 1, seen, AreFoes( _called.Who, MyId ) ? MenuRed : AlliesColor );
		Write( hud, mount, _called.Text, (left + 208) * Unit, 118 * Unit, 14 * Unit, Color.White.WithAlpha( seen ), 1 );
	}

	/// <summary>So many without dying.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void TellStreak( Guid who, int streak )
	{
		if ( who == MyId && Current is { } match && !Application.IsDedicatedServer ) match._notices.Enqueue( new( Words( $"MP_KILLSTREAK_{streak}", $"{streak} Kill Streak!" ).Replace( "&&1", streak.ToString() ), "", "", null, null, null ) );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void TellEarned( Guid who, string id, int streak )
	{
		if ( who != MyId || Current is not { } match || Application.IsDedicatedServer ) return;
		bool sentry = id == SentryItem;
		if ( Streak.Get( sentry ? Streak.Sentry : id ) is not { } reward ) return;
		var title = streak > 0 ? $"{streak} {Words( "MENU_KILLSTREAK_CAPS", "KILLSTREAK" )}" : reward.Title;
		match._notices.Enqueue( new( title, sentry ? $"Press [{KeyOfSupport}] for SENTRY GUN." : WithKey( reward.EarnedText ), "", reward.Icon, reward.Sound, sentry ? "deploy_sentry" : reward.Earned ) );
	}

	static string KeyOfSupport => Input.GetButtonOrigin( SupportKey )?.ToUpperInvariant() is { Length: > 0 } key ? key : "4";
	static string WithKey( string text ) => text.Replace( "[{+actionslot 4}]", $"[{KeyOfSupport}]" ).Trim();

	/// <summary>Something was called for.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void TellSupport( string id, Guid who )
	{
		if ( Current is not { } match || Application.IsDedicatedServer || match.TeamOf( MyId ) == Team.None || Streak.Get( id ) is not { } reward ) return;
		bool own = !match.AreFoes( MyId, who );
		// Nobody hears that this one is coming
		if ( id == Streak.Stealth && !own ) return;
		match._called = (who, own ? $"{reward.Title} called in" : $"Enemy {reward.Title}", 0);
		if ( id == Streak.CounterUav ) Mount?.Sounds?.PlayFlat( "counter_uav_activate" );
		Speak( match.NationOf( MyId ), own ? $"use_{reward.Ours}" : $"enemy_{reward.Theirs}" );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void TellExpired( Guid who, bool jams )
	{
		if ( Current is not { } match || Application.IsDedicatedServer || match.TeamOf( MyId ) == Team.None ) return;
		bool own = !match.AreFoes( MyId, who );
		var name = $"MP_WAR_{(jams ? "COUNTER_" : "")}RADAR_EXPIRED{(own ? "" : "_ENEMY")}";
		match._messages.Add( (Words( name, "UAV Recon expired" ), own ? AlliesColor : AxisColor, 0) );
		if ( jams ) Mount?.Sounds?.PlayFlat( "counter_uav_deactivate" );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Deny( Guid who, string text )
	{
		if ( who == MyId && Current is { } match ) match._messages.Add( (text, Color.White, 0) );
	}

	/// <summary>Someone shot down what someone else called.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void TellDowned( Guid who, string text, int points )
	{
		if ( who == MyId && Current is { } match && !Application.IsDedicatedServer ) match._notices.Enqueue( new( Words( text, "Destroyed!" ), $"+{points}", "", null, null, null ) );
	}
}
