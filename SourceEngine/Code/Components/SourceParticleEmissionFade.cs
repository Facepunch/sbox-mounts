namespace Source1;

/// <summary>Modulates a continuous emitter's rate by the authored system-time fade.</summary>
[Category( "Source 1" )]
public sealed class SourceParticleEmissionFade : ParticleController
{
	[Property] public ParticleEmitter Emitter { get; set; }
	[Property] public float Rate { get; set; }
	[Property] public Vector2 FadeIn { get; set; }
	[Property] public Vector2 FadeOut { get; set; }
	[Property] public float Period { get; set; }
	float _age;

	protected override void OnEnabled()
	{
		_age = 0;
		base.OnEnabled();
	}

	protected override void OnBeforeStep( float delta )
	{
		_age += delta;
		var time = Period > 0 ? _age / Period % 1 : _age;
		var strength = time < FadeIn.x || (FadeOut.y > 0 && time > FadeOut.y) ? 0f : 1f;
		if ( FadeIn.y > FadeIn.x ) strength = System.Math.Min( strength, SourceParticleMath.RemapClamped( time, FadeIn.x, FadeIn.y, 0, 1 ) );
		if ( FadeOut.y > FadeOut.x ) strength = System.Math.Min( strength, SourceParticleMath.RemapClamped( time, FadeOut.x, FadeOut.y, 1, 0 ) );
		Emitter.Rate = Rate * strength;
	}
}
