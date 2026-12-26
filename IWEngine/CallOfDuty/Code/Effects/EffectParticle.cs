using CallOfDuty.Formats;

namespace CallOfDuty;

enum EffectShape { Nothing, Billboard, Line, Tail, Oriented, Mark, Light, Model, Runner, Sound }

/// <summary>A single thing that flies around. Where it is follows from its age, until it bumps into something.</summary>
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
	readonly Vector3 _start, _launch, _push;
	readonly Rotation _axis;
	/// <summary>Moves along with the effect, so all of the above is relative to it.</summary>
	readonly bool _attached;
	readonly float _turn, _turnSpeed, _bounce;
	readonly Angles _angles, _spin;
	readonly Vector3 _otherEnd;
	readonly Shade _color, _alpha, _size, _width, _length;
	bool _loose, _still;
	Vector3 _spot, _speed;
	float _untilEmit;

	public Vector3 Position { get; private set; }
	/// <summary>Where it's going, which stretched pictures point to.</summary>
	public Vector3 Direction { get; private set; }
	public bool Started { get; private set; }
	public bool Dead { get; private set; }
	public SceneObject Object;
	/// <summary>The picture, model, sound or effect that it got.</summary>
	public string Name { get; }
	public bool Covers { get; }

	static float Luck( Span2 span ) => span.Pick( Game.Random.Float() );
	static Vector3 Luck( Span3 box ) => new( MathX.Lerp( box.Low.X, box.High.X, Game.Random.Float() ), MathX.Lerp( box.Low.Y, box.High.Y, Game.Random.Float() ), MathX.Lerp( box.Low.Z, box.High.Z, Game.Random.Float() ) );

	/// <summary>A value that goes from one to another over its life.</summary>
	readonly record struct Shade( Vector3 From, Vector3 To, string Kind, float Bend )
	{
		public static Shade Of( EffectPart part, string name )
		{
			if ( part.Curves.GetValueOrDefault( name ) is not { } curve ) return new( Vector3.One, Vector3.One, "", 0 );
			// Colours are mixed from two, not each part by itself
			Vector3 pick( Span3 box ) => part.SpawnFlags.Contains( "rgbComponentInterpolation" ) ? Luck( box ) : Vector3.Lerp( box.Low.ToVector(), box.High.ToVector(), Game.Random.Float() );
			return new( pick( curve.Start ), curve.Changes ? pick( curve.End ) : Vector3.One, curve.Kind, Luck( curve.Bend ) );
		}

		public Vector3 At( float share, float age )
		{
			float left = Kind switch
			{
				"linear" => 1 - share,
				"nonlinear" => share < Bend / 100 ? 1 : 1 - (share - Bend / 100) / MathF.Max( 0.01f, 1 - Bend / 100 ),
				"clamp" => 1 - MathF.Min( 1, share / MathF.Max( 0.01f, Bend / 100 ) ),
				"wave" => MathF.Cos( age * Bend * MathF.PI ),
				"random" => Game.Random.Float(),
				_ => 1
			};
			return Vector3.Lerp( To, From, left, false );
		}
	}

	public static EffectShape ShapeOf( EffectPart part ) => part.Kind switch
	{
		"particle" => EffectShape.Billboard,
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
		(_effect, Part, Shape) = (effect, part, ShapeOf( part ));
		Age = -MathF.Max( 0, Luck( part.Range( "delay" ) ) / 1000 );
		Life = MathF.Max( MathF.Max( 0.01f, effect.LeastLife ), Luck( part.Range( "life", 50 ) ) / 1000 );
		Covers = part.Flags.Contains( "useAlpha" );
		var names = Shape switch { EffectShape.Model => part.Models, EffectShape.Runner => part.Plays, EffectShape.Sound => part.Sounds, _ => part.Pictures };
		if ( names.Length > 0 ) Name = Game.Random.FromArray( names );
		(_color, _alpha, _size, _width, _length) = (Shade.Of( part, "rgb" ), Shade.Of( part, "alpha" ), Shade.Of( part, "size" ), Shade.Of( part, "size2" ), Shade.Of( part, "length" ));

		_attached = part.Flags.Contains( "relative" );
		_turn = Luck( part.Range( "rotation" ) ).DegreeToRadian();
		_turnSpeed = Luck( part.Range( "rotationDelta" ) ).DegreeToRadian() * TurnRate;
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
		_start = base_ + from + around;
		_axis = part.SpawnFlags.Contains( "axisFromSphere" ) && (from + around).Length > 0.01f ? Rotation.LookAt( from + around ) : own;
		var speed = Luck( part.Box( "velocity" ) );
		_launch = part.SpawnFlags.Contains( "absoluteVel" ) ? speed : Side( _axis, speed );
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
		if ( _loose )
		{
			if ( _still ) return Vector3.Zero;
			_speed += _push * delta;
			Position += _speed * delta;
			return _speed;
		}
		_spot = _start + _launch * Age + _push * (Age * Age / 2);
		var speed = _launch + _push * Age;
		if ( _attached )
		{
			var place = _effect.Place;
			Position = place.Position + place.Rotation * _spot;
			return place.Rotation * speed;
		}
		Position = _spot;
		return speed;
	}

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
		_speed = Vector3.Reflect( speed, hit.Normal ) * _bounce;
		_still = _speed.Length < SlowestBounce;
	}

	/// <summary>What it looks like now.</summary>
	/// <param name="size">Half of its width, and for stretched ones how long it is.</param>
	public Color Look( out Vector2 size, out float turn )
	{
		float share = Math.Clamp( Age / Life, 0, 1 );
		float wide = MathF.Max( 0, _size.At( share, Age ).x );
		size = new( wide, Shape == EffectShape.Tail ? MathF.Max( 0, _length.At( share, Age ).x ) / 2 : wide );
		turn = _turn + _turnSpeed * Age;
		var color = _color.At( share, Age );
		float alpha = Math.Clamp( _alpha.At( share, Age ).x, 0, 1 );
		return Covers || Shape is EffectShape.Mark ? new Color( color.x, color.y, color.z, alpha ) : new Color( color.x * alpha, color.y * alpha, color.z * alpha, 1 );
	}

	/// <summary>Where the other end of a line is.</summary>
	public Vector3 OtherEnd => _attached ? _effect.Place.Position + _effect.Place.Rotation * _otherEnd : _effect.Place.Position + _otherEnd;
	/// <summary>The way it was sent off, which is how anything it plays is turned.</summary>
	public Rotation Heading => _attached ? _effect.Place.Rotation * _axis : _axis;
	public Rotation Facing => Heading * _angles.ToRotation() * (_spin * (_still ? 0 : Age)).ToRotation();
}
