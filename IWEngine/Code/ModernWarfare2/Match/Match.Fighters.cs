using Sandbox.Npcs;

namespace IWEngine.ModernWarfare2;

// Everyone who takes part: players, and soldiers in place of those who aren't there
public sealed partial class Match
{
	/// <summary>For this long after someone comes back, Sandbox can still give them weapons of its own.</summary>
	const float LoadoutTime = 0.4f;
	const float BotWait = 3, DropRange = 60;
	internal static float FullHealth => Hardcore ? 30 : 100;
	/// <summary>Anything that hurts this much isn't part of the game, like the console command to kill yourself.</summary>
	const float Certain = 1e6f;

	/// <summary>Names for those who aren't players.</summary>
	static string[] BotNames => ["Pvt. Baker", "Pfc. Collins", "Cpl. Harris", "Pvt. Novak", "Sgt. Miller", "Pvt. Weber", "LCpl. Hughes", "Cpl. Keller", "Pvt. Sokolov", "Pvt. Farid", "Sgt. Dawson", "Pvt. Orlov", "Pvt. Nasser", "Cpl. Reed", "Pvt. Wagner", "Pvt. Murphy", "Cpt. Spyro"];

	/// <summary>The last one of them.</summary>
	static int Captain => BotNames.Length - 1;

	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Teams { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Scores { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Deaths { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Kills { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Assists { get; set; } = new();
	/// <summary>Which of the game's soldiers everyone is.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Looks { get; set; } = new();
	/// <summary>Those who aren't players, with the number of their name.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Bots { get; set; } = new();

	/// <param name="IsBot">Not a player.</param>
	readonly record struct Fighter( Guid Id, string Name, Team Team, int Score, int Kills, int Assists, int Deaths, bool IsBot );

	/// <summary>What only the host needs to know about a player.</summary>
	sealed class Entry
	{
		public GameObject Body;
		public TimeSince SinceBody = 0;
		public bool Armed;
		/// <summary>What the match gave them to start with.</summary>
		public Held[] Given = [];
		public TimeUntil NextPain;
		public readonly Wounds Wounds = new();
		/// <summary>How the wounds are doing.</summary>
		/// <summary>Shot down, but not dead yet, with who did it and how.</summary>
		public bool IsDown;
		/// <summary>They get up again if nobody finds them in time.</summary>
		public bool GetsUp;
		public TimeUntil Dies;
		/// <summary>Whose class they take next, and until when the painkillers work.</summary>
		public Guid Copies;
		public TimeUntil? Sobers;
		/// <summary>Where they left the mark that they start at.</summary>
		public Marker Start;
		/// <summary>They came back at their mark this time.</summary>
		public bool FromMark;
		public TimeSince SinceDeath = 100;
		public (GameObject By, DamageInfo How) Downed;
	}

	sealed class Bot
	{
		public EnemySoldier Soldier;
		public TimeUntil Back = 0;
		public TimeSince SinceBack = 0;
	}

	readonly Dictionary<Guid, Entry> _entries = [];
	readonly Dictionary<Guid, Bot> _bots = [];

	internal static Guid IdOf( PlayerController player ) => player.Network.OwnerId;
	internal Team TeamOf( Guid id ) => (Team)Teams.GetValueOrDefault( id );
	string NameOf( Guid id ) => Bots.TryGetValue( id, out int number ) ? BotNames[number % BotNames.Length] : Connection.Find( id )?.DisplayName ?? "Someone";

	IEnumerable<Fighter> Everyone() => Connection.All.Select( x => (x.Id, Bot: false) ).Concat( Bots.Keys.Select( x => (Id: x, Bot: true) ) ).Where( x => Teams.ContainsKey( x.Id ) )
		.Select( x => new Fighter( x.Id, NameOf( x.Id ), TeamOf( x.Id ), Scores.GetValueOrDefault( x.Id ), Kills.GetValueOrDefault( x.Id ), Assists.GetValueOrDefault( x.Id ), Deaths.GetValueOrDefault( x.Id ), x.Bot ) );

	/// <summary>Whose bodies those were that are gone. What they threw can still kill someone.</summary>
	readonly Dictionary<GameObject, Guid> _bodies = [];

	/// <summary>Who someone in the scene is or was, or nobody.</summary>
	internal static Guid FighterOf( GameObject thing )
	{
		if ( thing is null ) return Guid.Empty;
		if ( thing.IsValid() )
		{
			if ( thing.Root.GetComponentInChildren<EnemySoldier>() is { } soldier ) return soldier.Fighter;
			if ( PlayerFrom( thing ) is { } player ) return IdOf( player );
			thing = thing.Root;
		}
		return Current?._bodies.GetValueOrDefault( thing ) ?? Guid.Empty;
	}
	static PlayerController PlayerFrom( GameObject thing ) => thing.IsValid() ? thing.Root.GetComponentInChildren<PlayerController>() : null;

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

	string NationOf( Guid id ) => Looks.TryGetValue( id, out int look ) && Mount?.Soldiers.ElementAtOrDefault( look ) is { } who ? who.Nation : NationOf( TeamOf( id ) );
	string NationOf( Team team ) => Map?.Sides?.NationOf( team ) ?? (team == Team.Axis ? "arab" : "american");

	/// <summary>Who someone wants to be, if that goes with the team.</summary>
	SoldierKind WishedLook( Guid id, Team team )
	{
		if ( Mount is not { } mount || SortOf( LookWishes.GetValueOrDefault( id ) ) is not { } sort || team != Team.None && sort[0].Team != team ) return null;
		return SoldierKind.Fitting( sort, MainGunOf( id ) );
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
		Kits.Clear();
		Downs.Clear();
		ForgetStreaks();
		foreach ( var loot in Scene.GetAllComponents<Loot>().ToArray() ) loot.GameObject.Destroy();
		foreach ( var mark in Scene.GetAllComponents<Marker>().ToArray() ) mark.GameObject.Destroy();
		_deathRow.Clear();
		Shields.Clear();
		foreach ( var charge in Scene.GetAllComponents<Charge>().ToArray() ) charge.GameObject.Destroy();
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
		var side = Map?.Sides?.SoldiersOf( mount, wanted ) ?? mount.Soldiers.Where( x => x.Team == wanted ).ToArray();
		var who = WishedLook( id, wanted ) ?? (Bots.ContainsKey( id ) ? Game.Random.FromArray( side.Where( x => x.Role != "riot" ).ToArray() ) ?? side.FirstOrDefault() : SoldierKind.Fitting( side, MainGunOf( id ) ));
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
		TendLoot();
		TendBags();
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

	void Tend( PlayerController player )
	{
		var id = IdOf( player );
		if ( !_entries.TryGetValue( id, out var entry ) ) entry = _entries[id] = new();
		if ( !Teams.ContainsKey( id ) ) Enlist( id, (Team)TeamWishes.GetValueOrDefault( id ) );
		if ( entry.Body != player.GameObject )
		{
			// In for the first time, or back from the dead
			entry.Body = player.GameObject;
			entry.SinceBody = 0;
			(entry.Armed, entry.Given, entry.IsDown) = (false, [], false);
			Downs.Remove( id );
			Charge.Clear( Scene, id );
			Shields.Remove( id );
			entry.Sobers = null;
			if ( PlayerHealth.Of( player ) is { } health )
			{
				health.SetMost( FullHealth );
				health.SetNow( FullHealth );
				entry.Wounds.Forget( FullHealth );
			}
			entry.FromMark = entry.Start.IsValid();
			if ( entry.FromMark ) Move( player, entry.Start.Take(), entry.Start.WorldRotation.Yaw() );
			else if ( PickStart( id ) is { } start ) Move( player, start.Position + Vector3.Up, start.Rotation.Yaw() );
		}
		if ( !entry.Armed || ClassicRules && entry.SinceBody < LoadoutTime && BagOf( player ) is { } bag && !bag.Items.OrderBy( x => x.Id ).SequenceEqual( entry.Given.OrderBy( x => x.IsValid() ? x.Id : Guid.Empty ) ) )
		{
			// Those who keep their other weapons get those first
			if ( !ClassicRules && entry.SinceBody < LoadoutTime ) return;
			entry.Armed = true;
			Arm( player, entry );
		}
		if ( entry.Sobers is { } sober && sober )
		{
			entry.Sobers = null;
			Forget( id, Perks.Painkiller );
		}
		if ( entry.IsDown )
		{
			if ( !entry.Dies ) return;
			if ( entry.GetsUp ) GetUp( player, entry );
			else Perish( player, entry );
			return;
		}
		TendSwap( player, entry );
		if ( !ClassicRules ) return;
		if ( !Hardcore && entry.Wounds.Heal( player ) ) Recovered( id );
		if ( entry.Armed ) Tidy( player );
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
		var names = StartNames( TeamOf( id ) );
		var first = IsTeams && _sinceBegin > -1 && MathF.Min( _sinceBegin, HasGoals ? _sinceRound : 100 ) < 5 && names.First is { } begin && placed.Length == 0 ? all.GetValueOrDefault( begin ) : null;
		var starts = first ?? StartPoint.Mix( placed, all?.GetValueOrDefault( names.Then ) ?? all?.GetValueOrDefault( "mp_tdm_spawn" ) ?? all?.GetValueOrDefault( "mp_dm_spawn" ) ?? [] );
		if ( starts.Length == 0 ) return null;
		var others = Places().Where( x => x.Id != id ).ToArray();
		var free = Enumerable.Range( 0, starts.Length ).Where( x => others.All( y => y.At.Distance( starts[x].Position ) > 48 ) && !(_used.TryGetValue( x, out var since ) && since < 3) ).ToArray();
		if ( first is not null ) free = Enumerable.Range( 0, starts.Length ).Where( x => others.All( y => y.At.Distance( starts[x].Position ) > 24 ) ).ToArray();
		if ( free.Length == 0 ) free = Enumerable.Range( 0, starts.Length ).ToArray();
		int best;
		if ( others.Length == 0 || first is not null ) best = Game.Random.FromArray( free );
		else if ( IsTeams )
		{
			var team = TeamOf( id );
			var friends = others.Where( x => TeamOf( x.Id ) == TeamOf( id ) ).ToArray();
			var enemies = others.Where( x => TeamOf( x.Id ) != TeamOf( id ) ).ToArray();
			if ( friends.Length == 0 && enemies.Length == 0 ) best = Game.Random.FromArray( free );
			else best = free.MaxBy( x => enemies.Sum( y => y.At.Distance( starts[x].Position ) ) / MathF.Max( 1, enemies.Length ) - 2 * friends.Sum( y => y.At.Distance( starts[x].Position ) ) / MathF.Max( 1, friends.Length ) - NearOwn( team, starts[x].Position ) );
		}
		else
		{
			var sorted = free.OrderByDescending( x => others.Min( y => y.At.Distance( starts[x].Position ) ) ).ToArray();
			best = sorted[Game.Random.Int( 0, Math.Max( 0, sorted.Length / 3 - 1 ) )];
		}
		if ( first is null ) _used[best] = 0;
		return OnFloor( starts[best] );
	}

	/// <summary>In Domination, people come back near a flag of theirs.</summary>
	float NearOwn( Team team, Vector3 at ) => Played == MatchMode.Domination && Goals.Where( x => x.Owner == team ).Select( x => x.WorldPosition.Distance( at ) ).DefaultIfEmpty( 0 ).Min() is var far ? far : 0;

	/// <summary>The game's maps let some starts hang in the air, and put people on the ground below them.</summary>
	Transform OnFloor( Transform start )
	{
		var hit = Scene.Trace.Ray( start.Position + Vector3.Up * 8, start.Position + Vector3.Down * 512 ).WithTag( "world" ).Run();
		return hit.Hit && !hit.StartedSolid ? start.WithPosition( hit.HitPosition ) : start;
	}

	IEnumerable<(Guid Id, Vector3 At)> Places() => Alive( Scene ).Select( x => (IdOf( x ), x.WorldPosition) ).Concat( _bots.Where( x => x.Value.Soldier.IsValid() ).Select( x => (x.Key, x.Value.Soldier.WorldPosition) ) );

	/// <summary>Where a soldier goes who has nobody to fight: to where others are, or just around the map.</summary>
	internal Vector3? PlaceToGo( EnemySoldier soldier )
	{
		if ( GoalFor( soldier ) is { } goal ) return goal;
		var enemies = Places().Where( x => x.Id != soldier.Fighter && (!IsTeams || TeamOf( x.Id ) != TeamOf( soldier.Fighter )) ).ToArray();
		if ( enemies.Length > 0 && Game.Random.Float() < 0.6f ) return enemies.OrderBy( x => x.At.Distance( soldier.WorldPosition ) * Game.Random.Float( 0.6f, 1.4f ) ).First().At + Vector3.Random.WithZ( 0 ) * 250;
		return Map?.Starts.GetValueOrDefault( "mp_dm_spawn" ) is { Length: > 0 } starts ? Game.Random.FromArray( starts ).Position : null;
	}

	// Those who aren't players

	void TendBots()
	{
		int wanted = Math.Clamp( BotCount, 0, BotNames.Length );
		while ( Bots.Count < wanted )
		{
			var id = Guid.NewGuid();
			Bots[id] = Enumerable.Range( 0, BotNames.Length ).Except( Bots.Values ).OrderBy( _ => Game.Random.Float() ).First();
			_botStreaks[id] = Streak.All.OrderBy( _ => Game.Random.Float() ).DistinctBy( x => x.Kills ).Take( Streak.Slots ).Select( x => x.Id ).ToArray();
			_bots[id] = new() { Back = _bots.Count * 0.15f };
			Levels[id] = Game.Random.Int( 1, Math.Max( 1, Ranks.Most ) );
			Enlist( id );
		}
		while ( Bots.Count > wanted )
		{
			var id = Bots.Keys.Last();
			if ( _bots.Remove( id, out var gone ) && gone.Soldier.IsValid() ) gone.Soldier.GameObject.Destroy();
			Bots.Remove( id );
			Teams.Remove( id );
			Looks.Remove( id );
			Levels.Remove( id );
			Kits.Remove( id );
		}
		foreach ( var (id, bot) in _bots.ToArray() )
		{
			if ( bot.Soldier.IsValid() )
			{
				// Off the map
				if ( bot.Soldier.WorldPosition.z < -20000 ) bot.Soldier.GameObject.Destroy();
				continue;
			}
			if ( !bot.Back || HasGoals && !MayReturn( id ) ) continue;
			// They make room when players change sides
			if ( IsTeams && Everyone().ToArray() is var all && all.Count( x => x.Team == TeamOf( id ) ) - all.Count( x => x.Team != TeamOf( id ) ) >= 2 ) Enlist( id );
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
		var set = mount.Soldiers.Where( x => x.Set == who.Set ).ToArray();
		var guns = GunKind.BotChoices.Where( x => mount.GetGun( x ) is { } gun && who.Suits( gun ) ).ToArray();
		var gun = guns.Length > 0 ? Game.Random.FromArray( guns ) : GunKind.BotChoices.FirstOrDefault( x => mount.GetGun( x ) is not null ) ?? soldier.GunName;
		var kit = WithDeath( id, BotKit( id, gun ) );
		(soldier.GunName, Kits[id], bot.SinceBack) = (kit.MainGun, kit.Text, 0);
		place.NetworkSpawn();
		bot.Soldier = soldier;
	}

	// Who gets hurt, and who dies

	void Component.IDamageable.IEvents.OnDamaging( Component.IDamageable.DamageEvent e )
	{
		if ( Phase == MatchPhase.Off || e.DamageInfo.Damage >= Certain ) return;
		if ( IsFrozen )
		{
			e.Cancelled = true;
			return;
		}
		// Sandbox has its own idea of what a fall does
		if ( e.DamageInfo.Tags.Contains( FallTag ) && !e.DamageInfo.Tags.Contains( OwnFallTag ) )
		{
			e.Cancelled = true;
			return;
		}
		var (victim, attacker) = (FighterOf( e.Victim ), FighterOf( e.DamageInfo.Attacker ));
		if ( victim != attacker && IsShielded( victim, e.DamageInfo ) )
		{
			e.Cancelled = true;
			Blocked( victim, e.DamageInfo.Damage, e.DamageInfo.Tags.Contains( "explosion" ) );
			ShowBlock( e.DamageInfo.Position );
			return;
		}
		if ( IsTeams && !FriendlyFire && !Hardcore && victim != attacker && victim != Guid.Empty && attacker != Guid.Empty && TeamOf( victim ) == TeamOf( attacker ) ) e.Cancelled = true;
		else e.AcceptedDamage *= PerkScale( victim, attacker, e.DamageInfo );
	}

	const float ShieldAhead = 0.3f, ShieldBehind = -0.5f;

	/// <summary>Whoever holds a riot shield is safe from the front, and from behind while it's on their back.</summary>
	bool IsShielded( Guid who, DamageInfo how )
	{
		bool blast = how.Tags.Contains( "explosion" );
		if ( !blast && !how.Tags.Contains( "bullet" ) || how.Origin == Vector3.Zero || how.Tags.Contains( StuckTag ) || PlaceOf( who ) is not { } at || StateOf( who ) is not { } state ) return false;
		bool holds, has;
		if ( _bots.TryGetValue( who, out var bot ) ) holds = has = bot.Soldier.IsValid() && bot.Soldier.GunName == GunKind.Shield;
		else
		{
			var bag = PlayerOf( who ) is { } player ? BagOf( player ) : null;
			(holds, has) = (bag?.ActiveItem is Gun { GunName: GunKind.Shield }, bag?.Items.OfType<Gun>().Any( x => x.GunName == GunKind.Shield ) == true);
		}
		if ( !has ) return false;
		float side = Vector3.Dot( Rotation.FromYaw( state.Eyes.yaw ).Forward, (how.Origin - at).WithZ( 0 ).Normal );
		return holds ? side > ShieldAhead : !blast && side < ShieldBehind;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowBlock( Vector3 at )
	{
		if ( Mount?.Sounds is not { } sounds ) return;
		sounds.PlayAt( sounds.FirstOf( "bullet_impact_shield", "bullet_small_metal", "bullet_ap_metal" ), at );
	}

	void Component.IDamageable.IEvents.OnDamaged( Component.IDamageable.DamageEvent e )
	{
		Mark( e.Victim, e.DamageInfo, false );
		if ( Phase == MatchPhase.Play && FighterOf( e.Victim ) is var hurt && hurt != Guid.Empty && FighterOf( e.DamageInfo.Attacker ) is var by && by != Guid.Empty && by != hurt )
		{
			(_hurtBy.TryGetValue( hurt, out var some ) ? some : _hurtBy[hurt] = []).Add( by );
			Soften( hurt, by, e.DamageInfo );
		}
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
		if ( GoDown( e ) ) return;
		if ( PlayerFrom( e.Victim ) is { } gone && _entries.TryGetValue( IdOf( gone ), out var entry ) ) entry.SinceDeath = 0;
		Mark( e.Victim, e.DamageInfo, true );
		if ( Phase != MatchPhase.Play || !e.Victim.IsValid() || e.Victim.GetComponentInParent<EnemySoldier>().IsValid() || PlayerFrom( e.Victim ) is not { } player ) return;
		var id = IdOf( player );
		_bodies[player.GameObject] = id;
		Say( player, "death", NationOf( id ) );
		string gun = null;
		int camo = 0;
		if ( BagOf( player ) is { } bag )
		{
			if ( bag.ActiveItem is Gun held ) (gun, camo) = (held.GunName, held.Camo);
			// They would lie around with Sandbox's own rules
			if ( ClassicRules ) foreach ( var item in bag.Items.ToArray() ) bag.Remove( item );
		}
		Avenge( id, player.GameObject, player.WorldPosition );
		Count( id, player.WorldPosition, e.Instigator, e.DamageInfo );
		if ( HasKillcam && Phase == MatchPhase.Play && e.Instigator.IsValid() && FighterOf( e.Instigator ) is var killer && killer != Guid.Empty && killer != id ) ShowKiller( player, e.Instigator.Root.Id, killer );
		TellDeath( id );
		Leave( player.WorldPosition, gun, camo, id );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void TellDeath( Guid who )
	{
		if ( who == MyId && Current is { } match ) match._deathsInRow++;
	}

	/// <summary>A soldier who isn't a player has died.</summary>
	internal void Lost( EnemySoldier soldier, GameObject attacker, DamageInfo how )
	{
		if ( Phase != MatchPhase.Play || soldier.Fighter == Guid.Empty ) return;
		_bodies[soldier.GameObject] = soldier.Fighter;
		if ( _bots.TryGetValue( soldier.Fighter, out var bot ) ) (bot.Soldier, bot.Back) = (null, BotWait);
		Avenge( soldier.Fighter, soldier.GameObject, soldier.WorldPosition );
		Count( soldier.Fighter, soldier.WorldPosition, attacker, how );
		Leave( soldier.WorldPosition, soldier.GunName, 0, soldier.Fighter );
	}

	/// <summary>What a kill and helping with one are worth.</summary>
	int KillScore => Played == MatchMode.TeamDeathmatch ? 100 : 50;
	int AssistScore => Played switch { MatchMode.FreeForAll => 0, MatchMode.Domination or MatchMode.Headquarters => 10, _ => 20 };
	/// <summary>Who hurt someone in this life of theirs.</summary>
	readonly Dictionary<Guid, HashSet<Guid>> _hurtBy = [];

	void Count( Guid victim, Vector3 at, GameObject source, DamageInfo how )
	{
		var attacker = FighterOf( source ?? how.Attacker );
		Deaths[victim] = Deaths.GetValueOrDefault( victim ) + 1;
		bool own = attacker == victim || attacker == Guid.Empty, friend = !own && IsTeams && TeamOf( attacker ) == TeamOf( victim );
		var loser = own ? victim : attacker;
		int points = own || friend ? 0 : KillScore;
		Scores[loser] = Scores.GetValueOrDefault( loser ) + points;
		if ( !own && !friend )
		{
			var (payback, far) = Honour( attacker, victim, at, how );
			Judge( attacker, victim, how, payback, far );
			Kills[attacker] = Kills.GetValueOrDefault( attacker ) + 1;
			Reward( attacker, KillScore, NameOfWeapon( how.Weapon ), how.Tags.Contains( GunHit.HeadTag ) );
			AddToStreak( attacker, how.Weapon );
			_deathRow.Remove( attacker );
			LeaveBag( attacker, at );
		}
		if ( !own && !friend ) (_killedBy[victim], _lastKillers[victim]) = (attacker, attacker);
		_streaks.Remove( victim );
		_deathRow[victim] = _deathRow.GetValueOrDefault( victim ) + 1;
		Bury( victim, attacker, how );
		if ( _hurtBy.Remove( victim, out var helpers ) )
			foreach ( var helper in helpers.Where( x => x != attacker && Teams.ContainsKey( x ) && !(IsTeams && TeamOf( x ) == TeamOf( victim )) ) )
			{
				Scores[helper] = Scores.GetValueOrDefault( helper ) + AssistScore;
				Assists[helper] = Assists.GetValueOrDefault( helper ) + 1;
				if ( IsTeams ) Reward( helper, AssistScore );
				Did( helper, "ch_assists" );
			}
		CountForGoals( attacker, victim, at, !own && !friend );
		if ( Played == MatchMode.TeamDeathmatch )
		{
			if ( TeamOf( loser ) == Team.Allies ) AlliesScore += points;
			else AxisScore += points;
		}
		string icon = attacker == victim ? "killiconsuicide" : attacker == Guid.Empty ? "killicondied" : how.Tags.Contains( GunHit.MeleeTag ) ? "killiconmelee" : how.Tags.Contains( GunHit.HeadTag ) ? "killiconheadshot" : IconOf( how.Weapon ) ?? "killicondied";
		ShowDead( (int)TeamOf( victim ), at );
		ShowKill( own ? "" : NameOf( attacker ), (int)TeamOf( attacker ), NameOf( victim ), (int)TeamOf( victim ), icon );
		if ( !own && PlayerFrom( source ) is { } killer )
		{
			ShowKilled( killer, NameOf( victim ), own || friend ? 0 : KillScore );
			if ( Bots.TryGetValue( victim, out int number ) && number == Captain ) Salute( killer );
		}
		if ( !own && !friend && Game.Random.Float() < 0.3f && _bots.TryGetValue( attacker, out var bot ) && bot.Soldier.IsValid() ) bot.Soldier.Say( "enemykilled" );
		if ( !HasGoals && (IsTeams ? Math.Max( AlliesScore, AxisScore ) : Scores.GetValueOrDefault( loser )) >= Limit ) Finish();
		else if ( IsTeams && Game.Random.Float() < 0.2f ) _bots.Where( x => x.Key != victim && TeamOf( x.Key ) == TeamOf( victim ) && x.Value.Soldier.IsValid() && x.Value.Soldier.WorldPosition.Distance( at ) < 900 ).Select( x => x.Value.Soldier ).FirstOrDefault()?.Say( "friendlost" );
	}

	/// <summary>The picture of whatever somebody was killed with.</summary>
	static string IconOf( GameObject weapon ) => weapon.IsValid() && weapon.GetComponent<SupportFire>() is { } support ? support.Icon : Mount?.GetGun( NameOfWeapon( weapon ) )?.Weapon.KillIcon;
	static string NameOfWeapon( GameObject weapon ) => !weapon.IsValid() ? null : weapon.GetComponent<Held>()?.GunName ?? weapon.GetComponent<Grenade>()?.GunName ?? weapon.GetComponent<Charge>()?.GunName ?? weapon.GetComponent<GunProjectile>()?.GunName ?? weapon.GetComponent<EnemySoldier>()?.GunName;

	/// <summary>Let everyone hear the voice of a player's soldier.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Say( PlayerController player, string what, string nation )
	{
		if ( player.IsValid() && SoldierSystem.Looks && Mount?.Sounds is { } sounds ) sounds.Play( sounds.AnyOf( $"generic_{what}_{VoiceOf( nation )}_" ), player.GameObject, Vector3.Up * 60 );
	}
}
