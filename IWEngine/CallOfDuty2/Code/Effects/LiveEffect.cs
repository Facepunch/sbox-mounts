using CallOfDuty2.Formats;

namespace CallOfDuty2;

/// <summary>An effect that's going on somewhere.</summary>
sealed class LiveEffect
{
	const int DeepestChild = 4, MostAtOnce = 60;

	readonly EffectSystem _system;
	readonly EffectPart[] _source;
	readonly Func<Transform?> _follow;
	readonly int _depth;
	/// <summary>It starts anew after so many seconds, or never when this is 0.</summary>
	readonly float _repeat;
	float _nextRepeat;

	public readonly List<EffectParticle> Particles = [];
	/// <summary>What it shows stays for at least this long, in seconds.</summary>
	public readonly float LeastLife;
	/// <summary>It belongs to the map.</summary>
	public readonly bool IsScenery;
	public Transform Place { get; private set; }
	public Scene Scene => _system.Scene;
	bool _stopped;
	public bool Done => _stopped && Particles.Count == 0;

	public LiveEffect( EffectSystem system, EffectPart[] source, Transform place, Func<Transform?> follow, int depth, float leastLife = 0, bool scenery = false, float repeat = 0 )
	{
		(_system, _source, Place, _follow, _depth) = (system, source, place.WithScale( 1 ), follow, depth);
		(LeastLife, IsScenery, _repeat, _nextRepeat) = (leastLife, scenery, repeat, repeat);
		Burst();
	}

	void Burst()
	{
		foreach ( var part in _source )
		{
			int count = Math.Clamp( (int)MathF.Round( part.Range( "count", 1 ).Pick( Game.Random.Float() ) ), 0, MostAtOnce );
			for ( int i = 0; i < count && _system.HasRoom( IsScenery ); i++ ) Particles.Add( new EffectParticle( this, part, Place, (i + 0.5f) / count ) );
		}
	}

	/// <summary>Let what's there fade away without anything new.</summary>
	public void Stop() => _stopped = true;

	public void Update( float delta )
	{
		if ( _follow is not null && !_stopped )
		{
			if ( _follow() is { } place ) Place = place.WithScale( 1 );
			else Stop();
		}
		if ( _repeat <= 0 ) _stopped |= _follow is null || Particles.Count == 0;
		else if ( !_stopped && (_nextRepeat -= delta) <= 0 )
		{
			_nextRepeat = MathF.Max( 0.01f, _nextRepeat + _repeat );
			Burst();
		}
		for ( int i = 0; i < Particles.Count; i++ ) Particles[i].Update( delta );
		for ( int i = Particles.Count - 1; i >= 0; i-- )
		{
			if ( !Particles[i].Dead ) continue;
			Particles[i].Object?.Delete();
			Particles.RemoveAt( i );
		}
	}

	/// <summary>A particle just appeared.</summary>
	public void Begin( EffectParticle particle )
	{
		if ( particle.Shape == EffectShape.Sound ) _system.Hear( particle.Name, particle.Position );
		// These bring everything they name
		if ( particle.Shape == EffectShape.Runner )
			foreach ( var other in particle.Part.Plays ) PlayChild( other, new Transform( particle.Position, particle.Heading ), _follow is null ? null : () => particle.Dead ? null : new Transform( particle.Position, particle.Heading ) );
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
