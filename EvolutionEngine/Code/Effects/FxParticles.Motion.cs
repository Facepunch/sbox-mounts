using System;

namespace EvolutionEngine;

public sealed partial class FxParticles
{
	/// <summary>The longest that a line gets, in times its width.</summary>
	const float LongestLine = 40;
	/// <summary>A line of this size or more, in metres, is as long as its size instead of as wide.</summary>
	const float LargeLine = 0.3f;

	/// <summary>Makes the new particles, before the engine moves all of them.</summary>
	void Step( float delta )
	{
		_delta = delta;
		_elapsed += delta;
		_flowTime = Time.Now;
		_brightness = Intensity;
		_rotation = WorldRotation;
		if ( Scene.Camera.IsValid() ) _cameraPosition = Scene.Camera.WorldPosition;

		var position = WorldPosition;
		if ( !_started ) _lastPosition = position;
		var moved = position - _lastPosition;
		_lastPosition = position;
		if ( moved.Length > LongestStep ) moved = default;
		if ( _started && delta > 0 ) _velocity = moved / delta;

		if ( _finished || _elapsed < _delay ) return;
		bool isFirst = !_started;
		_started = true;
		float time = _elapsed - _delay;
		// Particles that are already there are not more than there is room for.
		float share = MathF.Min( MostParticles / MathF.Max( _look.Alive, 1 ), 1 );
		if ( isFirst )
		{
			_pending = Game.Random.Float();
			if ( _look.First.Max > 0 && Game.Random.Float() < _look.Probability ) Emit( Count( Pick( _look.First ) * share ), default );
		}

		bool isOver = !_look.IsContinuous || time > _emissionTime || (_look.LifeSpan > 0 && time > _look.LifeSpan);
		if ( isOver )
		{
			Finish();
			return;
		}
		if ( _look.Kept > 0 )
		{
			// The first ones are spread over a life, because they would all end at once.
			int missing = (int)(Math.Min( _look.Kept, MostParticles ) * Intensity) - _effect.ParticleCount;
			_pending += Math.Clamp( missing, 0, _look.Kept * delta / _look.Life.Max );
		}
		float rate = Pick( _look.Rate ) * share;
		if ( float.IsFinite( _emissionTime ) ) rate *= At( _look.RateByTime, time / MathF.Max( _emissionTime, 0.01f ) );
		// More than can live at a time would leave gaps, because there is only room again when old ones end.
		_pending += MathF.Min( rate * delta + _look.PerMeter * moved.Length / InchesPerMeter * share, MostParticles * delta / _look.Life.Max ) * Intensity;
		int count = (int)_pending;
		if ( count <= 0 ) return;
		_pending -= count;
		Emit( count, _look.IsLocal ? default : moved );
	}

	/// <summary>Rounds up as often as the fraction says, so that small amounts are not lost.</summary>
	static int Count( float amount ) => (int)(amount + Game.Random.Float());

	/// <param name="moved">How far the source came in this frame. New particles are all along it.</param>
	void Emit( int count, Vector3 moved )
	{
		for ( int i = 0; i < count && !_effect.IsFull; i++ )
		{
			var (offset, direction) = Place();
			var particle = _effect.Emit( WorldPosition + _rotation * (offset * InchesPerMeter * _scale) - moved * Game.Random.Float(), 0 );
			if ( particle is null ) return;
			var push = _look.Push * Pick( _look.PushScale );
			particle.Velocity = _rotation * ((direction * Pick( _look.Speed ) + push) * InchesPerMeter * _scale) + _velocity * Pick( _look.Inherit );
			particle.Random01 = Game.Random.Float();
			particle.Random02 = Game.Random.Float();
			particle.Random03 = Game.Random.Float();
			particle.Random04 = Game.Random.Float();
			particle.Random05 = Game.Random.Float();
			particle.Random06 = Game.Random.Float();
			particle.StartScale = MathX.Lerp( _look.Size.Min, _look.Size.Max, particle.Random01 );
			particle.StartAngles = StartAngles();
			particle.OverlayColor = Color.Transparent;
			Show( particle, 0 );
		}
	}

	/// <summary>Where a particle starts, in metres, and where it goes, both from the source.</summary>
	(Vector3 Offset, Vector3 Direction) Place()
	{
		if ( _limbs is not null && OnLimb() is { } point ) return (point, Vector3.Random.Normal);
		Vector3 offset;
		var direction = Vector3.Forward;
		if ( _look.Nozzle == Nozzle.Box )
		{
			offset = new Vector3( Game.Random.Float( -0.5f, 0.5f ), Game.Random.Float( -0.5f, 0.5f ), Game.Random.Float( -0.5f, 0.5f ) );
		}
		else
		{
			direction = Vector3.Random.Normal;
			if ( _look.Nozzle == Nozzle.Disc )
			{
				var (sin, cos) = MathF.SinCos( Game.Random.Float( MathF.Tau ) );
				direction = new Vector3( 0, cos, sin );
			}
			// The root spreads them evenly instead of most in the middle.
			float distance = _look.Nozzle switch { Nozzle.Shell => 1, Nozzle.Disc => MathF.Sqrt( Game.Random.Float() ), _ => MathF.Cbrt( Game.Random.Float() ) };
			offset = direction * distance / 2;
			if ( _look.Nozzle == Nozzle.Disc ) offset.x = Game.Random.Float( -0.5f, 0.5f );
		}
		float deviation = Pick( _look.Deviation );
		if ( deviation > 0 ) direction = Vector3.Lerp( direction, Vector3.Random.Normal, deviation ).Normal;
		return (offset * _look.NozzleSize, direction);
	}

	Angles StartAngles()
	{
		float roll = _look.IsRolled ? Game.Random.Float( 360 ) : 0;
		if ( _look.Shape == Shape.Billboard ) return new Angles( 0, 0, roll );
		if ( _look.Shape == Shape.Spinning || _look.IsFullyRotated ) return Rotation.Random.Angles();
		return (_look.IsLocal ? Rotation.FromRoll( roll ) : _rotation * Rotation.FromRoll( roll )).Angles();
	}

	/// <summary>Runs on several threads at once, so it only changes the particle.</summary>
	void UpdateParticle( Particle particle, float life )
	{
		if ( _look.Drag > 0 ) particle.Velocity *= MathF.Exp( -_look.Drag * _delta );
		float mass = MathX.Lerp( _look.Mass.Min, _look.Mass.Max, particle.Random04 );
		particle.Velocity.z -= mass * Gravity * _scale * _delta;
		if ( !_look.Flow.IsNearlyZero() || !_look.FlowEnd.IsNearlyZero() )
		{
			var flow = Swirl( particle.Position / InchesPerMeter * _look.FlowScale, _flowTime ) * Vector3.Lerp( _look.Flow, _look.FlowEnd, life ) * (InchesPerMeter * _scale * _delta);
			if ( _look.IsFlowForce ) particle.Velocity += flow;
			else particle.Position += flow;
		}
		Show( particle, life );
	}

	/// <summary>Stands in for the noise textures of the game: smooth, without a direction of its own, and from -1 to 1.</summary>
	static Vector3 Swirl( Vector3 p, float time )
	{
		p *= 3;
		return new Vector3(
			MathF.Sin( p.y * 1.7f + time ) + MathF.Cos( p.z * 2.3f - time * 0.7f ),
			MathF.Sin( p.z * 1.9f + time * 0.8f ) + MathF.Cos( p.x * 2.1f + time ),
			MathF.Sin( p.x * 1.6f - time * 0.9f ) + MathF.Cos( p.y * 2.5f + time * 0.6f ) ) / 2;
	}

	void Show( Particle particle, float life )
	{
		// Size
		float size = particle.StartScale * (At( _look.SizeByLife, life )) + _look.Growth * particle.Age;
		size = MathF.Max( size, 0 ) * _scale * _bulk;
		if ( _look.Shape != Shape.Model ) size *= InchesPerMeter;
		float aspect = MathX.Lerp( _look.Aspect.Min, _look.Aspect.Max, particle.Random02 );
		if ( _look.Shape is Shape.Line or Shape.Tracer )
		{
			// The game draws these from where they were to where they are.
			float streak = particle.Velocity.Length * _look.Stretch / 60;
			var (length, width) = particle.StartScale < LargeLine ? (size * aspect, size) : (size, size / MathF.Max( aspect, 0.1f ));
			length = MathF.Max( length, MathF.Min( length + streak, width * LongestLine ) );
			particle.Size = new Vector3( length * _look.WidthFactor, width, 1 );
		}
		else
		{
			particle.Size = _look.Shape == Shape.Model ? new Vector3( size ) : new Vector3( size * aspect * _look.WidthFactor, size, 1 );
		}

		// Colour
		var color = _look.IsColorRandom ? Color.Lerp( _look.Colors[0], _look.Colors[1], particle.Random03 ) : ColorAt( life );
		float alpha = color.a * _brightness;
		if ( _look.FadeIn > 0 ) alpha *= MathF.Min( life / _look.FadeIn, 1 );
		if ( _look.FadeOut < 1 ) alpha *= MathF.Min( (1 - life) / (1 - _look.FadeOut), 1 );
		alpha *= At( _look.FadeByLife, life );
		particle.Color = color.WithAlpha( 1 );
		particle.Alpha = Math.Clamp( alpha, 0, 1 );

		// Rotation
		float turn = MathX.Lerp( _look.Spin.Min, _look.Spin.Max, particle.Random05 ) * (At( _look.SpinByLife, life ));
		// The game turns by this much each frame, at 60 a second.
		turn = Math.Clamp( turn * 60 * (180 / MathF.PI), -1440, 1440 ) * particle.Age;
		particle.Angles = _look.Shape switch
		{
			Shape.Billboard => new Angles( 0, 0, particle.StartAngles.roll + turn ),
			Shape.Line or Shape.Tracer => AlongVelocity( particle ),
			Shape.Spinning => (particle.StartAngles.ToRotation() * Rotation.From( turn, turn * 0.6f, 0 )).Angles(),
			_ => TurnOf( particle, turn )
		};

		// Picture
		if ( _look.Frames <= 1 ) return;
		float picture;
		if ( _look.IsAnimated )
		{
			float power = MathX.Lerp( _look.AnimationPower.Min, _look.AnimationPower.Max, particle.Random02 );
			float time = MathF.Pow( life, power ) * _look.AnimationLoops;
			bool loops = _look.IsFrameRandom || _look.AnimationLoops > 1;
			if ( _look.IsFrameRandom ) time += particle.Random06;
			// After the last picture comes the first one again, which is wrong for those that play once.
			picture = loops ? time - MathF.Floor( time ) : MathF.Min( time, 1 - 1f / _look.Frames );
		}
		else
		{
			// Exactly at a picture, so that it doesn't blend with the next.
			picture = _look.IsFrameRandom ? MathF.Min( MathF.Floor( particle.Random06 * _look.Frames ), _look.Frames - 1 ) / _look.Frames : 0;
		}
		particle.Sequence = 0;
		particle.SequenceTime = new Vector3( 0, picture, 0 );
	}

	/// <summary>What a curve is at a point in the life, or 1 without one.</summary>
	static float At( float[] curve, float life )
	{
		if ( curve is null ) return 1;
		float place = Math.Clamp( life, 0, 1 ) * (curve.Length - 1);
		int first = Math.Min( (int)place, curve.Length - 2 );
		return MathX.Lerp( curve[first], curve[first + 1], place - first );
	}

	Color ColorAt( float life )
	{
		var colors = _look.Colors;
		if ( colors.Length == 1 ) return colors[0];
		float place = Math.Clamp( life, 0, 1 ) * (colors.Length - 1);
		int first = Math.Min( (int)place, colors.Length - 2 );
		return Color.Lerp( colors[first], colors[first + 1], place - first );
	}

	Angles TurnOf( Particle particle, float turn )
	{
		var rotation = particle.StartAngles.ToRotation();
		if ( _look.IsLocal && !_look.IsFullyRotated ) rotation = _rotation * rotation;
		return (rotation * (_look.IsFullyRotated ? Rotation.From( turn, turn * 0.6f, 0 ) : Rotation.FromRoll( turn ))).Angles();
	}

	/// <summary>Sprites lie across their direction, with the left of the rotation at the right of the picture. That end goes ahead, and the flat side faces the camera.</summary>
	Angles AlongVelocity( Particle particle )
	{
		var ahead = particle.Velocity.Normal;
		if ( ahead.IsNearlyZero() ) ahead = _rotation.Forward;
		var facing = _cameraPosition - particle.Position;
		facing -= ahead * facing.Dot( ahead );
		// It comes straight at the camera, so any side will do.
		if ( facing.LengthSquared < 0.001f ) facing = ahead.Cross( MathF.Abs( ahead.z ) < 0.9f ? Vector3.Up : Vector3.Forward );
		facing = facing.Normal;
		return Rotation.LookAt( facing, facing.Cross( ahead ) ).Angles();
	}
}
