using System;

namespace Source1;

[Category( "Source 1" )]
public sealed class SourceParticleAlpha : ParticleController
{
	// Component enable order can vary on a prefab clone. Apply alpha writes in the PCF's order.
	[Property] public SourceParticleAlphaOperator[] Operators { get; set; } = [];
	[Property] public SourceParticleRadiusAlpha RadiusAlpha { get; set; }
	[Property] public Vector2 EmissionWindow { get; set; }
	float _age;

	protected override void OnEnabled()
	{
		_age = 0;
		base.OnEnabled();
	}

	protected override void OnParticleCreated( Particle particle )
	{
		if ( RadiusAlpha is null ) particle.Alpha = SpawnAlpha( particle );
	}

	float SpawnAlpha( Particle particle ) => EmissionWindow.y > 0
		? ParticleEffect.Alpha.Evaluate( Math.Clamp( (_age - particle.Age - EmissionWindow.x) / EmissionWindow.y, 0, 1 ), particle.Rand( 8525 ) )
		: InitialAlpha( ParticleEffect, particle );

	internal static float InitialAlpha( ParticleEffect effect, Particle particle ) => effect.Alpha.Evaluate( particle, 8525 );

	protected override void OnBeforeStep( float delta )
	{
		_age += delta;
		foreach ( var op in Operators ) op.BeginStep( _age, delta );
	}

	protected override void OnParticleStep( Particle particle, float life )
	{
		var initial = SpawnAlpha( particle );
		if ( RadiusAlpha is not null ) initial = RadiusAlpha.Remap( particle, initial );
		for ( int i = 0; i < Operators.Length; i++ )
			Operators[i].Apply( particle, particle.LifeDelta, initial, i );
	}
}

[Category( "Source 1" )]
public sealed class SourceParticleVisibility : ParticleController
{
	private const int AlternateAlphaSeed = 16;

	[Property] public Vector2 Distance { get; set; }
	[Property] public Vector2 AlphaScale { get; set; } = Vector2.One;
	[Property] public Vector2 RadiusScale { get; set; } = Vector2.One;
	[Property] public ParticleFloat AlternateAlpha { get; set; } = 1;
	[Property] public Curve AlternateOverLife { get; set; } = 1;

	protected override void OnAfterStep( float delta )
	{
		var visibility = 1f;
		if ( Distance.x != Distance.y && Scene.Camera is { IsValid: true } camera )
		{
			var distance = WorldPosition.Distance( camera.WorldPosition );
			visibility = SourceParticleMath.RemapClamped( distance, Distance.x, Distance.y, 0, 1 );
		}

		var alpha = float.Lerp( AlphaScale.x, AlphaScale.y, visibility );
		var radius = float.Lerp( RadiusScale.x, RadiusScale.y, visibility );
		foreach ( var particle in ParticleEffect.Particles )
		{
			// Shape and tint are rebuilt each step. Leave the simulation alpha intact between fade operators.
			var alternate = AlternateAlpha.Evaluate( particle, AlternateAlphaSeed ) * AlternateOverLife.Evaluate( particle.LifeDelta );
			particle.Color = particle.Color.WithAlpha( particle.Color.a * alpha * alternate );
			particle.Size *= radius;
		}
	}
}

/// <summary>Sets initial opacity from the authored radius, keeping the same starting alpha for lifetime fades.</summary>
[Category( "Source 1" )]
public sealed class SourceParticleRadiusAlpha : SourceParticleInitializer
{
	[Property] public Vector2 Radius { get; set; }
	[Property] public Vector2 Output { get; set; }
	[Property] public bool ScaleInitial { get; set; }
	[Property] public bool OnlyInRange { get; set; }
	ParticleEffect _effect;

	protected override void OnEnabled() => _effect = GetComponent<ParticleEffect>();

	internal override void Initialize( Particle particle ) => particle.Alpha = Remap( particle, SourceParticleAlpha.InitialAlpha( _effect, particle ) );

	internal float Remap( Particle particle, float initial )
	{
		var radius = particle.StartScale * 0.5f;
		if ( OnlyInRange && (radius < Radius.x || radius > Radius.y) ) return initial;
		var alpha = SourceParticleMath.RemapClamped( radius, Radius.x, Radius.y, Output.x, Output.y );
		return ScaleInitial ? initial * alpha : alpha;
	}
}

public abstract class SourceParticleAlphaOperator : Component
{
	internal virtual void BeginStep( float age, float delta ) { }
	internal abstract void Apply( Particle particle, float life, float initial, int index );
}

[Category( "Source 1" )]
public sealed class SourceParticleCreationAlpha : SourceParticleAlphaOperator
{
	[Property] public Vector2 Input { get; set; }
	[Property] public Vector2 Output { get; set; }
	float _age;

	internal override void BeginStep( float age, float delta ) => _age = age;

	internal override void Apply( Particle particle, float life, float initial, int index )
	{
		particle.Alpha = SourceParticleMath.RemapClamped( _age - particle.Age, Input.x, Input.y, Output.x, Output.y );
	}
}

[Category( "Source 1" )]
public sealed class SourceParticleAlphaDistance : SourceParticleAlphaOperator
{
	[Property] public Vector2 Distance { get; set; }
	[Property] public Vector2 Output { get; set; }
	[Property] public bool ModelOrigin { get; set; }
	[Property] public bool ScaleInitial { get; set; }
	[Property] public bool ScaleCurrent { get; set; }
	[Property] public bool OnlyInRange { get; set; }
	[Property] public Vector2 FadeIn { get; set; }
	[Property] public Vector2 FadeOut { get; set; }
	[Property] public float Period { get; set; }
	Vector3 _origin;
	float _strength;

	internal override void BeginStep( float age, float delta )
	{
		var target = ModelOrigin ? GetComponent<ParticleModelEmitter>( true )?.Target : GameObject;
		_strength = target.IsValid() ? SourceParticleMath.Strength( age, FadeIn, FadeOut, Period ) : 0;
		if ( _strength > 0 ) _origin = target.WorldPosition;
	}

	internal override void Apply( Particle particle, float life, float initial, int index )
	{
		if ( _strength <= 0 ) return;
		var distance = particle.Position.Distance( _origin );
		if ( OnlyInRange && (distance < Distance.x || distance > Distance.y) ) return;
		var alpha = SourceParticleMath.RemapClamped( distance, Distance.x, Distance.y, Output.x, Output.y );
		if ( ScaleInitial ) alpha *= initial;
		if ( ScaleCurrent ) alpha *= particle.Alpha;
		particle.Alpha = float.Lerp( particle.Alpha, alpha, _strength );
	}
}

[Category( "Source 1" )]
public sealed class SourceParticleAlphaFade : SourceParticleAlphaOperator
{
	[Property] public Vector2 Duration { get; set; }
	[Property] public float Offset { get; set; }
	[Property] public float Exponent { get; set; } = 1;
	[Property] public bool Proportional { get; set; } = true;
	[Property] public bool FadeOut { get; set; }
	[Property] public float Edge { get; set; }
	[Property] public bool Ease { get; set; } = true;
	[Property] public float Bias { get; set; } = 0.5f;

	internal override void Apply( Particle particle, float life, float initial, int index )
	{
		var duration = float.Lerp( Duration.x, Duration.y, MathF.Pow( particle.Rand( index ), Exponent ) );
		var lifespan = Proportional ? 1 : particle.DeathTime - particle.BornTime;
		var elapsed = life * lifespan - (FadeOut ? lifespan - Offset - duration : Offset);
		if ( elapsed < 0 || elapsed >= duration ) return;
		var t = elapsed / duration;
		t = Ease ? SourceParticleMath.SimpleSpline( t ) : SourceParticleMath.Bias( t, Bias );
		particle.Alpha = initial * (FadeOut ? float.Lerp( 1, Edge, t ) : float.Lerp( Edge, 1, t ));
	}
}

[Category( "Source 1" )]
public sealed class SourceParticleAlphaOscillation : SourceParticleAlphaOperator
{
	[Property] public ParticleFloat Start { get; set; }
	[Property] public ParticleFloat End { get; set; }
	[Property] public ParticleFloat Rate { get; set; }
	[Property] public ParticleFloat Frequency { get; set; }
	[Property] public float Phase { get; set; }
	[Property] public float Multiplier { get; set; }
	[Property] public bool Proportional { get; set; }
	[Property] public bool ProportionalWindow { get; set; }
	[Property] public Vector2 FadeIn { get; set; }
	[Property] public Vector2 FadeOut { get; set; }
	[Property] public float Period { get; set; }
	float _age, _step;

	internal override void BeginStep( float age, float delta )
	{
		_age = age;
		_step = delta * SourceParticleMath.Strength( _age, FadeIn, FadeOut, Period );
	}

	internal override void Apply( Particle particle, float life, float initial, int index )
	{
		if ( _step <= 0 ) return;
		var time = ProportionalWindow ? life : life * (particle.DeathTime - particle.BornTime);
		if ( time < Start.Evaluate( particle, index ) || time >= End.Evaluate( particle, index + 1 ) ) return;
		var frequency = Frequency.Evaluate( particle, index );
		var phase = Proportional ? Multiplier * life * frequency + Phase : (Multiplier * _age + Phase) * frequency;
		particle.Alpha = Math.Clamp( particle.Alpha + Rate.Evaluate( particle, index ) * SourceParticleMath.OscillationWave( phase ) * _step, 0, 1 );
	}
}
