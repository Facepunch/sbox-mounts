using System;

namespace EvolutionEngine;

/// <summary>
/// The ribbon behind something that moves. Its two edges are points that move with the object, and what they leave
/// behind stays in the world until it is old.
/// </summary>
public sealed class FxTrail : FxElement
{
	/// <summary>A faster move is a jump to another place, in inches per second.</summary>
	const float JumpSpeed = 10000;
	const float JumpDistance = 100;
	/// <summary>Some are a centimetre wide. This is about two pixels, as a part of the distance to the camera.</summary>
	const float LeastWidth = 0.002f;

	/// <param name="Starts">Whether there is no ribbon between this point and the one before.</param>
	readonly record struct Point( Vector3 Low, Vector3 High, Vector3 Velocity, float Time, float Distance, float Alpha, bool Starts );

	readonly List<Point> _points = [];
	FxTrailLook _look;
	FxBeamStrip _strip;
	float _scale, _born, _lifespan, _offset;
	float? _finished;
	bool _paused = true;

	/// <summary>Over when there is nothing left of what it made.</summary>
	public override bool IsDone => _look is null || !IsEmitting && (_points.Count == 0 || Fade <= 0);

	bool IsEmitting => _finished is null && (_lifespan <= 0 || Time.Now - _born < _lifespan);
	float Fade => _finished is { } finished && _look.FadeOutTime > 0 ? 1 - (Time.Now - finished) / _look.FadeOutTime : 1;

	public override void Finish() => _finished ??= Time.Now;

	internal override bool Setup( FxContext context, FxData data )
	{
		if ( FxTrailLook.Of( context.Mount, data ) is not { } look ) return false;
		_look = look;
		_scale = context.Scale;
		_born = Time.Now;
		_lifespan = Game.Random.Float( look.Lifespan.Min, look.Lifespan.Max );
		_offset = Game.Random.Float( look.TextureOffset.Min, look.TextureOffset.Max );
		return true;
	}

	protected override void OnDisabled()
	{
		_strip?.Delete();
		_strip = null;
		_points.Clear();
		_paused = true;
	}

	// Later than what moves the object in this frame.
	protected override void OnPreRender()
	{
		if ( !Active || _look is null ) return;
		if ( IsEmitting && Intensity > 0 ) AddPoint();
		else _paused = true;
		RemoveOld();
		_strip ??= new( Scene.SceneWorld, _look.Material );
		_strip.Begin();
		if ( Fade > 0 )
			for ( int i = 0; i + 1 < _points.Count; i++ ) Draw( i );
		_strip.End();
	}

	void AddPoint()
	{
		float now = Time.Now;
		var axis = (_look.IgnoresRotation ? Vector3.Up : WorldRotation.Up) * (_look.Length * _scale);
		var low = _look.Centered ? WorldPosition - axis / 2 : WorldPosition;
		if ( _points.Count > 0 && _points[^1] is var last && low.Distance( last.Low ) is var step && step > JumpDistance && step > JumpSpeed * (now - last.Time) )
		{
			_points.Clear();
			_paused = true;
		}
		float alpha = Intensity.Clamp( 0, 1 ) * (_look.EaseInTime > 0 ? ((now - _born) / _look.EaseInTime).Clamp( 0, 1 ) : 1);
		bool starts = _paused || _points.Count == 0;
		var point = new Point( low, low + axis, WorldRotation * _look.Velocity, now, 0, alpha, starts );
		if ( starts )
		{
			_paused = false;
			_points.Add( point );
			return;
		}

		// The newest point stays at the object, until it is far enough from the one before.
		bool isLoose = _points.Count > 1 && !_points[^1].Starts;
		var fixedPoint = isLoose ? _points[^2] : _points[^1];
		float moved = MathF.Max( point.Low.Distance( fixedPoint.Low ), point.High.Distance( fixedPoint.High ) );
		point = point with { Distance = fixedPoint.Distance + (point.Low + point.High).Distance( fixedPoint.Low + fixedPoint.High ) / 2 };
		bool isStill = moved <= _look.MoveEpsilon;
		if ( !isLoose && isStill ) _points[^1] = point with { Starts = true };
		else if ( isLoose && (isStill || now - fixedPoint.Time < _look.PointInterval) ) _points[^1] = point;
		else _points.Add( point );
	}

	void RemoveOld()
	{
		// One that is too old stays, because the ribbon ends somewhere between it and the next.
		float oldest = Time.Now - _look.EdgeTime;
		int old = 0;
		while ( old < _points.Count && _points[old].Time <= oldest && (old + 1 == _points.Count || _points[old + 1].Time <= oldest) ) old++;
		if ( old > 0 ) _points.RemoveRange( 0, old );
	}

	/// <summary>Draws the ribbon from a point to the next, as a curve through those around them.</summary>
	void Draw( int index )
	{
		var from = _points[index];
		var to = _points[index + 1];
		float span = to.Time - from.Time;
		if ( to.Starts || span <= 0 )
		{
			_strip.Break();
			return;
		}
		var before = index > 0 && !from.Starts ? _points[index - 1] : from;
		var after = index + 2 < _points.Count && !_points[index + 2].Starts ? _points[index + 2] : to;
		float startSpan = span / MathF.Max( to.Time - before.Time, 0.0001f ), endSpan = span / MathF.Max( after.Time - from.Time, 0.0001f );
		var (lowStart, lowEnd) = ((to.Low - before.Low) * startSpan, (after.Low - from.Low) * endSpan);
		var (highStart, highEnd) = ((to.High - before.High) * startSpan, (after.High - from.High) * endSpan);

		var camera = Scene.Camera?.WorldPosition ?? from.Low;
		float first = MathF.Max( 0, (Time.Now - _look.EdgeTime - from.Time) / span );
		for ( int i = 0; i <= _look.Subdivision; i++ )
		{
			float t = MathX.Lerp( first, 1, i / (float)_look.Subdivision );
			float age = Time.Now - MathX.Lerp( from.Time, to.Time, t );
			float life = (age / _look.EdgeTime).Clamp( 0, 1 );
			var drift = Vector3.Lerp( from.Velocity, to.Velocity, t ) * age + _look.Acceleration * (age * age / 2);
			var color = _look.ColorAt( life );
			color.a *= MathX.Lerp( from.Alpha, to.Alpha, t ) * (1 - life) * Fade;
			float u = _look.TextureFollowsLife ? life : _offset + MathX.Lerp( from.Distance, to.Distance, t ) * _look.TextureScale;
			var low = Hermite( from.Low, to.Low, lowStart, lowEnd, t ) + drift;
			var high = Hermite( from.High, to.High, highStart, highEnd, t ) + drift;
			float least = low.Distance( camera ) * LeastWidth, width = low.Distance( high );
			if ( width < least && width > 0 )
			{
				var wider = (high - low) * ((least / width - 1) / 2);
				(low, high) = (low - wider, high + wider);
			}
			_strip.Add( low, high, new Vector2( u, 0 ), new Vector2( u, 1 ), color, life );
		}
	}

	static Vector3 Hermite( Vector3 from, Vector3 to, Vector3 start, Vector3 end, float t )
	{
		float t2 = t * t, t3 = t2 * t;
		return from * (2 * t3 - 3 * t2 + 1) + start * (t3 - 2 * t2 + t) + to * (3 * t2 - 2 * t3) + end * (t3 - t2);
	}
}
