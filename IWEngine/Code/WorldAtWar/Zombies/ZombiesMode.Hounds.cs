namespace IWEngine.WorldAtWar;

// Rounds of hellhounds, on the host
public sealed partial class ZombiesMode
{
	const string Hound = "hellhound", Lightning = "maps/zombie/fx_zombie_dog_lightning_buildup";
	/// <summary>How far a strike shakes the ground.</summary>
	const float QuakeRange = 1000, QuakePower = 0.03f;
	/// <summary>Nobody has to wait for one that has further to run than this.</summary>
	const float LongRun = 2500;

	/// <summary>Everyone can see that this round has hounds, by the fog.</summary>
	[Sync( SyncFlags.FromHost )] internal bool HasHounds { get; private set; }
	/// <summary>The fog of a round with hounds is out.</summary>
	[Sync( SyncFlags.FromHost )] internal bool IsFoggy { get; private set; }

	/// <summary>A hound on its way, and whoever it's after.</summary>
	sealed record Strike( Vector3 At, GameObject Prey, TimeUntil Out );

	readonly List<Strike> _strikes = [];
	readonly List<(TimeUntil When, string Sound)> _calls = [];
	readonly Dictionary<Guid, int> _hunted = [];
	int _nextHounds, _houndTime, _houndCount, _strays;
	Vector3 _lastStrike, _lastHound;
	bool _houndsOver;
	TimeUntil _houndsRest, _fogGoes;

	bool MapHasHounds => Map is { Layout.Hounds.Length: > 0 };

	void ForgetHounds()
	{
		_strikes.Clear();
		_calls.Clear();
		_hunted.Clear();
		(_nextHounds, _houndTime, _strays, HasHounds, IsFoggy, _houndsOver) = (0, 0, 0, false, false, false);
	}

	[ConCmd( "waw.hounds", Help = "Make the next round of Zombies Mode a round of hellhounds. Shi No Numa and Der Riese have them." )]
	public static void CallHounds()
	{
		if ( Current is not { IsPlaying: true } mode || !Networking.IsHost ) return;
		mode._nextHounds = mode.Phase == RoundPhase.Break ? mode.Round : mode.Round + 1;
	}

	/// <summary>Begin a round of hounds if it's time for one.</summary>
	bool StartHounds()
	{
		_strays = 0;
		_strikes.Clear();
		if ( !MapHasHounds ) return false;
		if ( _nextHounds == 0 ) _nextHounds = HoundRules.First( Round );
		if ( Round != _nextHounds ) return false;
		_nextHounds = HoundRules.Next( Round );
		_houndTime++;
		_hunted.Clear();
		(HasHounds, IsFoggy, _houndsOver) = (true, true, false);
		_left = _houndCount = HoundRules.Count( _houndTime, Alive( Scene ).Count() );
		_nextZombie = HoundRules.Warning;
		Announce( "dark_sting" );
		Announce( "dog_round_start" );
		_calls.Add( (1, "ann_vox_dog_left") );
		_calls.Add( (1, "ann_vox_dog_right") );
		_calls.Add( (8.5f, "ann_vox_dog_start") );
		TalkAboutHounds();
		return true;
	}

	/// <summary>Things that go on however the round is.</summary>
	void TendHounds()
	{
		foreach ( var call in _calls.Where( x => x.When ).ToArray() )
		{
			_calls.Remove( call );
			Announce( call.Sound );
		}
		if ( IsFoggy && _houndsOver && _fogGoes ) IsFoggy = false;
		foreach ( var strike in _strikes.Where( x => x.Out ).ToArray() )
		{
			_strikes.Remove( strike );
			Release( strike );
		}
	}

	/// <returns>Whether the round is over.</returns>
	bool FightHounds()
	{
		if ( _houndsOver ) return _houndsRest;
		if ( _horde.Count > 0 ) _lastHound = _horde[0].Zombie.WorldPosition;
		int about = _horde.Count + _strikes.Count;
		if ( _left > 0 )
		{
			if ( !_nextZombie || about >= Math.Max( 1, Alive( Scene ).Count( x => !IsDown( x ) ) ) * HoundRules.AtOnce ) return false;
			if ( !SendHound() )
			{
				_nextZombie = 0.5f;
				return false;
			}
			_left--;
			_nextZombie = HoundRules.Delay( _houndTime, 1 - (float)_left / Math.Max( 1, _houndCount ) );
			return false;
		}
		if ( about > 0 ) return false;
		_houndsOver = true;
		_houndsRest = HoundRules.Aftermath;
		_fogGoes = HoundRules.FogStays;
		Announce( "bright_sting" );
		if ( HasMagic ) PowerUp.Drop( Scene, _lastHound, PowerUpKind.MaxAmmo );
		return false;
	}

	/// <summary>Now and then one comes along with ordinary zombies.</summary>
	bool SendStray()
	{
		if ( !MapHasHounds || !HoundRules.Strays( Map.Map, Round, _strays ) ) return false;
		if ( _horde.Count( x => x.Zombie.IsHound ) + _strikes.Count >= HoundRules.MostStrays || !SendHound() ) return false;
		_strays++;
		return true;
	}

	/// <summary>Let lightning strike somewhere around whoever has had the fewest after them.</summary>
	bool SendHound()
	{
		var prey = Alive( Scene ).Where( x => !IsDown( x ) && !IsSafe( x ) ).OrderBy( x => _hunted.GetValueOrDefault( IdOf( x ) ) ).FirstOrDefault();
		if ( !prey.IsValid() || FindLair( prey ) is not { } place ) return false;
		_hunted[IdOf( prey )] = _hunted.GetValueOrDefault( IdOf( prey ) ) + 1;
		_lastStrike = place;
		_strikes.Add( new( place, prey.GameObject, HoundRules.Strike + HoundRules.StepOut ) );
		ShowStrike( place );
		return true;
	}

	/// <summary>
	/// One of the map's places for them, not too close and not too far. They could jump out of yards that are still shut,
	/// but the game doesn't let them start there.
	/// </summary>
	Vector3? FindLair( PlayerController prey )
	{
		if ( Map is not { Layout: { } layout, Nodes: { } nodes } || nodes.To( prey.WorldPosition, prey.GameObject, true ) is not { } way ) return null;
		var (from, to, level) = HoundRules.Room( Map.Map );
		var open = layout.Hounds.Select( x => (At: x, Far: x.Distance( prey.WorldPosition ), Cost: nodes.CostFrom( way, x )) ).Where( x => x.Cost < LongRun && x.Far > from ).ToArray();
		var near = open.Where( x => x.Far < to && MathF.Abs( x.At.z - prey.WorldPosition.z ) <= level && x.At != _lastStrike ).OrderBy( _ => Game.Random.Float() );
		foreach ( var (at, _, _) in near.Concat( open.OrderBy( x => x.Far ) ) )
			if ( Scene.NavMesh.GetClosestPoint( at, 80 ) is { } feet && nodes.Choose( way, feet, 0, out bool straight ) >= 0 && !straight ) return feet;
		return null;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowStrike( Vector3 place ) => _ = Gather( place );

	static async Task Gather( Vector3 place )
	{
		if ( Application.IsDedicatedServer || Current is not { } mode ) return;
		var scene = mode.Scene;
		Effects.Play( scene, Lightning, place );
		Mount?.Sounds?.PlayAt( "pre_spawn", place );
		await GameTask.DelaySeconds( HoundRules.Strike );
		if ( !scene.IsValid() || Mount?.Sounds is not { } sounds ) return;
		sounds.PlayAt( "bolt", place );
		sounds.PlayAt( "spawn", place );
		if ( scene.Camera is { } camera && camera.WorldPosition.Distance( place ) is < QuakeRange and var far ) camera.AddPunch( Angles.Random * QuakePower * (1 - far / QuakeRange), 1, 0.4f );
	}

	/// <summary>It's there, and already running.</summary>
	void Release( Strike strike )
	{
		if ( Phase != RoundPhase.Fight ) return;
		var turn = strike.Prey.IsValid() ? (strike.Prey.WorldPosition - strike.At).WithZ( 0 ) : Vector3.Forward;
		var body = GameObject.GetPrefab( WarZombie.PrefabOf( Hound ) )?.Clone( new Transform( strike.At, turn.Length > 1 ? Rotation.LookAt( turn ) : Rotation.Identity ) );
		if ( !body.IsValid() || body.GetComponent<WarZombie>() is not { } zombie )
		{
			body?.Destroy();
			_left++;
			return;
		}
		body.Flags |= GameObjectFlags.NotSaved;
		zombie.Join( Round, strike.Prey, HoundRules.Health( Map?.Map, _houndTime ) );
		body.NetworkSpawn();
		_horde.Add( new Hunter { Zombie = zombie } );
	}
}
