using IWEngine.CallOfDuty2.Formats;

namespace IWEngine.CallOfDuty2;

/// <summary>One of the game's effects, which all begin at once.</summary>
sealed class FileEffect : LiveEffect
{
	const int MostAtOnce = 60;

	readonly EffectPart[] _source;
	readonly float _repeat;
	float _nextRepeat;

	public FileEffect( GameMount game, EffectSystem system, EffectPart[] source, in EffectStart start ) : base( game, system, start )
	{
		(_source, _repeat, _nextRepeat) = (source, start.Repeat, start.Repeat);
		Burst();
	}

	void Burst()
	{
		foreach ( var part in _source )
		{
			int count = Math.Clamp( (int)MathF.Round( part.Range( "count", 1 ).Pick( Sandbox.Game.Random.Float() ) ), 0, MostAtOnce );
			for ( int i = 0; i < count && System.HasRoom( IsScenery ); i++ ) Particles.Add( new FileParticle( this, part, Place, (i + 0.5f) / count ) );
		}
	}

	protected override bool Emit( float delta, float moved )
	{
		if ( _repeat <= 0 ) return Follows && Particles.Count > 0;
		if ( (_nextRepeat -= delta) > 0 ) return true;
		_nextRepeat = MathF.Max( 0.01f, _nextRepeat + _repeat );
		Burst();
		return true;
	}

	public override void Begin( EffectParticle particle )
	{
		if ( particle is not FileParticle { Shape: EffectShape.Runner } runner )
		{
			base.Begin( particle );
			return;
		}
		// These bring everything they name
		foreach ( var other in runner.Part.Plays )
			if ( Follows ) Run( particle, other );
			else PlayChild( other, new Transform( particle.Position, particle.Heading ) );
	}
}
