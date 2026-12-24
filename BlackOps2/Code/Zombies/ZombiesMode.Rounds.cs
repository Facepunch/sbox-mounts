namespace BlackOps2;

// Sending zombies, on the host
public sealed partial class ZombiesMode
{
	const float FirstBreak = 5, LongBreak = 10, OverTime = 12, DeathCheck = 0.5f;
	/// <summary>How far from their prey zombies appear.</summary>
	const float Nearest = 500, Nearer = 250, Farthest = 1800;
	const int SpawnTries = 24;
	/// <summary>Floors further apart than this take climbing, which looks odd.</summary>
	const float SameFloor = 120;
	/// <summary>Zombies that don't get anywhere for this long start over somewhere else.</summary>
	const float LostTime = 15, LostDistance = 400, Progress = 40;

	sealed class Hunter
	{
		public Zombie Zombie;
		public float Best = float.MaxValue;
		public TimeSince SinceProgress = 0;
	}

	readonly List<Hunter> _horde = [];
	readonly List<GameObject> _machines = [];
	int _left;
	TimeUntil _wait, _nextZombie, _nextLook;
	TimeSince _sinceAlive;

	void Begin()
	{
		ClearHorde();
		Forget();
		ForgetPower();
		Boards.Clear();
		_ends = false;
		Round = Math.Max( 1, FirstRound );
		Phase = RoundPhase.Break;
		_wait = FirstBreak;
		_sinceAlive = 0;
		StartMap();
		// On the game's own maps they come down anew
		if ( Map is not null ) RemoveMachines();
		if ( PlacesMachines && !_machines.Any( x => x.IsValid() ) ) PlaceMachines();
		Announce( "mus_zombie_round_start" );
	}

	void Stop()
	{
		ClearHorde();
		Forget();
		RemoveMachines();
		ForgetBuilds();
		ForgetPower();
		Boards.Clear();
		Phase = RoundPhase.Off;
		_ends = false;
		Round = 0;
	}

	void RemoveMachines()
	{
		foreach ( var machine in _machines.Where( x => x.IsValid() ) ) machine.Destroy();
		_machines.Clear();
		_boxPlaces.Clear();
		_arrivals.Clear();
		_coming.Clear();
	}

	void ClearHorde()
	{
		foreach ( var hunter in _horde.Where( x => x.Zombie.IsValid() ) ) hunter.Zombie.GameObject.Destroy();
		_horde.Clear();
		foreach ( var thing in Scene.GetAllComponents<PowerUp>().ToArray() ) thing.GameObject.Destroy();
	}

	void StartRound()
	{
		Phase = RoundPhase.Fight;
		_left = RoundRules.Count( Round, Alive( Scene ).Count() );
		_dropsLeft = DropsPerRound;
		_boardPay.Clear();
		AwardGrenades();
		_nextZombie = 0;
	}

	void Fight()
	{
		_horde.RemoveAll( x => !x.Zombie.IsValid() || x.Zombie.IsDying );
		if ( _nextLook ) FindLost();
		if ( _left > 0 )
		{
			if ( Uses( Cheat.Quiet ) || !_nextZombie || _horde.Count >= RoundRules.MostAlive ) return;
			_nextZombie = RoundRules.SpawnDelay( Round );
			if ( Send() ) _left--;
			return;
		}
		if ( _horde.Count > 0 ) return;
		Round++;
		BringBack();
		AwardLives();
		Phase = RoundPhase.Break;
		_wait = LongBreak;
		Announce( "mus_zombie_round_over" );
	}

	void CheckForSurvivors()
	{
		var alive = Alive( Scene ).ToArray();
		if ( alive.Any( x => !IsDown( x ) || HealthOf( x ).GetsUp || HealthOf( x ).Haunts ) ) _sinceAlive = 0;
		if ( _sinceAlive >= (alive.Length > 0 ? LastFall : DeathCheck) ) Finish();
	}

	void Finish()
	{
		Phase = RoundPhase.Over;
		_wait = OverTime;
		ClearHorde();
		Announce( "mus_zombie_game_over" );
	}

	/// <summary>Give those who can't get to anyone another chance.</summary>
	void FindLost()
	{
		_nextLook = 1;
		if ( AreFrozen ) return;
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
	internal GameObject Prey( Vector3 from ) => Alive( Scene ).Where( x => !IsSafe( x ) && !IsDown( x ) && !IsHidden( x.GameObject ) ).OrderBy( x => x.WorldPosition.DistanceSquared( from ) ).FirstOrDefault()?.GameObject;

	static string[] Kinds => Horde switch { Horde.TranZit => ["transit"], Horde.Nuketown => ["nuketown"], Horde.Hazmat => ["nuketown_hazmat"], _ => ["transit", "nuketown", "nuketown_hazmat"] };

	Horde? _prepared;

	/// <summary>Get the horde ready on every machine, during the wait before the first round.</summary>
	async void PrepareHorde()
	{
		if ( _prepared == Horde ) return;
		_prepared = Horde;
		try
		{
			await Sandbox.Mounting.Directory.Mount( GameMount.Id );
			foreach ( var kind in Kinds ) await Zombie.Prepare( kind );
		}
		catch ( Exception e )
		{
			Mount?.LogWarning( $"Couldn't get the horde ready: {e.Message}" );
		}
	}

	bool Send()
	{
		var prefab = GameObject.GetPrefab( Zombie.PrefabOf( Game.Random.FromArray( Kinds ) ) );
		if ( !prefab.IsValid() || FindPlace() is not { } place ) return false;

		var body = prefab.Clone( new Transform( place, Rotation.FromYaw( Game.Random.Float( 360 ) ) ) );
		if ( body.GetComponent<Zombie>() is not { } zombie )
		{
			body.Destroy();
			return false;
		}
		body.Flags |= GameObjectFlags.NotSaved;
		zombie.Join( Round, RoundRules.Pace( Round ) );
		body.NetworkSpawn();
		_horde.Add( new Hunter { Zombie = zombie } );
		return true;
	}

	/// <summary>Somewhere to walk from, out of sight if there is such a place.</summary>
	Vector3? FindPlace()
	{
		var players = Alive( Scene ).ToArray();
		if ( players.Length == 0 || !Scene.NavMesh.IsEnabled ) return null;
		// The game's own maps have places for this
		if ( Map?.Layout.Risers.Length > 0 ) return FindRiser( players );
		Vector3? found = null;
		float best = 0;
		for ( int i = 0; i < SpawnTries; i++ )
		{
			var prey = Game.Random.FromArray( players ).WorldPosition;
			if ( Scene.NavMesh.GetRandomPoint( prey, Farthest ) is not { } point ) continue;
			float distance = players.Min( x => x.WorldPosition.Distance( point ) );
			if ( distance < Nearer || !CanWalk( point, prey ) ) continue;
			bool far = distance >= Nearest, level = MathF.Abs( point.z - prey.z ) < SameFloor;
			if ( far && level && !IsSeen( point ) ) return point;
			float score = (level ? 2 : 0) + (far ? 1 : distance / Nearest);
			if ( score <= best ) continue;
			(found, best) = (point, score);
		}
		return found;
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
