using System;

namespace EvolutionEngine;

/// <summary>A light of an effect, which can flicker. It has no shadows, because effects have many.</summary>
public sealed class FxLight : FxElement
{
	/// <summary>The game's brightness has no unit, so this is by eye.</summary>
	const float IntensityPerBrightness = 8;
	const float ShortestFade = 0.1f;
	/// <summary>How far the noise of the engine goes on before it is another value.</summary>
	const float NoiseCell = 100;

	PointLight _light;
	FxCurve _curve;
	string _flicker;
	float _brightness, _rate, _depth, _pulseBase, _warmUp, _coolDown, _age, _seed;
	float _life = float.PositiveInfinity;

	public override bool IsDone => _age >= _life + _coolDown;

	public override void Finish()
	{
		if ( _life < float.PositiveInfinity ) return;
		_life = _age;
		_coolDown = MathF.Max( _coolDown, ShortestFade );
	}

	internal override bool Setup( FxContext context, FxData data )
	{
		if ( FxData.ColorOf( data.Numbers( "Color" ) ) is not { } color ) color = Color.White;
		_brightness = data.Number( "Brightness", 1 ) * IntensityPerBrightness;
		float radius = data.Number( "Radius", 10 ) * ModelLoader.InchesPerMeter * context.Scale;
		if ( _brightness <= 0 || radius <= 0 ) return false;

		// A light that is off is only on for its flash.
		float flash = data.Number( "FlashDuration" );
		if ( data.Is( "HasLifeSpan" ) ) _life = data.Number( "LifeSpan", flash > 0 ? flash : 1 );
		else if ( !data.Is( "On", true ) ) _life = flash;
		if ( _life <= 0 ) return false;

		_warmUp = data.Number( "WarmUpTime" );
		_coolDown = data.Number( "CoolDownTime" );
		_curve = data.Curve( "BrightnessCurve" );
		_flicker = data.Text( "LightEffect" );
		_rate = data.Number( "EffectRate", 1 );
		_depth = MathF.Min( data.Number( "EffectSecondary" ), 1 );
		_pulseBase = data.Number( "PulseBase" );
		_seed = Game.Random.Float( 1000 );

		_light = AddComponent<PointLight>();
		_light.Shadows = false;
		_light.LightColor = color.WithAlpha( 1 );
		_light.Radius = radius;
		Show();
		return true;
	}

	protected override void OnUpdate()
	{
		if ( !Active || !_light.IsValid() ) return;
		_age += Time.Delta;
		Show();
	}

	void Show()
	{
		float level = Intensity;
		if ( _age < _warmUp ) level *= _age / _warmUp;
		if ( _age > _life ) level *= _coolDown > 0 ? MathF.Max( 1 - (_age - _life) / _coolDown, 0 ) : 0;
		if ( _curve is not null && _life < float.PositiveInfinity ) level *= _curve.At( MathF.Min( _age / _life, 1 ) );
		_light.Intensity = _brightness * level * Flicker();
	}

	float Flicker()
	{
		float time = _age * _rate;
		return _flicker switch
		{
			"FLICKER_PERLIN" => 1 + (Sandbox.Utility.Noise.Perlin( time * NoiseCell, _seed ) * 2 - 1) * _depth,
			"FLICKER" => 1 - Game.Random.Float( 1 ) * MathF.Min( _depth, 0.5f ),
			"PULSE" => _pulseBase + (1 - _pulseBase) * (0.5f + 0.5f * MathF.Sin( time * MathF.Tau )),
			_ => 1
		};
	}
}
