using IWEngine.ModernWarfare2.Formats;

namespace IWEngine.ModernWarfare2;

/// <summary>One of the game's effects, some parts of which keep coming.</summary>
sealed class FileEffect : LiveEffect
{
	const int Forever = int.MaxValue;
	/// <summary>How often a trail gets another point.</summary>
	const float TrailStep = 0.03f;

	readonly ZoneEffect _source;
	readonly float[] _next;
	readonly int[] _left;
	/// <summary>It starts anew after so many seconds, or never when this is 0.</summary>
	readonly float _repeat;
	/// <summary>What it shows lasts just until then. Each has to go in the same moment as the next one comes, or it blinks.</summary>
	readonly bool _takesTurns;
	float _nextRepeat;
	float _age;

	public override bool Hides => _source.Name.Contains( "smoke_grenade", StringComparison.OrdinalIgnoreCase );

	public FileEffect( GameMount game, EffectSystem system, ZoneEffect source, in EffectStart start ) : base( game, system, start )
	{
		const float Close = 0.1f, Spare = 0.02f;
		_source = source;
		if ( CanRepeat( source ) ) _repeat = _nextRepeat = start.Repeat;
		_takesTurns = _repeat > 0 && source.Elements.All( x => x.Life.Width == 0 && MathF.Abs( x.Life.Base - _repeat ) <= _repeat * Close );
		if ( _takesTurns ) LeastLife = _repeat + Spare;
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
		for ( int n = element.SpawnA + (int)(element.SpawnB * Sandbox.Game.Random.Float() + 0.5f); n > 0; n-- ) Add( element, age );
	}

	void Repeat()
	{
		if ( _age < _nextRepeat ) return;
		float late = (_age - _nextRepeat) % _repeat;
		_nextRepeat = _age - late + _repeat;
		if ( _takesTurns ) Empty();
		foreach ( var element in _source.Elements ) Burst( element, late );
	}

	static float Distance( ZoneEffectElement element ) => MathF.Max( 1, element.EmitDistance.At( Sandbox.Game.Random.Float() ) );

	/// <summary>Rings and discs that only happen inside of a camera. The game slides them over the screen, but here they'd float in the room.</summary>
	static bool IsInLens( ZoneEffectElement element ) => element.Materials.Length > 0 && element.Materials.All( x => x.Name is { } name && (name.Contains( "_lensflare_" ) || name.Contains( "superflare" )) );

	/// <param name="age">How long it has been there for already. Those that take turns would blink without this.</param>
	void Add( ZoneEffectElement element, float age = 0 )
	{
		if ( !IsInLens( element ) && System.HasRoom( IsScenery ) ) Particles.Add( new ZoneParticle( this, element, Place, age ) );
	}

	protected override bool Emit( float delta, float moved )
	{
		_age += delta;
		bool more = _repeat > 0;
		if ( more ) Repeat();
		for ( int i = 0; i < _source.Elements.Length; i++ )
		{
			var element = _source.Elements[i];
			if ( i >= _source.Looping + _source.OneShot && element.Shape != EffectShape.Trail )
			{
				// Left behind along the way
				more |= Follows;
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
		return more;
	}
}
