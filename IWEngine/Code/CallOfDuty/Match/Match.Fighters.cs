using Sandbox.Npcs;

namespace IWEngine.CallOfDuty;

// Everyone who takes part: players, and soldiers in place of those who aren't there
public sealed partial class Match
{
	/// <summary>For this long after someone comes back, Sandbox can still give them weapons of its own.</summary>
	const float LoadoutTime = 0.4f;
	const float BotWait = 3, FullHealth = 100, DropRange = 60;
	/// <summary>Anything that hurts this much isn't part of the game, like the console command to kill yourself.</summary>
	const float Certain = 1e6f;

	/// <summary>Names for those who aren't players.</summary>
	static string[] BotNames => ["Pvt. Baker", "Pvt. Collins", "Cpl. Harris", "Pvt. Novak", "Sgt. Miller", "Pvt. Weber", "Pvt. Hughes", "Cpl. Keller", "Pvt. Sokolov", "Pvt. Fischer", "Sgt. Dawson", "Pvt. Orlov", "Pvt. Bauer", "Cpl. Reed", "Pvt. Wagner", "Pvt. Murphy", "Cpt. Spyro"];

	/// <summary>The last one of them.</summary>
	static int Captain => BotNames.Length - 1;

	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Teams { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Scores { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Deaths { get; set; } = new();
	/// <summary>Which of the game's soldiers everyone is.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Looks { get; set; } = new();
	/// <summary>Those who aren't players, with the number of their name.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Bots { get; set; } = new();

	/// <param name="IsBot">Not a player.</param>
	readonly record struct Fighter( Guid Id, string Name, Team Team, int Score, int Deaths, bool IsBot );

	/// <summary>What only the host needs to know about a player.</summary>
	sealed class Entry
	{
		public GameObject Body;
		public TimeSince SinceBody = 0, SinceSeat;
		public bool Armed;
		/// <summary>What the match gave them to start with.</summary>
		public Held[] Given = [];
		public TimeUntil NextPain;
		/// <summary>When artillery is there for them again, once they have the rank for it.</summary>
		public TimeUntil? NextStrike;
	}

	sealed class Bot
	{
		public EnemySoldier Soldier;
		public TimeUntil Back = 0;
		public bool Coming;
	}

	readonly Dictionary<Guid, Entry> _entries = [];
	readonly Dictionary<Guid, Bot> _bots = [];

	static Guid IdOf( PlayerController player ) => player.Network.OwnerId;
	internal Team TeamOf( Guid id ) => (Team)Teams.GetValueOrDefault( id );
	internal string NameOf( Guid id ) => Bots.TryGetValue( id, out int number ) ? BotNames[number % BotNames.Length] : Connection.Find( id )?.DisplayName ?? "Someone";

	IEnumerable<Fighter> Everyone() => Connection.All.Select( x => (x.Id, Bot: false) ).Concat( Bots.Keys.Select( x => (Id: x, Bot: true) ) ).Where( x => Teams.ContainsKey( x.Id ) )
		.Select( x => new Fighter( x.Id, NameOf( x.Id ), TeamOf( x.Id ), Scores.GetValueOrDefault( x.Id ), Deaths.GetValueOrDefault( x.Id ), x.Bot ) );

	/// <summary>Whose bodies those were that are gone. What they threw can still kill someone.</summary>
	readonly Dictionary<GameObject, Guid> _bodies = [];

	/// <summary>Who someone in the scene is or was, or nobody.</summary>
	internal static Guid FighterOf( GameObject thing )
	{
		if ( thing is null ) return Guid.Empty;
		if ( thing.IsValid() )
		{
			if ( (thing.GetComponentInParent<EnemySoldier>() ?? OnlyIn<EnemySoldier>( thing )) is { } soldier ) return soldier.Fighter;
			if ( PlayerFrom( thing ) is { } player ) return IdOf( player );
			thing = thing.Root;
		}
		return Current?._bodies.GetValueOrDefault( thing ) ?? Guid.Empty;
	}
	static PlayerController PlayerFrom( GameObject thing ) => thing.IsValid() ? thing.GetComponentInParent<PlayerController>() ?? OnlyIn<PlayerController>( thing ) : null;

	/// <summary>Whoever something belongs to. A vehicle with several people in it belongs to none of them.</summary>
	static T OnlyIn<T>( GameObject thing ) where T : Component => thing.Root.GetComponent<Vehicle>().IsValid() ? null : thing.Root.GetComponentInChildren<T>();

	/// <summary>Whether someone would shoot at someone else, or null when that isn't up to the match.</summary>
	internal bool? AreEnemies( Guid one, GameObject other )
	{
		var id = FighterOf( other );
		if ( one == Guid.Empty || id == Guid.Empty ) return null;
		return one != id && (!IsTeams || TeamOf( one ) != TeamOf( id ));
	}

	/// <summary>The soldier that a player is, or null when nobody has decided that yet.</summary>
	internal static SoldierKind SoldierOf( PlayerController player )
	{
		if ( Current is not { } match || Mount?.Soldiers is not { Length: > 0 } all ) return null;
		var id = IdOf( player );
		if ( IsRunning ) return match.Looks.TryGetValue( id, out int look ) ? all.ElementAtOrDefault( look ) : null;
		return match.WishedLook( id, Team.None );
	}

	string NationOf( Guid id ) => Looks.TryGetValue( id, out int look ) && Mount?.Soldiers.ElementAtOrDefault( look ) is { } who ? who.Nation : TeamOf( id ) == Team.Axis ? "german" : AlliedNation;
	string AlliedNation => Map?.Facts?.Allies ?? "american";
	internal string NationOf( Team team ) => team == Team.Axis ? "german" : AlliedNation;

	/// <summary>Who someone wants to be, if that goes with the team.</summary>
	SoldierKind WishedLook( Guid id, Team team )
	{
		if ( Mount is not { } mount || SortOf( LookWishes.GetValueOrDefault( id ) ) is not { } sort || team != Team.None && sort[0].Team != team ) return null;
		return sort[(id.GetHashCode() & 0xffff) % sort.Length];
	}

	void ForgetFighters()
	{
		foreach ( var bot in _bots.Values ) if ( bot.Soldier.IsValid() ) bot.Soldier.GameObject.Destroy();
		_bots.Clear();
		Bots.Clear();
		Teams.Clear();
		Looks.Clear();
		_entries.Clear();
		_used.Clear();
		_placed.Clear();
		foreach ( var loot in Scene.GetAllComponents<Loot>().ToArray() ) loot.GameObject.Destroy();
	}

	/// <summary>Put someone on the side that needs them more.</summary>
	void Enlist( Guid id, Team wanted = Team.None )
	{
		if ( wanted == Team.None )
		{
			var others = Everyone().Where( x => x.Id != id ).ToArray();
			int allies = others.Count( x => x.Team == Team.Allies ), axis = others.Count( x => x.Team == Team.Axis );
			wanted = allies != axis ? allies < axis ? Team.Allies : Team.Axis : AlliesScore != AxisScore ? AlliesScore < AxisScore ? Team.Allies : Team.Axis : Game.Random.Float() < 0.5f ? Team.Allies : Team.Axis;
		}
		// Alone, everyone can be who they want
		if ( !IsTeams && WishedLook( id, Team.None ) is { } wish ) wanted = wish.Team;
		Teams[id] = (int)wanted;
		if ( Mount is not { } mount ) return;
		var who = WishedLook( id, wanted ) ?? (Map?.Facts is { } facts ? Game.Random.FromArray( facts.SoldiersOf( mount, wanted ) ) : mount.Soldiers.FirstOrDefault( x => x.Team == wanted ));
		if ( who is not null ) Looks[id] = Array.IndexOf( mount.Soldiers, who );
	}

	void TendFighters()
	{
		foreach ( var id in Teams.Keys.Where( x => !Bots.ContainsKey( x ) && Connection.Find( x ) is null ).ToArray() )
		{
			// They left
			Teams.Remove( id );
			_entries.Remove( id );
		}
		foreach ( var player in Alive( Scene ).ToArray() ) Tend( player );
		TendBots();
		TendPlaced();
		TendLoot();
	}

	/// <summary>Whoever just came back gets their guns before anyone sees them with others.</summary>
	void Greet()
	{
		if ( Scene.IsEditor || !IsRunning ) return;
		if ( Networking.IsHost && Phase == MatchPhase.Play )
			foreach ( var player in Alive( Scene ).Where( x => !_entries.TryGetValue( IdOf( x ), out var entry ) || entry.Body != x.GameObject ).ToArray() ) Tend( player );
		// The host's guns take a moment to get to everyone else
		if ( !ClassicRules || Application.IsDedicatedServer ) return;
		foreach ( var player in Alive( Scene ) )
			if ( SoldierBody.WeaponOf( player ) is { } other and not Held )
			{
				if ( other.ViewModel.IsValid() ) other.ViewModel.Enabled = false;
				if ( other.WorldModel.IsValid() ) other.WorldModel.Enabled = false;
			}
	}

	const float SeatWait = 0.5f;

	void Unseat( PlayerController player, VehicleSeat seat )
	{
		if ( _entries.TryGetValue( IdOf( player ), out var entry ) ) entry.SinceSeat = 0;
		seat.Eject( player );
	}

	void Tend( PlayerController player )
	{
		var id = IdOf( player );
		if ( !_entries.TryGetValue( id, out var entry ) ) entry = _entries[id] = new();
		if ( !Teams.ContainsKey( id ) ) Enlist( id, (Team)TeamWishes.GetValueOrDefault( id ) );
		if ( entry.Body != player.GameObject )
		{
			// Those in other places only get out of a seat a moment later, and what they have is put away until then
			if ( Vehicle.SeatOf( player ) is { } seat )
			{
				Unseat( player, seat );
				return;
			}
			if ( entry.SinceSeat < SeatWait ) return;
			// In for the first time, or back from the dead
			entry.Body = player.GameObject;
			entry.SinceBody = 0;
			(entry.Armed, entry.Given) = (false, []);
			if ( PlayerHealth.Of( player ) is { } health )
			{
				health.SetMost( FullHealth );
				health.SetNow( FullHealth );
			}
			if ( PickStart( id ) is { } start ) Move( player, start.Position + Vector3.Up, start.Rotation.Yaw() );
		}
		if ( !entry.Armed || ClassicRules && entry.SinceBody < LoadoutTime && BagOf( player ) is { } bag && !bag.Items.OrderBy( x => x.Id ).SequenceEqual( entry.Given.OrderBy( x => x.IsValid() ? x.Id : Guid.Empty ) ) )
		{
			// Those who keep their other weapons get those first
			if ( !ClassicRules && entry.SinceBody < LoadoutTime ) return;
			entry.Armed = true;
			Arm( player, entry );
		}
		if ( ClassicRules && entry.Armed ) Tidy( player );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Move( PlayerController player, Vector3 place, float yaw )
	{
		if ( !player.IsValid() || player.IsProxy ) return;
		player.WorldPosition = place;
		player.GameObject.Transform.ClearInterpolation();
		if ( player.Body.IsValid() ) player.Body.Velocity = Vector3.Zero;
		player.EyeAngles = new Angles( 0, yaw, 0 );
	}

	// Where to start

	/// <summary>Those that were used a moment ago.</summary>
	readonly Dictionary<int, TimeSince> _used = [];

	/// <summary>Like the game's own script: near the team and away from enemies, or away from everybody for those who are alone.</summary>
	Transform? PickStart( Guid id )
	{
		var placed = StartPoint.For( Scene, GameMount.Id, IsTeams ? TeamOf( id ) : Team.None, _bots.ContainsKey( id ) );
		var all = Map?.Starts;
		if ( all is null && placed.Length == 0 ) return null;
		var starts = all is null ? [] : Rules.StartsOf( id, TeamOf( id ) );
		if ( starts.Length == 0 ) starts = all?.GetValueOrDefault( "mp_deathmatch_spawn" ) ?? [];
		starts = StartPoint.Mix( placed, starts );
		if ( starts.Length == 0 ) return null;
		var others = Places().Where( x => x.Id != id ).ToArray();
		var free = Enumerable.Range( 0, starts.Length ).Where( x => others.All( y => y.At.Distance( starts[x].Position ) > 48 ) && !(_used.TryGetValue( x, out var since ) && since < 3) ).ToArray();
		if ( free.Length == 0 ) free = Enumerable.Range( 0, starts.Length ).ToArray();
		int best;
		if ( others.Length == 0 ) best = Game.Random.FromArray( free );
		else if ( IsTeams )
		{
			var friends = others.Where( x => TeamOf( x.Id ) == TeamOf( id ) ).ToArray();
			var enemies = others.Where( x => TeamOf( x.Id ) != TeamOf( id ) ).ToArray();
			if ( friends.Length == 0 && enemies.Length == 0 ) best = Game.Random.FromArray( free );
			else best = free.MaxBy( x => enemies.Sum( y => y.At.Distance( starts[x].Position ) ) / MathF.Max( 1, enemies.Length ) - 2 * friends.Sum( y => y.At.Distance( starts[x].Position ) ) / MathF.Max( 1, friends.Length ) );
		}
		else
		{
			var sorted = free.OrderByDescending( x => others.Min( y => y.At.Distance( starts[x].Position ) ) ).ToArray();
			best = sorted[Game.Random.Int( 0, Math.Max( 0, sorted.Length / 3 - 1 ) )];
		}
		_used[best] = 0;
		return OnFloor( starts[best] );
	}

	/// <summary>The game's maps let some starts hang in the air, and put people on the ground below them.</summary>
	internal Transform OnFloor( Transform start )
	{
		var hit = Scene.Trace.Ray( start.Position + Vector3.Up * 8, start.Position + Vector3.Down * 512 ).WithTag( "world" ).Run();
		return hit.Hit && !hit.StartedSolid ? start.WithPosition( hit.HitPosition ) : start;
	}

	IEnumerable<(Guid Id, Vector3 At)> Places() => Alive( Scene ).Select( x => (IdOf( x ), x.WorldPosition) ).Concat( _bots.Where( x => x.Value.Soldier.IsValid() ).Select( x => (x.Key, x.Value.Soldier.WorldPosition) ) );

	/// <summary>Where a soldier goes who has nobody to fight: to where others are, or just around the map.</summary>
	internal Vector3? PlaceToGo( EnemySoldier soldier )
	{
		if ( Rules.PlaceFor( soldier.Fighter, TeamOf( soldier.Fighter ), soldier.WorldPosition ) is { } wanted ) return wanted;
		var enemies = Places().Where( x => x.Id != soldier.Fighter && (!IsTeams || TeamOf( x.Id ) != TeamOf( soldier.Fighter )) ).ToArray();
		if ( enemies.Length > 0 && Game.Random.Float() < 0.6f ) return enemies.OrderBy( x => x.At.Distance( soldier.WorldPosition ) * Game.Random.Float( 0.6f, 1.4f ) ).First().At + Vector3.Random.WithZ( 0 ) * 250;
		return Map?.Starts.GetValueOrDefault( "mp_deathmatch_spawn" ) is { Length: > 0 } starts ? Game.Random.FromArray( starts ).Position : null;
	}

	/// <summary>What else someone with a big gun could shoot at.</summary>
	internal Vector3? TargetFor( EnemySoldier soldier ) => Rules.TargetFor( TeamOf( soldier.Fighter ), soldier.WorldPosition );

	// Those who aren't players

	void TendBots()
	{
		int wanted = Math.Clamp( BotCount, 0, BotNames.Length );
		while ( Bots.Count < wanted )
		{
			var id = Guid.NewGuid();
			Bots[id] = Enumerable.Range( 0, BotNames.Length ).Except( Bots.Values ).OrderBy( _ => Game.Random.Float() ).First();
			_bots[id] = new() { Back = _bots.Count * 0.15f };
			Enlist( id );
		}
		while ( Bots.Count > wanted )
		{
			var id = Bots.Keys.Last();
			if ( _bots.Remove( id, out var gone ) && gone.Soldier.IsValid() ) gone.Soldier.GameObject.Destroy();
			Bots.Remove( id );
			Teams.Remove( id );
			Looks.Remove( id );
		}
		foreach ( var (id, bot) in _bots.ToArray() )
		{
			if ( bot.Soldier.IsValid() )
			{
				// Off the map
				if ( bot.Soldier.WorldPosition.z < -20000 ) bot.Soldier.GameObject.Destroy();
				continue;
			}
			if ( bot.Coming || !bot.Back ) continue;
			// They make room when players change sides
			if ( IsTeams && Rules is not BehindLinesRules && Everyone().ToArray() is var all && all.Count( x => x.Team == TeamOf( id ) ) - all.Count( x => x.Team != TeamOf( id ) ) >= 2 ) Enlist( id );
			Bring( id, bot );
		}
	}

	void Bring( Guid id, Bot bot )
	{
		bot.Back = BotWait;
		if ( Mount is not { } mount || !Looks.TryGetValue( id, out int look ) || mount.Soldiers.ElementAtOrDefault( look ) is not { } who || GameObject.GetPrefab( SoldierPrefab.FullPathOf( who.Id ) ) is not { } prefab ) return;
		var start = PickStart( id ) ?? new Transform( Alive( Scene ).FirstOrDefault()?.WorldPosition + Vector3.Random.WithZ( 0 ) * 600 ?? Vector3.Zero );
		var place = prefab.Clone( new Transform( start.Position + Vector3.Up, Rotation.FromYaw( start.Rotation.Yaw() ) ), name: NameOf( id ) );
		if ( place.GetComponent<EnemySoldier>() is not { } soldier )
		{
			place.Destroy();
			return;
		}
		soldier.Fighter = id;
		soldier.DisplayName = NameOf( id );
		soldier.GunName = Game.Random.FromArray( GunKind.ChoicesOf( who.Nation ).Where( x => mount.GetGun( x ) is not null ).ToArray() ) ?? soldier.GunName;
		place.NetworkSpawn();
		bot.Soldier = soldier;
	}

	// Who gets hurt, and who dies

	void Component.IDamageable.IEvents.OnDamaging( Component.IDamageable.DamageEvent e )
	{
		if ( Phase == MatchPhase.Off || e.DamageInfo.Damage >= Certain ) return;
		if ( Phase == MatchPhase.Over )
		{
			e.Cancelled = true;
			return;
		}
		var (victim, attacker) = (FighterOf( e.Victim ), FighterOf( e.DamageInfo.Attacker ));
		if ( IsTeams && !FriendlyFire && victim != attacker && victim != Guid.Empty && attacker != Guid.Empty && TeamOf( victim ) == TeamOf( attacker ) ) e.Cancelled = true;
	}

	void Component.IDamageable.IEvents.OnDamaged( Component.IDamageable.DamageEvent e )
	{
		Mark( e.Victim, e.DamageInfo, false );
		if ( Phase != MatchPhase.Play || PlayerFrom( e.Victim ) is not { } player || !e.Victim.IsValid() || e.Victim.GetComponentInParent<EnemySoldier>().IsValid() ) return;
		if ( e.DamageInfo.Origin is var from && from != Vector3.Zero && from.WithZ( 0 ).Distance( player.WorldPosition.WithZ( 0 ) ) > 8 ) ShowHit( player, from );
		if ( _entries.TryGetValue( IdOf( player ), out var entry ) && entry.NextPain && PlayerHealth.Of( player ) is { Now: > 0 } )
		{
			entry.NextPain = 1.2f;
			Say( player, "pain", NationOf( IdOf( player ) ) );
		}
	}

	void Component.IDamageable.IEvents.OnDying( Component.IDamageable.DyingEvent e )
	{
		Mark( e.Victim, e.DamageInfo, true );
		if ( Phase != MatchPhase.Play || !e.Victim.IsValid() || e.Victim.GetComponentInParent<EnemySoldier>().IsValid() || PlayerFrom( e.Victim ) is not { } player ) return;
		var id = IdOf( player );
		(_bodies[player.GameObject], _fell) = (id, player.WorldPosition);
		Say( player, "death", NationOf( id ) );
		string gun = null;
		if ( BagOf( player ) is { } bag )
		{
			if ( bag.ActiveItem is Gun held && !held.Kind.Weapon.Is( "doNotDrop" ) ) gun = held.GunName;
			// They would lie around with Sandbox's own rules
			if ( ClassicRules ) foreach ( var item in bag.Items.ToArray() ) bag.Remove( item );
		}
		HoldBack( id );
		Count( id, e.Instigator, e.DamageInfo );
		if ( HasKillcam && Phase == MatchPhase.Play && e.Instigator.IsValid() && FighterOf( e.Instigator ) is var killer && killer != Guid.Empty && killer != id ) ShowKiller( player, PersonOf( e.Instigator ).Id );
		Leave( player.WorldPosition, gun );
	}

	/// <summary>Where the last one of them died.</summary>
	Vector3 _fell;

	/// <summary>A soldier who isn't a player has died.</summary>
	internal void Lost( EnemySoldier soldier, GameObject attacker, DamageInfo how )
	{
		if ( Phase != MatchPhase.Play || soldier.Fighter == Guid.Empty ) return;
		_bodies[soldier.GameObject] = soldier.Fighter;
		if ( _bots.TryGetValue( soldier.Fighter, out var bot ) ) (bot.Soldier, bot.Back) = (null, BotWait);
		HoldBack( soldier.Fighter );
		_fell = soldier.WorldPosition;
		Count( soldier.Fighter, attacker, how );
		Leave( soldier.WorldPosition, soldier.GunName );
	}

	void Count( Guid victim, GameObject source, DamageInfo how )
	{
		var attacker = FighterOf( source ?? how.Attacker );
		Deaths[victim] = Deaths.GetValueOrDefault( victim ) + 1;
		bool own = attacker == victim || attacker == Guid.Empty, friend = !own && IsTeams && TeamOf( attacker ) == TeamOf( victim );
		var loser = own ? victim : attacker;
		int points = own || friend ? -1 : 1;
		Scores[loser] = Scores.GetValueOrDefault( loser ) + points;
		if ( Rules.CountsKills )
		{
			if ( TeamOf( loser ) == Team.Allies ) AlliesScore += points;
			else AxisScore += points;
		}
		var place = BodyOf( victim )?.WorldPosition ?? _fell;
		string icon = attacker == victim ? "gfx/hud/death_suicide" : attacker == Guid.Empty ? "gfx/hud/death_died" : how.Tags.Contains( "vehicle" ) ? "gfx/hud/death_crush" : how.Tags.Contains( GunHit.MeleeTag ) ? "gfx/hud/death_melee" : how.Tags.Contains( GunHit.HeadTag ) ? "gfx/hud/death_headshot" : IconOf( how.Weapon ) ?? "gfx/hud/death_died";
		ShowKill( own ? "" : NameOf( attacker ), (int)TeamOf( attacker ), NameOf( victim ), (int)TeamOf( victim ), icon );
		if ( !own && PlayerFrom( source ) is { } killer )
		{
			ShowKilled( killer, NameOf( victim ) );
			if ( Bots.TryGetValue( victim, out int number ) && number == Captain ) Salute( killer );
		}
		if ( !own && !friend && Game.Random.Float() < 0.3f && _bots.TryGetValue( attacker, out var bot ) && bot.Soldier.IsValid() ) bot.Soldier.Say( "enemykilled" );
		if ( IsPlaying ) Rules.Died( victim, attacker, place );
		if ( Rules.CountsKills ? Math.Max( AlliesScore, AxisScore ) >= Limit : !Rules.ScoresTeams && Scores.GetValueOrDefault( loser ) >= Limit ) Finish();
	}

	/// <summary>The picture of whatever somebody was killed with.</summary>
	static string IconOf( GameObject weapon )
	{
		if ( !weapon.IsValid() ) return null;
		var name = weapon.GetComponent<Held>()?.GunName ?? weapon.GetComponent<Grenade>()?.GunName ?? weapon.GetComponent<GunProjectile>()?.GunName ?? weapon.GetComponent<EnemySoldier>()?.GunName;
		return weapon.GetComponent<VehicleGun>() is { } gun ? gun.Weapon?.KillIcon : Mount?.GetGun( name )?.Weapon.KillIcon;
	}

	/// <summary>Let everyone hear the voice of a player's soldier.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Say( PlayerController player, string what, string nation )
	{
		if ( player.IsValid() && SoldierSystem.Looks && Mount?.Sounds is { } sounds ) sounds.Play( sounds.AnyOf( $"generic_{what}_{nation}_" ), player.GameObject, Vector3.Up * 60 );
	}
}
