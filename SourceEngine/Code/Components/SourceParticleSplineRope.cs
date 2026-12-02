using System;

namespace Source1;

/// <summary>Joins neighboring particles into the textured spline authored by a PCF rope renderer.</summary>
[Category( "Source 1" )]
public sealed class SourceParticleSplineRope : Renderer
{
	[RequireComponent] public ParticleEffect Effect { get; set; }
	[Property] public string MountName { get; set; }
	[Property] public string MaterialName { get; set; }
	[Property] public float TextureScale { get; set; } = 1;
	[Property] public bool Additive { get; set; }
	[Property] public int Subdivisions { get; set; } = 3;
	[Property] public float ScrollRate { get; set; }
	[Property] public float Offset { get; set; }

	SceneLineObject line;
	TimeSince started;

	protected override void OnEnabled()
	{
		if ( !Graphics.IsAvailable || MountedEffects.BeamTexture( MaterialName, MountName )?.Material is not { IsValid: true } material ) return;
		line = new SceneLineObject( Scene.SceneWorld ) { Opaque = false, RenderingEnabled = false };
		line.Attributes.SetCombo( "D_SOURCE_ALPHA_BLEND", !Additive );
		line.Material = material;
		line.SamplerState = new() { Filter = Sandbox.Rendering.FilterMode.Anisotropic, AddressModeU = Sandbox.Rendering.TextureAddressMode.Wrap, AddressModeV = Sandbox.Rendering.TextureAddressMode.Wrap };
		line.Flags.CastShadows = false;
		started = 0;
	}

	protected override void OnPreRender()
	{
		if ( !line.IsValid() ) return;
		var particles = Effect.Particles;
		line.RenderingEnabled = particles.Count >= 2;
		if ( !line.RenderingEnabled ) return;
		RenderOptions.Apply( line );
		line.Tags.SetFrom( Tags );
		line.StartLine();
		var coord = Offset + started * ScrollRate;
		var first = particles[0];
		line.AddLinePoint( first.Position, Tint( first ), first.Size.x * 0.25f, coord * TextureScale );
		for ( int i = 1; i < particles.Count; i++ )
		{
			var a = particles[i - 1];
			var b = particles[i];
			var p0 = particles[Math.Max( i - 2, 0 )].Position;
			var p3 = particles[Math.Min( i + 1, particles.Count - 1 )].Position;
			var length = a.Position.Distance( b.Position );
			for ( int step = 1; step <= Subdivisions; step++ )
			{
				float t = (float)step / Subdivisions;
				var position = Vector3.CatmullRomSpline( p0, a.Position, b.Position, p3, t );
				// The line takes half-width, and a Source rope is one particle radius wide.
				var halfWidth = MathX.Lerp( a.Size.x, b.Size.x, t ) * 0.25f;
				line.AddLinePoint( position, Color.Lerp( Tint( a ), Tint( b ), t ), halfWidth, (coord + length * t) * TextureScale );
			}
			coord += length;
		}
		line.EndLine();
	}

	static Color Tint( Particle p ) => p.Color.WithAlpha( p.Color.a * p.Alpha );

	protected override void OnDisabled()
	{
		line?.Delete();
		line = null;
	}
}
