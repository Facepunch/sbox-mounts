using CallOfDuty2.Formats;

namespace CallOfDuty2;

enum EffectShape { Nothing, Billboard, Cloud, Line, Tail, Oriented, Mark, Light, Model, Runner, Sound }

/// <summary>A single thing that flies around.</summary>
sealed class EffectParticle
{
	const float SlowestBounce = 25;
	/// <summary>The game turns things this many times a second by what it says.</summary>
	const float TurnRate = 10;
	const int MostTrail = 8;

	public readonly EffectPart Part;
	public readonly EffectShape Shape;
	readonly LiveEffect _effect;
	/// <summary>Below zero until it's time to appear.</summary>
	public float Age;
	public readonly float Life;
	readonly Vector3 _push;
	readonly Rotation _axis;
	/// <summary>Moves along with the effect, so all of the above is relative to it.</summary>
	readonly bool _attached;
	readonly float _bounce;
	float _turn;
	readonly Angles _angles, _spin;
	readonly Vector3 _otherEnd;
	readonly Track _color, _alpha, _size, _width, _length, _spinning;
	/// <summary>How fast it goes along each axis: first by the way it was sent off, then by another one.</summary>
	readonly Track[] _first, _second;
	readonly bool _firstWorld, _secondWorld, _narrow;
	readonly int _startFrame;
	/// <summary>Different for each one.</summary>
	public int Seed { get; }
	bool _loose, _still;
	/// <summary>What it has gained since it was sent off.</summary>
	Vector3 _speed;
	Vector3 _spot;
	float _untilEmit;

	public Vector3 Position { get; private set; }
	/// <summary>Where it's going, which stretched pictures point to.</summary>
	public Vector3 Direction { get; private set; }
	public bool Started { get; private set; }
	public bool Dead { get; private set; }
	public SceneObject Object;
	/// <summary>The picture, model, sound or effect that it got.</summary>
	public string Name { get; }

	static float Luck( Span2 span ) => span.Pick( Game.Random.Float() );
	static Vector3 Luck( Span3 box ) => new( MathX.Lerp( box.Low.X, box.High.X, Game.Random.Float() ), MathX.Lerp( box.Low.Y, box.High.Y, Game.Random.Float() ), MathX.Lerp( box.Low.Z, box.High.Z, Game.Random.Float() ) );

	/// <summary>A value over its life, somewhere between the two ways it can go.</summary>
	readonly record struct Track( EffectCurve One, EffectCurve Other, float Mix )
	{
		public static Track Of( EffectPart part, string name, string flag ) => new( part.Curves.GetValueOrDefault( name ), part.Flags.Contains( flag ) ? part.Curves.GetValueOrDefault( $"{name}Rand" ) : null, Game.Random.Float() );

		public Vector3 At( float share, float otherwise )
		{
			if ( One is null ) return new( otherwise );
			var value = One.At( share );
			if ( Other is not null ) value = value * (1 - Mix) + Other.At( share ) * Mix;
			return value.ToVector() * One.Scale.ToVector();
		}
	}

	static Track[] Ways( EffectPart part, string name, string flag ) => part.Curves.ContainsKey( $"{name}X" ) ? new[] { "X", "Y", "Z" }.Select( x => Track.Of( part, name + x, flag ) ).ToArray() : [];
	static Vector3 SpeedOf( Track[] ways, float share ) => ways.Length == 0 ? Vector3.Zero : new( ways[0].At( share, 0 ).x, ways[1].At( share, 0 ).x, ways[2].At( share, 0 ).x );

	public static EffectShape ShapeOf( EffectPart part ) => part.Kind switch
	{
		"particle" => EffectShape.Billboard,
		"cloud" => EffectShape.Cloud,
		"line" => EffectShape.Line,
		"tail" => EffectShape.Tail,
		"orientedparticle" => EffectShape.Oriented,
		"decal" => EffectShape.Mark,
		"light" => EffectShape.Light,
		"fxrunner" => EffectShape.Runner,
		"sound" => EffectShape.Sound,
		"emitter" when part.Flags.Contains( "useModel" ) => EffectShape.Model,
		_ => EffectShape.Nothing
	};

	/// <param name="share">Which of all that come at once this is, from 0 to 1.</param>
	public EffectParticle( LiveEffect effect, EffectPart part, Transform place, float share )
	{
		Seed = Game.Random.Int( 1, 1000000 );
		(_effect, Part, Shape) = (effect, part, ShapeOf( part ));
		Age = -MathF.Max( 0, Luck( part.Range( "delay" ) ) / 1000 );
		Life = MathF.Max( MathF.Max( 0.01f, effect.LeastLife ), Luck( part.Range( "life", 50 ) ) / 1000 );
		var names = Shape switch { EffectShape.Model => part.Models, EffectShape.Runner => part.Plays, EffectShape.Sound => part.Sounds, _ => part.Pictures };
		if ( names.Length > 0 ) Name = Game.Random.FromArray( names );
		(_color, _alpha, _size, _width, _length) = (Track.Of( part, "rgb", "useRandomColors" ), Track.Of( part, "alpha", "useRandomAlpha" ), Track.Of( part, "size", "useRandomSize" ), Track.Of( part, "size2", "useRandomSize2" ), Track.Of( part, "length", "useRandomLength" ));
		_spinning = Track.Of( part, "rotationDelta", "useRandomRotationDelta" );
		(_first, _second) = (Ways( part, "velocity", "useRandomVelocity" ), Ways( part, "velocity2", "useRandomVelocity2" ));
		(_firstWorld, _secondWorld) = (part.Flags.Contains( "absoluteVel" ), part.Flags.Contains( "absoluteVel2" ));
		_narrow = part.Range( "nonUniformScale" ).Low != 0;
		_startFrame = (int)part.Range( "sequenceStartFrameMode" ).Low switch { 1 => Seed, 2 => (int)(share * part.Range( "count", 1 ).High), _ => (int)part.Range( "sequenceFixedFrameValue" ).Low };

		_attached = part.Flags.Contains( "relative" );
		_turn = Luck( part.Range( "rotation" ) ).DegreeToRadian();
		var (angle, spin) = (Luck( part.Box( "angle" ) ), Luck( part.Box( "angleDelta" ) ) * TurnRate);
		(_angles, _spin) = (new Angles( angle.x, angle.y, angle.z ), new Angles( spin.x, spin.y, spin.z ));
		_bounce = Luck( part.Range( "bounce" ) );
		_untilEmit = StepLength();

		var own = _attached ? Rotation.Identity : place.Rotation;
		var base_ = _attached ? Vector3.Zero : place.Position;
		var origin = Luck( part.Box( "origin" ) );
		var from = part.SpawnFlags.Contains( "cheapOrgCalc" ) && !_attached ? origin : Side( own, origin );
		float radius = Luck( part.Range( "radius" ) ), height = Luck( part.Range( "height" ) );
		var around = Vector3.Zero;
		if ( part.SpawnFlags.Contains( "orgOnSphere" ) )
		{
			var way = Vector3.Random.Normal;
			around = new( way.x * radius, way.y * radius, way.z * (height == 0 ? radius : height) );
		}
		else if ( part.SpawnFlags.Contains( "orgOnCylinder" ) )
		{
			float turned = part.SpawnFlags.Contains( "evenDistribution" ) ? share * MathF.Tau : Game.Random.Float( MathF.Tau );
			around = Side( own, new Vector3( height * Game.Random.Float(), MathF.Cos( turned ) * radius, MathF.Sin( turned ) * radius ) );
		}
		_spot = base_ + from + around;
		_axis = part.SpawnFlags.Contains( "axisFromSphere" ) && (from + around).Length > 0.01f ? Rotation.LookAt( from + around ) : own;
		var speed = Luck( part.Box( "velocity" ) );
		_speed = part.SpawnFlags.Contains( "absoluteVel" ) ? speed : Side( _axis, speed );
		var push = Luck( part.Box( "acceleration" ) );
		_push = (part.SpawnFlags.Contains( "absoluteAccel" ) ? push : Side( _axis, push )) + Vector3.Up * Luck( part.Range( "gravity" ) );
		_otherEnd = Side( own, Luck( part.Box( "origin2" ) ) );
	}

	/// <summary>The game counts forward, right and up.</summary>
	static Vector3 Side( Rotation axis, Vector3 way ) => axis * new Vector3( way.x, -way.y, way.z );

	float StepLength() => MathF.Max( 1, Luck( Part.Range( "density", 10 ) ) + Game.Random.Float( -1, 1 ) * Luck( Part.Range( "variance" ) ) );

	/// <summary>Move on, and tell the effect what comes of it.</summary>
	public void Update( float delta )
	{
		if ( Dead ) return;
		Age += delta;
		if ( Age < 0 ) return;
		// Many don't last as long as a frame, but have to be seen once
		if ( !Started ) Age = 0;
		if ( Age >= Life )
		{
			End( new Transform( Position, Rotation.LookAt( Vector3.Up ) ) );
			return;
		}

		var before = Position;
		var speed = Move( delta );
		if ( speed.Length > 0.01f ) Direction = speed.Normal;
		else if ( !Started ) Direction = _attached ? _effect.Place.Rotation * _axis.Forward : _axis.Forward;
		if ( !Started )
		{
			Started = true;
			_effect.Begin( this );
			return;
		}
		if ( Part.Flags.Contains( "usePhysics" ) && !_still ) Collide( before, speed );
		if ( Dead || Part.Trails.Length == 0 || !Part.Flags.Contains( "emitFx" ) ) return;
		float way = before.Distance( Position );
		var place = new Transform( Position, Rotation.LookAt( Direction ) );
		for ( int i = 0; i < MostTrail && way > _untilEmit; i++ )
		{
			way -= _untilEmit;
			_untilEmit = StepLength();
			_effect.PlayChild( Game.Random.FromArray( Part.Trails ), place );
		}
		_untilEmit -= way;
	}

	void End( Transform place )
	{
		Dead = true;
		if ( Started && Part.Flags.Contains( "deathFx" ) && Part.Ends.Length > 0 ) _effect.PlayChild( Game.Random.FromArray( Part.Ends ), place );
	}

	/// <returns>How fast it goes, in units per second.</returns>
	Vector3 Move( float delta )
	{
		if ( _loose && _still ) return Vector3.Zero;
		float share = Math.Clamp( Age / Life, 0, 1 );
		_turn += _spinning.At( share, 0 ).x.DegreeToRadian() * delta;
		_speed += _push * delta;
		var speed = _speed;
		if ( !_loose )
		{
			var (first, second) = (SpeedOf( _first, share ), SpeedOf( _second, share ));
			speed += (_firstWorld ? first : Along( _axis, first )) + (_secondWorld ? second : Along( _axis, second ));
		}
		// It's seen once where it began
		if ( Started ) _spot += speed * delta;
		if ( _attached && !_loose )
		{
			var place = _effect.Place;
			Position = place.Position + place.Rotation * _spot;
			return place.Rotation * speed;
		}
		Position = _spot;
		return speed;
	}

	/// <summary>These are counted forward, left and up.</summary>
	static Vector3 Along( Rotation axis, Vector3 way ) => axis * way;

	void Collide( Vector3 before, Vector3 speed )
	{
		if ( before.Distance( Position ) < 0.05f ) return;
		var hit = _effect.Scene.Trace.Ray( before, Position ).WithoutTags( "player", "npc", "ragdoll", "debris", "trigger", "playerclip", "playercontroller" ).Run();
		if ( !hit.Hit || hit.StartedSolid ) return;
		Position = hit.HitPosition + hit.Normal * 0.2f;
		if ( Part.Flags.Contains( "impactFx" ) && Part.Impacts.Length > 0 && speed.Length > SlowestBounce ) _effect.PlayChild( Game.Random.FromArray( Part.Impacts ), new Transform( Position, Rotation.LookAt( hit.Normal ) ) );
		if ( Part.Flags.Contains( "impactKills" ) )
		{
			End( new Transform( Position, Rotation.LookAt( hit.Normal ) ) );
			return;
		}
		_loose = true;
		_spot = Position;
		_speed = Vector3.Reflect( speed, hit.Normal ) * _bounce;
		_still = _speed.Length < SlowestBounce;
	}

	/// <summary>What it looks like now.</summary>
	/// <param name="glows">It adds light instead of covering what's behind it.</param>
	/// <param name="size">Half of its width and height, and for stretched ones how long it is.</param>
	public Color Look( bool glows, out Vector2 size, out float turn )
	{
		float share = Math.Clamp( Age / Life, 0, 1 );
		float wide = MathF.Max( 0, _size.At( share, 1 ).x );
		size = new( wide, Shape == EffectShape.Tail ? MathF.Max( 0, _length.At( share, 1 ).x ) / 2 : _narrow || Shape == EffectShape.Cloud ? MathF.Max( 0, _width.At( share, 1 ).x ) : wide );
		turn = _turn;
		var color = _color.At( share, 1 );
		float alpha = Math.Clamp( _alpha.At( share, 1 ).x, 0, 1 );
		return glows ? new Color( color.x * alpha, color.y * alpha, color.z * alpha, 1 ) : new Color( color.x, color.y, color.z, alpha );
	}

	/// <summary>Which part of a picture that is made of several is shown.</summary>
	public Vector4 Frame( int columns, int rows )
	{
		int count = columns * rows;
		if ( count <= 1 ) return new( 0, 0, 1, 1 );
		float gone = Part.Range( "sequencePlayRateMode" ).Low != 0 ? Age / Life * count * MathF.Max( 1, Part.Range( "sequenceLoopTimes" ).Low ) : Age * Part.Range( "sequenceFixedFpsValue" ).Low;
		int number = _startFrame % count + (int)gone;
		number = Part.Range( "sequenceLoopMode" ).Low != 0 && Part.Range( "sequenceLoopTimes" ).Low <= 0 || _startFrame != 0 ? number % count : Math.Min( number, count - 1 );
		var (x, y) = (number % columns, number / columns);
		return new( (float)x / columns, (float)y / rows, (x + 1f) / columns, (y + 1f) / rows );
	}

	/// <summary>Where the other end of a line is.</summary>
	public Vector3 OtherEnd => _attached ? _effect.Place.Position + _effect.Place.Rotation * _otherEnd : _effect.Place.Position + _otherEnd;
	/// <summary>The way it was sent off, which is how anything it plays is turned.</summary>
	public Rotation Heading => _attached ? _effect.Place.Rotation * _axis : _axis;
	public Rotation Facing => Heading * _angles.ToRotation() * (_spin * (_still ? 0 : Age)).ToRotation();
}
