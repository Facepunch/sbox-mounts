namespace WorldAtWar;

/// <summary>Shows the effects and plays the sounds that belong to a map, as far as they're close enough to matter. Every machine does this for itself.</summary>
[Hide]
public sealed class MapLife : Component
{
	const float LookTime = 0.1f, SightRange = 2600, FarSightRange = 14000, Slack = 1.15f;
	/// <summary>Not all at once, as that would be felt.</summary>
	const int MostEffects = 80, NewEffects = 4;
	const float MostWarmth = 5, HearSlack = 1.1f, BumpHeight = 64, BumpSpeed = 20;
	/// <summary>What can be seen from far away.</summary>
	static string[] FarNames => ["plume", "distant", "column", "stack", "moon", "battlesmoke", "smokebank", "fog_rolling"];

	sealed class Sight
	{
		public PlacedEffect Plan;
		public float Range;
		public LiveEffect Live;
		public TimeUntil Next;
		/// <summary>It's over, and won't come back.</summary>
		public bool Spent;
	}

	sealed class Noise
	{
		public PlacedSound Plan;
		public float Range;
		public SoundHandle Handle;
		public TimeUntil Next;
		public bool Spent;
	}

	internal ScenePlan Plan { get; set; }
	/// <summary>Where things rattle, from where each of them is.</summary>
	internal Vector3[][][] Bumps { get; set; } = [];

	readonly List<Sight> _sights = [];
	readonly List<Noise> _noises = [];
	readonly HashSet<(PlayerController, int)> _touched = [];
	SoundHandle _wind;
	TimeUntil _look, _haunt;
	TimeSince _sincePower = 1000;
	bool _powered, _checked;

	internal int Seen => _sights.Count( x => x.Live is { Done: false } );
	internal int Heard => _noises.Count( x => x.Handle.IsValid() );

	static SoundLibrary Sounds => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds;

	protected override void OnStart()
	{
		if ( Plan is null || Application.IsDedicatedServer ) return;
		// Maps are built while another clock runs
		(_look, _haunt, _sincePower) = (0, 5, 1000);
		foreach ( var plan in Plan.Effects.Where( x => EffectSystem.Has( x.Name ) ) ) _sights.Add( new() { Plan = plan, Range = FarNames.Any( plan.Name.Contains ) ? FarSightRange : SightRange, Next = 0 } );
		foreach ( var plan in Plan.Sounds.Where( x => Sounds?.Has( x.Name ) == true ) ) _noises.Add( new() { Plan = plan, Range = Sounds.ReachOf( plan.Name ), Next = Game.Random.Float( plan.Least, plan.Most ) } );
	}

	protected override void OnUpdate()
	{
		if ( Plan is null || Application.IsDedicatedServer || !_look || !Scene.Camera.IsValid() ) return;
		_look = LookTime;
		bool powered = ZombiesMode.Current is { IsPowered: true };
		if ( powered != _powered || !_checked )
		{
			_powered = powered;
			// Someone who joins later has missed the start of it
			_sincePower = _checked ? 0 : 1000;
			_checked = true;
			foreach ( var noise in _noises.Where( x => x.Plan.Power != PowerNeed.None ) ) (noise.Spent, noise.Next) = (_sincePower > 100 && noise.Plan.Most <= 0, noise.Plan.Delay + Game.Random.Float( 0, noise.Plan.Most ));
			foreach ( var sight in _sights.Where( x => x.Plan.Power != PowerNeed.None ) ) sight.Spent = false;
		}
		Look( Scene.Camera.WorldPosition );
		Listen( Sound.Listener.Position );
		Haunt( Sound.Listener.Position );
		Bump();
	}

	bool IsDue( PowerNeed need, float delay ) => need switch { PowerNeed.On => _powered && _sincePower >= delay, PowerNeed.Off => !_powered, _ => true };

	void Look( Vector3 eye )
	{
		foreach ( var sight in _sights )
		{
			if ( sight.Live is not { } live ) continue;
			if ( live.Done )
			{
				sight.Live = null;
				sight.Spent = sight.Plan.Every <= 0;
			}
			else if ( !IsDue( sight.Plan.Power, sight.Plan.Delay ) ) live.Stop();
			else if ( sight.Plan.At.Position.Distance( eye ) > sight.Range * Slack )
			{
				live.Clear();
				sight.Live = null;
			}
		}
		int room = MostEffects - _sights.Count( x => x.Live is not null ), started = 0;
		if ( room <= 0 ) return;
		foreach ( var sight in _sights.Where( x => x.Live is null && !x.Spent && x.Next && IsDue( x.Plan.Power, x.Plan.Delay ) ).Select( x => (Sight: x, Distance: x.Plan.At.Position.Distance( eye )) ).Where( x => x.Distance < x.Sight.Range ).OrderBy( x => x.Distance ).Select( x => x.Sight ).Take( room ).ToArray() )
		{
			if ( started >= NewEffects ) return;
			sight.Next = sight.Plan.Every;
			sight.Live = EffectSystem.PlayScenery( Scene, sight.Plan.Name, sight.Plan.At, sight.Plan.Every );
			if ( sight.Live is null || sight.Plan.Every > 0 ) continue;
			started++;
			sight.Live.Warm( MathF.Min( sight.Plan.Age, MostWarmth ) );
		}
	}

	void Listen( Vector3 ear )
	{
		if ( Sounds is not { } sounds ) return;
		foreach ( var noise in _noises )
		{
			bool due = IsDue( noise.Plan.Power, noise.Plan.Delay );
			float distance = noise.Plan.At.Distance( ear );
			if ( noise.Plan.Loops )
			{
				if ( noise.Handle is { } handle && (!due || distance > noise.Range * HearSlack || !handle.IsPlaying) )
				{
					handle.Stop( 0.3f );
					noise.Handle = null;
				}
				else if ( noise.Handle is null && due && distance < noise.Range ) noise.Handle = sounds.Play( noise.Plan.Name, GameObject, WorldTransform.PointToLocal( noise.Plan.At ) );
				continue;
			}
			if ( !due || noise.Spent || !noise.Next ) continue;
			if ( noise.Plan.Most > 0 ) noise.Next = Game.Random.Float( noise.Plan.Least, noise.Plan.Most );
			else noise.Spent = true;
			if ( distance > noise.Range ) continue;
			sounds.PlayAt( noise.Plan.Name, noise.Plan.At );
			if ( noise.Plan.Effect is { } effect ) EffectSystem.Play( Scene, effect, noise.Plan.At );
		}
	}

	void Haunt( Vector3 ear )
	{
		if ( Plan.Wind is { } wind && _wind is not { IsPlaying: true } ) _wind = Sounds?.StartFlat( wind );
		if ( Plan.Haunting is not { } haunting || !_haunt ) return;
		_haunt = Game.Random.Float( haunting.Least, haunting.Most );
		Sounds?.PlayAt( haunting.Sound, ear + Rotation.FromYaw( Game.Random.Float( 360 ) ).Forward * Game.Random.Float( haunting.Near, haunting.Far ) );
	}

	void Bump()
	{
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			var feet = player.WorldPosition;
			for ( int i = 0; i < Bumps.Length; i++ )
			{
				var at = Plan.Bumps[i].Area.At.Position;
				bool touches = at.Distance( feet ) < 300 && Trap.IsIn( Bumps[i], at, feet, BumpHeight, Trap.Body );
				if ( !touches ) _touched.Remove( (player, i) );
				else if ( player.Velocity.Length > BumpSpeed && _touched.Add( (player, i) ) ) Sounds?.PlayAt( Plan.Bumps[i].Sound, at );
			}
		}
	}

	protected override void OnDestroy()
	{
		foreach ( var sight in _sights ) sight.Live?.Clear();
		foreach ( var noise in _noises ) noise.Handle?.Stop();
		_wind?.Stop();
	}
}
