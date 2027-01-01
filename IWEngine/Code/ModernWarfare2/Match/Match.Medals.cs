using static IWEngine.HudBrush;

namespace IWEngine.ModernWarfare2;

// Extra points for special kills, by the game's own script
public sealed partial class Match
{
	const float QuickKill = 4, JustNow = 0.5f, LateKill = 0.8f;
	/// <summary>So far for each sort of gun: rifle, sniper, machine gun, submachine gun, shotgun, pistol.</summary>
	static float[] LongShots => [1500, 2000, 1500, 1200, 500, 800];

	static (string Name, int Points)[] Medals => [("HEADSHOT", 50), ("EXECUTION", 100), ("AVENGER", 50), ("DEFENDER", 50), ("POSTHUMOUS", 25), ("REVENGE", 50), ("DOUBLEKILL", 50), ("TRIPLEKILL", 75), ("MULTIKILL", 100), ("BUZZKILL", 100), ("FIRSTBLOOD", 100), ("COMEBACK", 100), ("LONGSHOT", 50), ("KNIFETHROW", 100)];

	/// <summary>Whom someone killed last, how many so quickly, and when they hurt whom.</summary>
	sealed class Recent
	{
		public Guid Victim;
		public TimeSince SinceKill = 100;
		public int Quick;
		public Dictionary<Guid, float> Hurt = [];
	}
	readonly Dictionary<Guid, Recent> _recent = [];
	int _allKills;

	Recent RecentOf( Guid who ) => _recent.TryGetValue( who, out var has ) ? has : _recent[who] = new();

	/// <summary>Tell a player of something they did, with the points for it.</summary>
	void Splash( Guid who, string name, int points )
	{
		Reward( who, points );
		if ( !Bots.ContainsKey( who ) ) TellSplash( who, name, points );
	}

	readonly Queue<(string Title, string Text)> _splashes = [];
	(string Title, string Text, RealTimeSince Since) _splash = ("", "", 100);
	const float SplashTime = 1.8f;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void TellSplash( Guid who, string name, int points )
	{
		if ( who == MyId && Current is { } match && !Application.IsDedicatedServer ) match._splashes.Enqueue( (Words( $"SPLASHES_{name}", name ), Words( $"SPLASHES_{name}_DESC", $"+{points}" ).Replace( "&&1", points.ToString() ).Replace( "^3", "" ).Replace( "^7", "" )) );
	}

	void DrawSplash( Painter hud, GameMount mount )
	{
		// Several at once don't take forever
		float whole = _splashes.Count > 1 ? SplashTime / 2 : SplashTime;
		if ( _splash.Since > whole )
		{
			if ( !_splashes.TryDequeue( out var next ) ) return;
			_splash = (next.Title, next.Text, 0);
		}
		float since = _splash.Since, seen = MathF.Min( 1, MathF.Min( since * 8, (whole - since) * 4 ) ), size = MathX.Lerp( 30, 20, MathF.Min( 1, since * 7 ) );
		WriteBig( hud, mount, _splash.Title, Screen.Width / 2, 130 * Unit, size * Unit, new Color( 0.95f, 0.85f, 0.45f, seen ), 0.5f );
		Write( hud, mount, _splash.Text, Screen.Width / 2, 150 * Unit, 13 * Unit, Color.White.WithAlpha( seen ), 0.5f );
	}

	/// <summary>Everything that was special about a kill, before anything about it is written down.</summary>
	/// <returns>Whether it was a payback, and whether from far away.</returns>
	(bool Payback, bool Far) Honour( Guid by, Guid victim, Vector3 at, DamageInfo how )
	{
		void medal( string name ) => Splash( by, name, Medals.First( x => x.Name == name ).Points );
		var (own, other) = (RecentOf( by ), RecentOf( victim ));
		bool bullet = how.Tags.Contains( "bullet" ), called = how.Weapon.IsValid() && how.Weapon.GetComponent<SupportFire>().IsValid(), payback = _killedBy.GetValueOrDefault( by ) == victim, far = false;
		own.Quick = own.SinceKill < QuickKill ? own.Quick + 1 : 1;
		(own.Victim, own.SinceKill) = (victim, 0);
		_allKills++;
		if ( !called )
		{
			if ( _allKills == 1 ) medal( "FIRSTBLOOD" );
			if ( _deathRow.GetValueOrDefault( by ) > 3 ) medal( "COMEBACK" );
			if ( how.Tags.Contains( GunHit.HeadTag ) ) medal( IsOut( victim ) ? "EXECUTION" : "HEADSHOT" );
			var body = BodyOf( by, true );
			if ( body is null && _entries.TryGetValue( by, out var entry ) && entry.SinceDeath > LateKill ) medal( "POSTHUMOUS" );
			if ( IsTeams && other.SinceKill < JustNow && other.Victim != by ) medal( "AVENGER" );
			if ( IsTeams && other.Hurt.Any( x => x.Key != by && Time.Now - x.Value < JustNow && !AreFoes( x.Key, by ) ) ) medal( "DEFENDER" );
			int sort = how.Weapon.IsValid() && how.Weapon.GetComponent<Gun>() is { Kind: { } kind } ? kind.Weapon.Class : -1;
			far = bullet && body is not null && sort >= 0 && sort < LongShots.Length && body.WorldPosition.Distance( at ) > LongShots[sort];
			if ( far ) medal( "LONGSHOT" );
			if ( NameOfWeapon( how.Weapon ) == GunKind.ThrowingKnife ) medal( "KNIFETHROW" );
			if ( Kits.GetValueOrDefault( victim ) is { } text && HasStreaks )
			{
				int next = _streaks.GetValueOrDefault( victim ) + 1 + (Has( victim, Perks.Hardline ) ? 1 : 0);
				var close = Kit.Read( text ).StreakList.Select( Streak.Get ).FirstOrDefault( x => x?.Kills == next );
				if ( close is not null ) medal( "BUZZKILL" );
				if ( close is { Kills: >= 10 } ) Did( by, "ch_thedenier" );
			}
			if ( payback )
			{
				_killedBy.Remove( by );
				medal( "REVENGE" );
			}
		}
		if ( own.Quick is 2 or 3 or 4 ) medal( own.Quick switch { 2 => "DOUBLEKILL", 3 => "TRIPLEKILL", _ => "MULTIKILL" } );
		other.Hurt.Clear();
		return (payback && !called, far);
	}
}
