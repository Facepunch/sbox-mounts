namespace Unity;

/// <summary>How a particle material looks, read from Unity's particle, high definition and Shader Graph materials alike.</summary>
/// <param name="SoftDistance">How far behind a particle the scene has to be, in inches, before it shows at full strength; 0 for no fade.</param>
internal readonly record struct ParticleLook( ObjectRef Texture, Color Tint, ParticleBlend Blend, bool Fog, float SoftDistance )
{
	public static ParticleLook From( MaterialData data, string shader )
	{
		var texture = data.Slot( MaterialData.Role.Color ) is { } slot ? data.Texture( slot ) : default;
		var tint = new[] { "_BaseColor", "_UnlitColor", "_Color", "_TintColor", "_Tint" }
			.Where( data.Colors.ContainsKey ).Select( n => data.Colors[n] ).FirstOrDefault( Color.White );
		ParticleBlend blend;
		if ( shader.StartsWith( "Particles/Standard", StringComparison.Ordinal ) )
		{
			// The built-in particle shaders' rendering mode
			blend = (int)data.Float( "_Mode", 2 ) switch
			{
				0 => ParticleBlend.Opaque, 1 => ParticleBlend.Cutout, 3 => ParticleBlend.Premultiplied,
				4 => ParticleBlend.Additive, 6 => ParticleBlend.Multiply, _ => ParticleBlend.Alpha
			};
		}
		else if ( shader.Contains( "Additive", StringComparison.OrdinalIgnoreCase ) )
		{
			blend = ParticleBlend.Additive;
			// The legacy additive shaders double their tint.
			if ( data.Colors.ContainsKey( "_TintColor" ) ) tint = new Color( tint.r * 2, tint.g * 2, tint.b * 2, tint.a * 2 );
		}
		else if ( data.Floats.ContainsKey( "_SurfaceType" ) )
		{
			// The high definition pipeline's surface options, which its Shader Graphs share
			blend = data.Float( "_SurfaceType" ) == 0
				? (data.Float( "_AlphaCutoffEnable" ) != 0 ? ParticleBlend.Cutout : ParticleBlend.Opaque)
				: (int)data.Float( "_BlendMode" ) switch { 1 => ParticleBlend.Additive, 4 => ParticleBlend.Premultiplied, _ => ParticleBlend.Alpha };
		}
		else blend = ParticleBlend.Alpha;
		bool fog = !data.Floats.ContainsKey( "_EnableFogOnTransparent" ) || data.Float( "_EnableFogOnTransparent" ) != 0;
		// The built-in particle shaders' soft particles, in metres
		float soft = data.Float( "_SoftParticlesEnabled" ) != 0
			? Math.Max( 0, data.Float( "_SoftParticlesFarFadeDistance", 1 ) - data.Float( "_SoftParticlesNearFadeDistance" ) ) * Space.Scale
			: 0;
		return new ParticleLook( texture, tint, blend, fog, soft );
	}
}

public enum ParticleBlend { Alpha, Additive, Premultiplied, Multiply, Opaque, Cutout }
