using ModernWarfareTwo.Formats;

namespace ModernWarfareTwo;

/// <summary>An effect that's going on somewhere.</summary>
sealed class LiveEffect
{
	const int Forever = int.MaxValue, DeepestChild = 4;
	/// <summary>How often a trail gets another point.</summary>
	const float TrailStep = 0.03f;

	readonly EffectSystem _system;
	readonly ZoneEffect _source;
	readonly Func<Transform?> _follow;
	readonly int _depth;
	readonly float[] _next;
	readonly int[] _left;
	/// <summary>It starts anew after so many seconds, or never when this is 0.</summary>
	readonly float _repeat;
	/// <summary>What it shows lasts just until then. Each has to go in the same moment as the next one comes, or it blinks.</summary>
	readonly bool _takesTurns;
	float _nextRepeat;
	float _age;
	bool _stopped;

	public readonly List<EffectParticle> Particles = [];
	/// <summary>How much brighter its lights are than in the game, whose maps are all dark.</summary>
	public float Power = 1;
	/// <summary>What it shows stays for at least this long, in seconds.</summary>
	public readonly float LeastLife;
	/// <summary>It belongs to the map.</summary>
	public readonly bool IsScenery;
	/// <summary>It's there to hide people.</summary>
	public bool Hides => _source.Name.Contains( "smoke_grenade", StringComparison.OrdinalIgnoreCase );
	public Transform Place { get; private set; }
	public Scene Scene => _system.Scene;
	public bool Done => _stopped && Particles.Count == 0;

	public LiveEffect( EffectSystem system, ZoneEffect source, Transform place, Func<Transform?> follow, int depth, float leastLife = 0, bool scenery = false, float repeat = 0 )
	{
		const float Close = 0.1f, Spare = 0.02f;
		if ( CanRepeat( source ) ) _repeat = _nextRepeat = repeat;
		_takesTurns = _repeat > 0 && source.Elements.All( x => x.Life.Width == 0 && MathF.Abs( x.Life.Base - _repeat ) <= _repeat * Close );
		LeastLife = _takesTurns ? _repeat + Spare : leastLife;
		IsScenery = scenery;
		(_system, _source, Place, _follow, _depth) = (system, source, place.WithScale( 1 ), follow, depth);
		_next = new float[source.Elements.Length];
		_left = new int[source.Elements.Length];
		for ( int i = 0; i < source.Elements.Length; i++ )
		{
			var element = source.Elements[i];
			if ( i < source.Looping ) _left[i] = element.SpawnB;
			else if ( i < source.Looping + source.OneShot ) Burst( element );
			else _next[i] = Distance( element );
			if ( element.Shape == EffectShape.Trail ) _left[i] = _left[i] == Forever ? Forever : (int)(MathF.Max( 1, i < source.Looping ? element.SpawnA * element.SpawnB / 1000f : 1 ) / TrailStep);
		}
	}

	/// <summary>Whether it can start anew by itself: all of it appears at once.</summary>
	public static bool CanRepeat( ZoneEffect source ) => source.Looping == 0 && source.OneShot == source.Elements.Length;

	void Burst( ZoneEffectElement element, float age = 0 )
	{
		for ( int n = element.SpawnA + (int)(element.SpawnB * Game.Random.Float() + 0.5f); n > 0; n-- ) Add( element, age );
	}

	void Repeat()
	{
		if ( _age < _nextRepeat ) return;
		float late = (_age - _nextRepeat) % _repeat;
		_nextRepeat = _age - late + _repeat;
		if ( _takesTurns )
		{
			foreach ( var particle in Particles ) particle.Object?.Delete();
			Particles.Clear();
		}
		foreach ( var element in _source.Elements ) Burst( element, late );
	}

	static float Distance( ZoneEffectElement element ) => MathF.Max( 1, element.EmitDistance.At( Game.Random.Float() ) );

	/// <summary>Let what's there fade away without anything new.</summary>
	public void Stop() => _stopped = true;

	/// <summary>Rings and discs that only happen inside of a camera. The game slides them over the screen, but here they'd float in the room.</summary>
	static bool IsInLens( ZoneEffectElement element ) => element.Materials.Length > 0 && element.Materials.All( x => x.Name is { } name && (name.Contains( "_lensflare_" ) || name.Contains( "superflare" )) );

	/// <param name="age">How long it has been there for already. Those that take turns would blink without this.</param>
	void Add( ZoneEffectElement element, float age = 0 )
	{
		if ( !IsInLens( element ) && _system.HasRoom( IsScenery ) ) Particles.Add( new EffectParticle( this, element, Place, age ) );
	}

	/// <summary>Let it look as if it had been there for a while.</summary>
	public void Warm( float time )
	{
		const float Step = 0.1f;
		for ( ; time > 0 && !Done; time -= Step ) Update( Step );
	}

	public void Update( float delta )
	{
		var before = Place;
		if ( _follow is not null && !_stopped )
		{
			if ( _follow() is { } place ) Place = place.WithScale( 1 );
			else Stop();
		}
		_age += delta;
		if ( !_stopped ) Emit( delta, before.Position.Distance( Place.Position ) );
		for ( int i = 0; i < Particles.Count; i++ ) Particles[i].Update( delta );
		for ( int i = Particles.Count - 1; i >= 0; i-- )
		{
			if ( !Particles[i].Dead ) continue;
			Particles[i].Object?.Delete();
			Particles.RemoveAt( i );
		}
	}

	void Emit( float delta, float moved )
	{
		bool more = _repeat > 0;
		if ( more ) Repeat();
		for ( int i = 0; i < _source.Elements.Length; i++ )
		{
			var element = _source.Elements[i];
			if ( i >= _source.Looping + _source.OneShot && element.Shape != EffectShape.Trail )
			{
				// Left behind along the way
				more |= _follow is not null;
				for ( _next[i] -= moved; _next[i] <= 0; _next[i] += Distance( element ) ) Add( element );
				continue;
			}
			if ( _left[i] <= 0 ) continue;
			more = true;
			float every = element.Shape == EffectShape.Trail ? TrailStep : MathF.Max( 0.005f, element.SpawnA / 1000f );
			// Slow frames don't have to be made up for
			for ( int n = 0; _age >= _next[i] && _left[i] > 0 && n < 8; n++ )
			{
				float late = _age - _next[i];
				_next[i] += every;
				if ( _left[i] != Forever ) _left[i]--;
				// Its successor is there already
				if ( _age >= _next[i] && _left[i] > 0 && element.Shape != EffectShape.Trail && element.Life.Base + MathF.Max( 0, element.Life.Width ) <= late ) continue;
				Add( element, late );
			}
			if ( _age > _next[i] ) _next[i] = _age;
		}
		if ( !more ) _stopped = true;
	}

	/// <summary>A particle just appeared.</summary>
	public void Begin( EffectParticle particle )
	{
		var element = particle.Element;
		switch ( element.Shape )
		{
			case EffectShape.Sound:
				_system.Hear( particle.Name, particle.Position );
				break;
			case EffectShape.Runner:
				PlayChild( particle.Name, new Transform( particle.Position, particle.Heading ), () => particle.Dead ? null : new Transform( particle.Position, particle.Heading ) );
				break;
		}
	}

	public void PlayChild( string name, Transform place, Func<Transform?> follow = null )
	{
		if ( _depth < DeepestChild ) _system.Begin( name, place, follow, _depth + 1, LeastLife, IsScenery );
	}

	public void Clear()
	{
		foreach ( var particle in Particles ) particle.Object?.Delete();
		Particles.Clear();
		_stopped = true;
	}
}
