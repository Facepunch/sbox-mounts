using System;

namespace EvolutionEngine;

/// <summary>
/// Particles of the game. The engine moves and draws them, and this makes them and gives them their looks.
/// Ribbons are drawn as a trail, and casters play another effect on what is below them.
/// </summary>
public sealed partial class FxParticles : FxElement
{
	const float InchesPerMeter = ModelLoader.InchesPerMeter;
	const float Gravity = 9.81f * InchesPerMeter;

	/// <summary>Something that jumps further than this in a frame, in inches, was moved there and did not travel.</summary>
	const float LongestStep = 500;

	Look _look;
	ParticleEffect _effect;
	float _scale = 1, _elapsed, _delay, _emissionTime, _pending, _bulk = 1;
	bool _firstPerson, _started, _finished;
	Vector3 _velocity, _lastPosition;

	// These are for the particles, which are updated on other threads.
	float _delta, _flowTime, _brightness = 1;
	Vector3 _cameraPosition;
	Rotation _rotation;

	/// <inheritdoc/>
	public override bool IsDone => _caster is not null ? IsCasterDone : _finished && (_trail.IsValid() ? _elapsed > _trailEnd : !_effect.IsValid() || _effect.ParticleCount == 0);

	/// <inheritdoc/>
	public override void Finish()
	{
		if ( _finished ) return;
		_finished = true;
		if ( _trail.IsValid() )
		{
			_trail.Emitting = false;
			_trailEnd = _elapsed + _trail.LifeTime;
		}
		_cast?.Finish();
	}

	internal override bool Setup( FxContext context, FxData data )
	{
		if ( Application.IsDedicatedServer ) return false;
		if ( data.Kind == FxKind.ParticleCaster ) return SetupCaster( context, data );

		_look = Look.Find( context, data );
		// FxTracer draws the streaks of bullets, because it knows where they end.
		if ( _look is null || _look.Shape == Shape.Tracer ) return false;
		// The gun in the hand is drawn after the engine has copied what can be bent.
		if ( context.IsFirstPerson && _look.Distortion is not null ) return false;
		_scale = context.Scale;
		_firstPerson = context.IsFirstPerson;
		_velocity = context.Velocity;
		if ( _look.Nozzle == Nozzle.Body ) FindLimbs( context.Body );
		_delay = Pick( _look.Delay );
		_emissionTime = Pick( _look.EmissionTime );
		if ( _look.Shape == Shape.Ribbon ) return SetupRibbon();

		// Fewer but larger particles keep the look of thousands of them.
		_bulk = MathF.Min( MathF.Sqrt( MathF.Max( _look.Alive / MostParticles, 1 ) ), 2 );
		var life = _look.Life;

		// What is added to an active object is enabled right away, before it has its values.
		bool enabled = GameObject.Enabled;
		GameObject.Enabled = false;
		_effect = AddComponent<ParticleEffect>();
		_effect.MaxParticles = MostParticles;
		_effect.Lifetime = new ParticleFloat( life.Min, life.Max );
		_effect.LocalSpace = _look.IsLocal ? 1 : 0;
		_effect.ApplyColor = _effect.ApplyAlpha = _effect.ApplyShape = _effect.ApplyRotation = _effect.SheetSequence = false;
		_effect.StartVelocity = 0;
		_effect.Damping = 0;
		_effect.Force = false;
		if ( _look.Collides )
		{
			_effect.Collision = true;
			_effect.CollisionRadius = 0.5f;
			_effect.CollisionIgnore = new TagSet( ["player", "trigger"] );
			_effect.Bounce = _look.Bounce;
			_effect.Friction = 0.2f;
			_effect.DieOnCollisionChance = 0;
		}
		_effect.OnPreStep = Step;
		_effect.OnStep = UpdateParticle;
		if ( _look.Models is null ) AddSprites();
		else AddModels();
		GameObject.Enabled = enabled;
		return true;
	}

	void AddSprites()
	{
		var renderer = AddComponent<ParticleSpriteRenderer>();
		renderer.Sprite = _look.Sprite;
		renderer.Scale = 1;
		renderer.Additive = _look.Additive;
		renderer.Shadows = false;
		renderer.Lighting = _look.IsLit;
		renderer.Alignment = _look.Shape == Shape.Billboard ? ParticleSpriteRenderer.BillboardAlignment.LookAtCamera : ParticleSpriteRenderer.BillboardAlignment.Particle;
		renderer.SortMode = _look.Additive ? ParticleSpriteRenderer.ParticleSortMode.Unsorted : ParticleSpriteRenderer.ParticleSortMode.ByDistance;
		renderer.DepthFeather = _firstPerson ? 0 : _look.Feather * _scale;
		// The game is seen from behind the player, so these would hide all that is close to the hands.
		renderer.CameraFadeNear = 0;
		renderer.CameraFadeFar = _firstPerson ? 0 : _look.CameraFade;
		if ( _look.Distortion is { } distortion )
		{
			renderer.Refraction = true;
			renderer.NormalTexture = distortion;
			// It bends less and less, since how clear a particle is does not count for this.
			renderer.RefractionStrength = new ParticleFloat { Type = ParticleFloat.ValueType.Curve, Evaluation = ParticleFloat.EvaluationType.Life, CurveA = new Curve( new Curve.Frame( 0, 20 ), new Curve.Frame( 1, 0 ) ) };
		}
		if ( _firstPerson ) UseViewModelLayer( renderer.RenderOptions );
	}

	void AddModels()
	{
		var renderer = AddComponent<ParticleModelRenderer>();
		renderer.Choices = _look.Models.Select( x => (ParticleModelRenderer.ModelEntry)x ).ToList();
		renderer.MaterialOverride = _look.ModelMaterial;
		renderer.RotateWithGameObject = false;
		renderer.Scale = 1;
		renderer.CastShadows = false;
		if ( _firstPerson ) UseViewModelLayer( renderer.RenderOptions );
	}

	/// <summary>Draws in the layer of the gun, which is in front of the world.</summary>
	static void UseViewModelLayer( RenderOptions options )
	{
		options.Game = false;
		options.Overlay = true;
	}

	protected override void OnUpdate()
	{
		if ( !Active ) return;
		if ( _caster is not null ) UpdateCaster();
		else if ( _trail.IsValid() ) UpdateRibbon();
	}

	static float Pick( (float Min, float Max) range ) => range.Min == range.Max ? range.Min : Game.Random.Float( range.Min, range.Max );
}
