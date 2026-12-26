using System;

namespace EvolutionEngine;

/// <summary>A beam from the object to a point in the world. It turns to the camera, and can wave and shoot forward.</summary>
public sealed class FxBeam : FxElement
{
	FxBeamLook _look;
	FxBeamStrip _strip;
	Vector3 _target;
	float _scale, _born, _lifespan;
	float? _finished;
	bool _done;

	public override bool IsDone => _done || _look is null;

	public override void Finish() => _finished ??= Time.Now;

	/// <summary>Moves the end, for beams that point at something.</summary>
	internal void PointAt( Vector3 target ) => _target = target;

	internal override bool Setup( FxContext context, FxData data )
	{
		if ( FxBeamLook.Of( context.Mount, data ) is not { } look ) return false;
		if ( context.Target is { } target ) _target = target;
		else if ( look.End is { } end ) _target = WorldPosition + WorldRotation * end * context.Scale;
		else return false;
		_look = look;
		_scale = context.Scale;
		_born = Time.Now;
		_lifespan = Game.Random.Float( look.Lifespan.Min, look.Lifespan.Max );
		return true;
	}

	protected override void OnDisabled()
	{
		_strip?.Delete();
		_strip = null;
	}

	// Later than what moves the start in this frame.
	protected override void OnPreRender()
	{
		if ( !Active || _done || _look is null ) return;
		float age = Time.Now - _born;
		if ( _lifespan > 0 && age >= _lifespan ) _finished ??= _born + _lifespan;
		float length = Length( age );
		_strip ??= new( Scene.SceneWorld, _look.Material );
		_strip.Begin();
		if ( length > 0 && Intensity > 0 && !_look.IsOver( age ) ) Draw( length, age );
		else if ( _finished is not null || _look.IsOver( age ) ) _done = true;
		_strip.End();
	}

	/// <summary>How far it reaches now, in inches.</summary>
	float Length( float age )
	{
		float length = MathF.Min( WorldPosition.Distance( _target ), _look.MaxLength );
		// The first frame already shows what the beam does in it.
		if ( _look.GrowthRate > 0 ) length = MathF.Min( length, (age + Time.Delta) * _look.GrowthRate );
		if ( _finished is not { } finished ) return length;
		return _look.RetractRate > 0 ? length - (Time.Now - finished) * _look.RetractRate : 0;
	}

	void Draw( float length, float age )
	{
		var start = WorldPosition;
		var direction = (_target - start).Normal;
		var turn = Rotation.LookAt( direction );
		var eye = Scene.Camera?.WorldPosition ?? start;
		int sections = (length / _look.SectionLength).CeilToInt().Clamp( 1, _look.MaxSections );
		var color = _look.ColorAt( age );
		color.a *= Intensity.Clamp( 0, 1 );
		for ( int plane = 0; plane < _look.Planes; plane++ )
		{
			_strip.Break();
			var roll = Rotation.FromAxis( direction, 180f * plane / _look.Planes );
			for ( int i = 0; i <= sections; i++ )
			{
				float along = i / (float)sections;
				float distance = along * length;
				var (offset, extraRadius) = _look.Wave( distance, length, age );
				var center = start + direction * distance + turn * offset * _scale;
				var side = _look.FacesCamera ? direction.Cross( eye - center ).Normal : turn.Up;
				side = roll * side * ((_look.RadiusAt( distance, age ) + extraRadius) * _scale);
				float v = (_look.TextureFollowsLength ? along : distance) * _look.TextureScale.y + _look.TextureOffset + _look.TexturePan * age;
				_strip.Add( center - side, center + side, new Vector2( v, 0 ), new Vector2( v, _look.TextureScale.x ),
					color.WithAlpha( color.a * FxBeamStrip.Envelope( along, _look.FadeBetweenPoints ) ), along );
			}
		}
	}
}
