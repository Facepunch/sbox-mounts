namespace IWEngine;

/// <summary>What an effect is told when it begins.</summary>
/// <param name="Follow">Where it goes along with, until that has no place any more. Null when it stays.</param>
/// <param name="Depth">How many others it's a part of.</param>
/// <param name="LeastLife">What it shows stays for at least this long, in seconds.</param>
/// <param name="IsScenery">It belongs to the map.</param>
/// <param name="Repeat">Start it anew after so many seconds, or never when this is 0.</param>
readonly record struct EffectStart( Transform Place, Func<Transform?> Follow = null, int Depth = 0, float LeastLife = 0, bool IsScenery = false, float Repeat = 0 );

/// <summary>An effect that's going on somewhere. What comes out of it is up to each game.</summary>
abstract class LiveEffect
{
	const int DeepestChild = 4;

	protected readonly EffectSystem System;
	readonly EffectStart _start;
	bool _stopped;

	public IWMount Game { get; }
	public readonly List<EffectParticle> Particles = [];
	/// <summary>How much brighter its lights are than in the game, whose maps are all dark.</summary>
	public float Power = 1;
	public float LeastLife { get; protected init; }
	public bool IsScenery => _start.IsScenery;
	/// <summary>It's there to hide people.</summary>
	public virtual bool Hides => false;
	public Transform Place { get; private set; }
	public Scene Scene => System.Scene;
	public bool Done => _stopped && Particles.Count == 0;
	protected bool Follows => _start.Follow is not null;

	protected LiveEffect( IWMount game, EffectSystem system, in EffectStart start ) => (Game, System, _start, Place, LeastLife) = (game, system, start, start.Place.WithScale( 1 ), start.LeastLife);

	/// <summary>Let what's there fade away without anything new.</summary>
	public void Stop() => _stopped = true;

	/// <summary>Let new ones appear.</summary>
	/// <param name="moved">How far it went along with something.</param>
	/// <returns>Whether there will be more.</returns>
	protected abstract bool Emit( float delta, float moved );

	/// <summary>Let it look as if it had been there for a while.</summary>
	public void Warm( float time )
	{
		const float step = 0.1f;
		for ( ; time > 0 && !Done; time -= step ) Update( step );
	}

	public void Update( float delta )
	{
		var before = Place;
		if ( Follows && !_stopped )
		{
			if ( _start.Follow() is { } place ) Place = place.WithScale( 1 );
			else Stop();
		}
		if ( !_stopped && !Emit( delta, before.Position.Distance( Place.Position ) ) ) Stop();
		for ( int i = 0; i < Particles.Count; i++ ) Particles[i].Update( delta );
		for ( int i = Particles.Count - 1; i >= 0; i-- )
		{
			if ( !Particles[i].Dead ) continue;
			Particles[i].Object?.Delete();
			Particles.RemoveAt( i );
		}
	}

	/// <summary>A particle just appeared.</summary>
	public virtual void Begin( EffectParticle particle )
	{
		if ( particle.Shape == EffectShape.Sound && particle.Name is not null ) Game.Speaker?.PlayWith( particle.Name, particle.Position );
		if ( particle.Shape == EffectShape.Runner ) Run( particle, particle.Name );
	}

	/// <summary>Play an effect that goes along with a particle.</summary>
	protected void Run( EffectParticle particle, string name ) => PlayChild( name, new Transform( particle.Position, particle.Heading ), () => particle.Dead ? null : new Transform( particle.Position, particle.Heading ) );

	public void PlayChild( string name, Transform place, Func<Transform?> follow = null )
	{
		if ( _start.Depth < DeepestChild ) System.Begin( Game, name, new( place, follow, _start.Depth + 1, LeastLife, IsScenery ) );
	}

	/// <summary>Take away what it shows.</summary>
	protected void Empty()
	{
		foreach ( var particle in Particles ) particle.Object?.Delete();
		Particles.Clear();
	}

	public void Clear()
	{
		Empty();
		_stopped = true;
	}
}
