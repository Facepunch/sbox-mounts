using Sandbox;
using System.Collections.Generic;

namespace UnrealEngine2.Base;

public sealed class DistanceBeamRenderer : Component
{
	[Property] public ParticleEffect Effect { get; set; }
	[Property] public Material Material { get; set; }
	[Property] public Vector2 Distance { get; set; }
	[Property] public int LowPoints { get; set; }
	[Property] public int HighPoints { get; set; }
	[Property] public BBox LowNoise { get; set; }
	[Property] public BBox HighNoise { get; set; }
	[Property] public float TextureU { get; set; }
	[Property] public bool Local { get; set; }
	[Property] public bool ViewModel { get; set; }

	readonly List<SceneLineObject> lines = new();

	protected override void OnPreRender()
	{
		if ( !Graphics.IsAvailable || !Effect.IsValid() ) return;
		var particles = Effect.Particles;
		for ( int i = 0; i < particles.Count; i++ )
		{
			if ( i == lines.Count )
			{
				var line = new SceneLineObject( Scene.SceneWorld ) { Material = Material, Opaque = false };
				line.Flags.ExcludeGameLayer = ViewModel;
				line.Flags.ViewModelLayer = ViewModel;
				lines.Add( line );
			}
			Draw( lines[i], particles[i] );
		}
		for ( int i = particles.Count; i < lines.Count; i++ ) lines[i].RenderingEnabled = false;
	}

	void Draw( SceneLineObject line, Particle particle )
	{
		int seed = ((IDynamicFloatContext)particle).RandomSeed;
		float length = float.Lerp( Distance.x, Distance.y, Game.Random.FloatDeterministic( seed ) );
		var origin = Local ? WorldPosition : particle.StartPosition;
		var rotation = Local ? WorldRotation : Rotation.Identity;
		var displacement = particle.Velocity.Normal * length;
		int coarse = System.Math.Max( 1, LowPoints - 1 );
		int fine = System.Math.Max( 1, HighPoints - 1 );
		var color = particle.Color * particle.Alpha;
		line.RenderingEnabled = true;
		line.StartLine();
		for ( int i = 0; i <= fine; i++ )
		{
			float t = i / (float)fine;
			var pos = origin + displacement * t;
			if ( i > 0 && i < fine )
			{
				float at = t * coarse;
				int left = (int)at;
				var a = left == 0 ? Vector3.Zero : Noise( LowNoise, seed + left * 3 );
				var b = left + 1 == coarse ? Vector3.Zero : Noise( LowNoise, seed + (left + 1) * 3 );
				pos += rotation * (Vector3.Lerp( a, b, at - left ) + Noise( HighNoise, seed + (LowPoints + i) * 3 ));
			}
			line.AddLinePoint( pos, color, particle.Size.x, TextureU * t );
		}
		line.EndLine();
	}

	static Vector3 Noise( BBox range, int seed ) => range.Mins + range.Size * new Vector3(
		Game.Random.FloatDeterministic( seed ), Game.Random.FloatDeterministic( seed + 1 ), Game.Random.FloatDeterministic( seed + 2 ) );

	protected override void OnDisabled()
	{
		foreach ( var line in lines ) line.Delete();
		lines.Clear();
	}
}
