namespace Source1;

/// <summary>
/// Source's render_rope: one ribbon through the effect's living particles in the order they were born, as wide as each
/// particle's radius (like Source's beams, whose width is the full width) and tinted by its color and alpha, its texture
/// across the rope and repeating along it. <see cref="PercentageAlpha"/> is C_OP_RemapPercentageBetweenTwoControlPointsToScalar
/// on alpha with control point 1 set from the oldest particle, the rope fading in from the newest end as Titanfall's bolts do.
/// </summary>
[Title( "Source Particle Rope" )]
[Category( "Source 1" )]
public sealed class SourceParticleRope : Component, Component.ExecuteInEditor
{
	[Property] public Texture Texture { get; set; }
	[Property] public bool Additive { get; set; }
	[Property] public float Brightness { get; set; } = 1;
	/// <summary>Rope length per texture repeat; zero stretches the texture once over the rope.</summary>
	[Property] public float UnitsPerTexture { get; set; }
	[Property] public float Scroll { get; set; }
	/// <summary>Percentage minimum and maximum along the rope from its newest particle, and the alpha scale they map to (the default is no change).</summary>
	[Property] public Vector4 PercentageAlpha { get; set; } = new( 0, 0, 1, 1 );
	/// <summary>
	/// The alternate alpha (Source's particle field 16), which a Respawn rope with "post-multiply alpha with alpha alternate"
	/// draws with too: its percentage remap along the rope, and its scale over each particle's life.
	/// </summary>
	[Property] public Vector4 PercentageAlpha2 { get; set; } = new( 0, 0, 1, 1 );
	[Property] public Curve Alpha2OverLife { get; set; } = 1;

	ParticleEffect _effect;
	LineRenderer _line;
	readonly List<Particle> _particles = [];

	protected override void OnEnabled()
	{
		_effect = GetComponent<ParticleEffect>();
		var go = new GameObject( GameObject, true, "rope" ) { Flags = GameObjectFlags.NotSaved | GameObjectFlags.Hidden, NetworkMode = NetworkMode.Never };
		_line = go.AddComponent<LineRenderer>();
		_line.UseVectorPoints = true;
		_line.VectorPoints = [];
		_line.Opaque = false;
		_line.Additive = Additive;
		_line.CastShadows = false;
		_line.Lighting = false;
#pragma warning disable CS0618
		_line.Texturing = _line.Texturing with
		{
			Texture = Texture,
			WorldSpace = UnitsPerTexture > 0,
			UnitsPerTexture = UnitsPerTexture > 0 ? UnitsPerTexture : 10,
			Scale = 1,
			Scroll = Scroll,
		};
#pragma warning restore CS0618
	}

	protected override void OnDisabled()
	{
		_line?.GameObject.Destroy();
		_line = null;
	}

	protected override void OnPreRender()
	{
		if ( !_line.IsValid() || !_effect.IsValid() ) return;
		_particles.Clear();
		_particles.AddRange( _effect.Particles );
		_particles.Sort( ( a, b ) => a.BornTime.CompareTo( b.BornTime ) );
		_line.Enabled = _particles.Count > 1;
		if ( _particles.Count < 2 ) return;

		var points = new List<Vector3>( _particles.Count );
		var lengths = new float[_particles.Count];
		for ( var i = 0; i < _particles.Count; i++ )
		{
			points.Add( _particles[i].Position );
			if ( i > 0 ) lengths[i] = lengths[i - 1] + _particles[i].Position.Distance( _particles[i - 1].Position );
		}
		var total = System.MathF.Max( lengths[^1], 0.001f );
		var widths = new Curve.Frame[_particles.Count];
		var colors = new Gradient.ColorFrame[_particles.Count];
		for ( var i = 0; i < _particles.Count; i++ )
		{
			var p = _particles[i];
			var t = lengths[i] / total;
			// The engine's particle size is the full width (twice the radius) and the line's width is a half-width
			// (line_cs offsets each side by it); Source's rope is as wide as the radius.
			widths[i] = new Curve.Frame( t, p.Size.x * 0.25f ) { Mode = Curve.HandleMode.Linear };
			var alpha = p.Alpha * p.Color.a;
			alpha *= SourceParticleMath.RemapClamped( 1 - t, PercentageAlpha.x, PercentageAlpha.y, PercentageAlpha.z, PercentageAlpha.w )
				* SourceParticleMath.RemapClamped( 1 - t, PercentageAlpha2.x, PercentageAlpha2.y, PercentageAlpha2.z, PercentageAlpha2.w )
				* Alpha2OverLife.Evaluate( p.LifeDelta );
			colors[i] = new Gradient.ColorFrame( t, Additive ? (p.Color * alpha * Brightness).WithAlpha( 1 ) : p.Color.WithAlpha( alpha ) );
		}
		_line.VectorPoints = points;
		_line.Width = new Curve( widths );
		_line.Color = new Gradient( colors );
	}
}
