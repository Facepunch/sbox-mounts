using System;

namespace EvolutionEngine;

public sealed partial class FxParticles
{
	/// <summary>How many points the width and the colour of a ribbon are given at.</summary>
	const int RibbonSteps = 8;

	TrailRenderer _trail;
	float _trailEnd;

	/// <summary>The particles of a ribbon are joined into a strip, which is a trail.</summary>
	bool SetupRibbon()
	{
		float life = _look.Life.Max, size = Pick( _look.Size ) * InchesPerMeter * _scale;
		bool enabled = GameObject.Enabled;
		GameObject.Enabled = false;
		_trail = AddComponent<TrailRenderer>();
		_trail.LifeTime = life;
		_trail.PointDistance = Math.Clamp( _look.RibbonSegment * InchesPerMeter, 1, 40 );
		_trail.MaxPoints = 128;
		_trail.Face = SceneLineObject.FaceMode.Camera;
		_trail.Opaque = false;
		_trail.CastShadows = false;
		_trail.BlendMode = _look.Additive ? BlendMode.Lighten : BlendMode.Normal;
		_trail.Texturing = new TrailTextureConfig
		{
			Material = _look.TrailMaterial,
			Texture = _look.TrailTexture,
			WorldSpace = _look.RibbonRepeat > 0,
			UnitsPerTexture = InchesPerMeter / MathF.Max( _look.RibbonRepeat, 0.01f ),
			Scale = 1,
			Scroll = _look.RibbonScroll
		};

		var widths = new Curve.Frame[RibbonSteps + 1];
		var colors = new Gradient.ColorFrame[RibbonSteps + 1];
		float mix = Game.Random.Float();
		for ( int i = 0; i <= RibbonSteps; i++ )
		{
			float time = i / (float)RibbonSteps;
			widths[i] = new Curve.Frame( time, size * MathF.Max( At( _look.SizeByLife, time ), 0 ) );
			var color = _look.IsColorRandom ? Color.Lerp( _look.Colors[0], _look.Colors[1], mix ) : ColorAt( time );
			float alpha = color.a * At( _look.FadeByLife, time );
			if ( _look.FadeIn > 0 ) alpha *= MathF.Min( time / _look.FadeIn, 1 );
			if ( _look.FadeOut < 1 ) alpha *= MathF.Min( (1 - time) / (1 - _look.FadeOut), 1 );
			colors[i] = new Gradient.ColorFrame( time, color.WithAlpha( Math.Clamp( alpha, 0, 1 ) ) );
		}
		_trail.Width = new Curve( widths );
		_trail.Color = new Gradient( colors );
		_trail.Emitting = _delay <= 0;
		if ( _firstPerson ) UseViewModelLayer( _trail.RenderOptions );
		GameObject.Enabled = enabled;
		return true;
	}

	void UpdateRibbon()
	{
		_elapsed += Time.Delta;
		if ( _finished ) return;
		_trail.Emitting = _elapsed >= _delay && Intensity > 0.01f;
		if ( _elapsed - _delay > _emissionTime ) Finish();
	}
}
