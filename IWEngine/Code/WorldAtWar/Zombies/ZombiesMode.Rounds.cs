namespace IWEngine.WorldAtWar;

// Sending zombies, on the host
public sealed partial class ZombiesMode
{
	const float FirstBreak = 8, LongBreak = 10, OverTime = 12, DeathCheck = 0.5f;
	/// <summary>How far from their prey zombies appear where the map says nothing about that.</summary>
	const float Nearest = 500, Nearer = 250, Farthest = 1800;
	const int SpawnTries = 24;
	/// <summary>Zombies come out no closer than this, at one of so many places nearby.</summary>
	const float SpawnNear = 100;
	const int SpawnPlaces = 8;
	/// <summary>Zombies that don't get anywhere for this long start over somewhere else.</summary>
	const float LostTime = 20, LostDistance = 400, Progress = 40;

	sealed class Hunter
	{
		public WarZombie Zombie;
		public float Best = float.MaxValue;
		public TimeSince SinceProgress = 0;
	}

	readonly List<Hunter> _horde = [];
	int _left;
	TimeUntil _wait, _nextZombie, _nextLook;
	TimeSince _sinceAlive;

	void Begin()
	{
		_ends = false;
		ClearHorde();
		Forget();
		ResetMap();
		Round = Math.Max( 1, FirstRound );
		Phase = RoundPhase.Break;
		_wait = FirstBreak;
		_sinceAlive = 0;
		GoToStart();
		Announce( "mx_zombie_wave_1" );
		Greet();
		if ( Map?.Layout is { Speakers.Length: > 0 } ) TellAll( "pa_level_start", 2 );
	}

	void Stop()
	{
		_ends = false;
		ClearHorde();
		Forget();
		ResetMap();
		Phase = RoundPhase.Off;
		Round = 0;
	}

	void ClearHorde()
	{
		foreach ( var hunter in _horde.Where( x => x.Zombie.IsValid() ) ) hunter.Zombie.GameObject.Destroy();
		_horde.Clear();
		ForgetHounds();
		foreach ( var thing in Scene.GetAllComponents<PowerUp>().ToArray() ) thing.GameObject.Destroy();
	}

	void StartRound()
	{
		Phase = RoundPhase.Fight;
		Announce( "chalk" );
		_dropsLeft = DropsPerRound;
		_boardPay.Clear();
		AwardGrenades();
		if ( StartHounds() ) return;
		_left = RoundRules.Count( Round, Alive( Scene ).Count() );
		_nextZombie = 0;
	}

	void Fight()
	{
		_horde.RemoveAll( x => !x.Zombie.IsValid() || x.Zombie.IsDying );
		if ( _nextLook ) FindLost();
		if ( HasHounds )
		{
			if ( FightHounds() ) EndRound();
			return;
		}
		if ( _left > 0 )
		{
			if ( !_nextZombie || _horde.Count >= RoundRules.MostAlive ) return;
			_nextZombie = RoundRules.SpawnDelay( Round );
			if ( SendStray() || Send() ) _left--;
			return;
		}
		if ( _strikes.Count > 0 ) return;
		if ( _horde.Count == 1 && RoundRules.LastSprints( Round ) ) _horde[0].Zombie.Hurry();
		if ( _horde.Count == 0 ) EndRound();
	}

	void EndRound()
	{
		(HasHounds, IsFoggy) = (false, false);
		Round++;
		BringBack();
		Phase = RoundPhase.Break;
		_wait = LongBreak;
		Announce( "round_over" );
	}

	void CheckForSurvivors()
	{
		var alive = Alive( Scene ).ToArray();
		if ( alive.Any( x => !IsDown( x ) || GetsUp( x ) ) ) _sinceAlive = 0;
		if ( _sinceAlive >= (alive.Length > 0 ? LastFall : DeathCheck) ) Finish();
	}

	void Finish()
	{
		Phase = RoundPhase.Over;
		_wait = OverTime;
		ClearHorde();
		Announce( "mx_game_over" );
	}

	/// <summary>Give those who can't get to anyone another chance.</summary>
	void FindLost()
	{
		_nextLook = 1;
		foreach ( var hunter in _horde.ToArray() )
		{
			if ( Prey( hunter.Zombie.WorldPosition ) is not { } prey ) return;
			float distance = prey.WorldPosition.Distance( hunter.Zombie.WorldPosition );
			if ( distance < hunter.Best - Progress || distance < LostDistance || hunter.Zombie.IsAtWindow || hunter.Zombie.IsCrossing )
			{
				hunter.Best = distance;
				hunter.SinceProgress = 0;
			}
			if ( hunter.SinceProgress < LostTime ) continue;
			// Someone who runs away also leaves them behind
			if ( IsSeen( hunter.Zombie.WorldPosition ) && hunter.SinceProgress < LostTime * 3 ) continue;
			hunter.Zombie.GameObject.Destroy();
			_horde.Remove( hunter );
			_left++;
		}
	}

	/// <summary>The nearest player to go after, or null.</summary>
	internal GameObject Prey( Vector3 from ) => Alive( Scene ).Where( x => !IsSafe( x ) && !IsDown( x ) ).OrderBy( x => x.WorldPosition.DistanceSquared( from ) ).FirstOrDefault()?.GameObject;

	/// <summary>Whether someone can be gone after right now.</summary>
	internal bool IsFairGame( GameObject who ) => PlayerFrom( who ) is { } player && !IsSafe( player ) && !IsDown( player );

	/// <summary>Every map has its own undead.</summary>
	string Breed => Map?.Map switch { "shi_no_numa" => "sumpf", "der_riese" => "factory", _ => "nacht" };

	string _prepared;

	/// <summary>Get the horde ready on every machine, during the wait before the first round.</summary>
	async void PrepareHorde()
	{
		if ( _prepared == Breed ) return;
		_prepared = Breed;
		try
		{
			await GameMount.ReadyAsync();
			bool hounds = MapHasHounds;
			await WarZombie.Prepare( Breed );
			if ( hounds ) await WarZombie.Prepare( Hound, true );
		}
		catch ( Exception e )
		{
			Mount?.LogWarning( $"Couldn't get the horde ready: {e.Message}" );
		}
	}

	bool Send()
	{
		var prefab = GameObject.GetPrefab( WarZombie.PrefabOf( Breed ) );
		if ( !prefab.IsValid() || FindPlace() is not { } place ) return false;

		var body = prefab.Clone( new Transform( place.At, Rotation.FromYaw( place.Yaw ) ) );
		if ( body.GetComponent<WarZombie>() is not { } zombie )
		{
			body.Destroy();
			return false;
		}
		body.Flags |= GameObjectFlags.NotSaved;
		zombie.Join( Round, RoundRules.Pace( Round ), place.Rises );
		body.NetworkSpawn();
		_horde.Add( new Hunter { Zombie = zombie } );
		return true;
	}

	/// <summary>Somewhere to walk from: one of the map's own places, or else somewhere out of sight if there is such a place.</summary>
	SpawnPlan FindPlace()
	{
		var players = Alive( Scene ).ToArray();
		if ( players.Length == 0 || !Scene.NavMesh.IsEnabled ) return null;
		var placed = StartPoint.For( Scene, GameMount.Id, Team.None, true, true ).Select( x => new SpawnPlan( Scene.NavMesh.GetClosestPoint( x.Position, 80 ) ?? x.Position, x.Rotation.Yaw(), true, false ) ).ToArray();
		if ( Map is { Layout: { Spawns.Length: > 0 } layout, Nodes: { } nodes } )
		{
			var own = placed.Length > 0 && !StartPoint.KeepsOthers ? placed : [.. placed, .. layout.Spawns];
			// Those that were placed may all be behind shut doors
			return FindOwnPlace( players, own, nodes ) ?? (own == placed ? FindOwnPlace( players, layout.Spawns, nodes ) : null);
		}
		if ( placed.Length > 0 && !(StartPoint.KeepsOthers && Game.Random.Float() < 0.5f) )
		{
			var open = placed.Where( x => players.Min( y => y.WorldPosition.Distance( x.At ) ) > SpawnNear && players.Any( y => CanWalk( x.At, y.WorldPosition ) ) ).ToArray();
			if ( open.Length > 0 ) return Game.Random.FromArray( open );
		}
		SpawnPlan found = null;
		float best = 0;
		for ( int i = 0; i < SpawnTries; i++ )
		{
			var prey = Game.Random.FromArray( players ).WorldPosition;
			if ( Scene.NavMesh.GetRandomPoint( prey, Farthest ) is not { } point ) continue;
			float distance = players.Min( x => x.WorldPosition.Distance( point ) );
			if ( distance < Nearer || !CanWalk( point, prey ) ) continue;
			var place = new SpawnPlan( point, Game.Random.Float( 360 ), true, false );
			bool far = distance >= Nearest;
			if ( far && !IsSeen( point ) ) return place;
			float score = far ? 1 : distance / Nearest;
			if ( score <= best ) continue;
			(found, best) = (place, score);
		}
		return found;
	}

	/// <summary>One of those with the shortest ways to someone. Shut doors make ways longer, or cut them off.</summary>
	SpawnPlan FindOwnPlace( PlayerController[] players, SpawnPlan[] places, PathNodes nodes )
	{
		var ways = players.Where( x => !IsDown( x ) ).Select( x => nodes.To( x.WorldPosition, x.GameObject ) ).Where( x => x is not null ).ToArray();
		var open = places.Where( x => players.Min( y => y.WorldPosition.Distance( x.At ) ) > SpawnNear ).Select( x => (Place: x, Cost: ways.Select( y => nodes.CostFrom( y, x.At ) ).DefaultIfEmpty( float.PositiveInfinity ).Min()) )
			.Where( x => float.IsFinite( x.Cost ) ).OrderBy( x => x.Cost ).Take( SpawnPlaces ).OrderBy( _ => Game.Random.Float() );
		foreach ( var (place, _) in open )
			if ( Scene.NavMesh.GetClosestPoint( place.At, 80 ) is { } feet && ways.Any( x => nodes.Choose( x, feet, 0, out bool _ ) >= 0 ) ) return place with { At = feet };
		return null;
	}

	bool CanWalk( Vector3 from, Vector3 to ) =>
		Scene.NavMesh.CalculatePath( new Sandbox.Navigation.CalculatePathRequest { Start = from, Target = to } ) is { IsValid: true, Status: Sandbox.Navigation.NavMeshPathStatus.Complete };

	bool IsSeen( Vector3 place ) => Alive( Scene ).Any( x =>
	{
		var eye = x.EyeTransform;
		var chest = place + Vector3.Up * 45;
		return Vector3.Dot( eye.Forward, (chest - eye.Position).Normal ) > 0.3f && !Scene.Trace.Ray( eye.Position, chest ).IgnoreDynamic().IgnoreKeyframed().WithoutTags( "trigger", "playerclip" ).Run().Hit;
	} );
}
