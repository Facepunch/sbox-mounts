using System;

namespace GoldSrc.Maps;

public sealed class BeamAnchor : Component
{
	[Property] public bool PointEntity { get; set; } = true;
}

[Title( "GoldSrc Beam Visual" ), Icon( "show_chart" )]
public sealed class BeamVisual : Component
{
	[Property] public EffectSprite Texture { get; set; }
	[Property] public LineRenderer Renderer { get; set; }
	[Property] public MapEntity StartEntity { get; set; }
	[Property] public MapEntity EndEntity { get; set; }
	[Property] public Vector3 StartPosition { get; set; }
	[Property] public Vector3 EndPosition { get; set; }
	[Property] public float Width { get; set; }
	[Property] public float Noise { get; set; }
	[Property] public float FrameStart { get; set; }
	[Property] public float FrameRate { get; set; }
	[Property] public float ScrollRate { get; set; }
	[Property] public Color Color { get; set; } = Color.White;
	[Property] public bool ShadeIn { get; set; }
	[Property] public bool ShadeOut { get; set; }
	[Property] public bool Ring { get; set; }
	[Property] public bool Expires { get; set; }
	[Property] public float Lifetime { get; set; }
	private TimeSince _age;
	private Material _material;
	private int _frame = -1;
	private bool _initialized;

	private const int NoiseSteps = 64;
	private float[] _noise;
	private double _noiseTime = double.NegativeInfinity;

	public void Initialize()
	{
		_initialized = true;
		_age = 0;
		_frame = -1;
		Renderer ??= GameObject.AddComponent<LineRenderer>();
		Renderer.UseVectorPoints = true;
		Renderer.VectorPoints = [];
		Renderer.Face = SceneLineObject.FaceMode.Camera;
		Renderer.Opaque = false;
		Renderer.Additive = true;
		Renderer.Lighting = false;
		Renderer.CastShadows = false;
		Renderer.FogStrength = 0;
		if ( Texture?.Frames.Count > 0 )
			_material = Material.Load( "materials/default/default_line.vmat" ).CreateCopy();
		Refresh();
	}

	protected override void OnStart()
	{
		if ( !_initialized ) Initialize();
	}

	protected override void OnEnabled()
	{
		if ( !_initialized || !Renderer.IsValid() ) return;
		var beam = GameObject.Parent?.GetComponent<BeamEffect>( true );
		Renderer.Enabled = !beam.IsValid() || (beam.Enabled && beam.IsOn);
	}

	protected override void OnUpdate()
	{
		if ( Expires && _age >= Lifetime )
		{
			GameObject.Destroy();
			return;
		}
		Refresh();
	}

	public void Refresh()
	{
		if ( !Renderer.IsValid() ) return;
		if ( StartEntity.IsValid() && !StartEntity.GameObject.IsDestroyed ) StartPosition = StartEntity.WorldPosition;
		if ( EndEntity.IsValid() && !EndEntity.GameObject.IsDestroyed ) EndPosition = EndEntity.WorldPosition;
		if ( !Renderer.Enabled || Application.IsDedicatedServer ) return;
		Renderer.VectorPoints.Clear();
		if ( Ring )
			AddRingPoints();
		else
		{
			Renderer.VectorPoints.Add( StartPosition );
			if ( Noise > 0 && Scene.Camera.IsValid() ) AddNoisePoints();
			Renderer.VectorPoints.Add( EndPosition );
		}
		Renderer.Width = Width;
		Renderer.Color = new Gradient(
			new Gradient.ColorFrame( 0, Color.WithAlpha( ShadeIn ? 0 : Color.a ) ),
			new Gradient.ColorFrame( 1, Color.WithAlpha( !ShadeIn && ShadeOut ? 0 : Color.a ) ) );
		var texturing = TrailTextureConfig.Default;
		texturing.Material = _material;
		texturing.UnitsPerTexture = 100;
		texturing.Scroll = ScrollRate;
		Renderer.Texturing = texturing;
		if ( Texture?.Frames.Count > 0 && _material is not null )
		{
			var count = Texture.Groups.Count > 0 ? Texture.Groups.Count : Texture.Frames.Count;
			var frame = (int)(FrameStart + _age * FrameRate) % count;
			if ( frame < 0 ) frame += count;
			if ( Texture.Groups.Count > 0 )
			{
				var group = Texture.Groups[frame];
				frame = group.FirstFrame;
				if ( group.Intervals.Length > 0 )
				{
					var time = Time.Now % group.Intervals[^1];
					for ( var i = 0; i < group.FrameCount - 1 && group.Intervals[i] <= time; i++ ) frame++;
				}
			}
			if ( frame != _frame )
			{
				_material.Set( "g_tColor", Texture.Frames[frame].Sprite.Animations[0].Frames[0].Texture );
				_frame = frame;
			}
		}
	}

	private void AddRingPoints()
	{
		var center = (StartPosition + EndPosition) * 0.5f;
		var x = EndPosition - center;
		var radius = x.Length;
		if ( radius < 0.001f ) return;
		var perpendicular = Vector3.Cross( x, Vector3.Up );
		if ( perpendicular.LengthSquared < 0.0001f ) perpendicular = Vector3.Cross( x, Vector3.Forward );
		var y = perpendicular.Normal * radius;
		int segments = Math.Clamp( (int)((radius * 2 * (Noise >= 0.5f ? 0.25f : 0.075f) + 3) * MathF.PI), 8, NoiseSteps * 8 );
		var camera = Scene.Camera;
		bool distort = Noise > 0 && camera.IsValid();
		var scale = Noise * MathF.Max( 0.5f, radius * MathF.Tau * 0.01f ) / 8;
		var view = distort ? camera.WorldRotation : Rotation.Identity;
		var up = view.Up * scale;
		var right = view.Right * scale;
		float phase = _age;
		if ( distort ) UpdateNoise( NoiseSteps * 8 );
		for ( int i = 0; i < segments; i++ )
		{
			float fraction = i / (float)segments;
			var (sin, cos) = MathF.SinCos( fraction * MathF.Tau );
			var point = center + x * sin + y * cos;
			if ( distort )
			{
				var offset = _noise[i * NoiseSteps * 8 / segments] * scale;
				point += offset * (camera.WorldRotation.Up + camera.WorldRotation.Right * MathF.Cos( fraction * MathF.PI * 24 + _age ));
			}
			Renderer.VectorPoints.Add( point );
		}
		Renderer.VectorPoints.Add( Renderer.VectorPoints[0] );
	}

	private void UpdateNoise( int steps )
	{
		if ( _noise?.Length == steps + 1 && _noiseTime == Time.NowDouble ) return;
		_noiseTime = Time.NowDouble;
		if ( _noise?.Length != steps + 1 ) _noise = new float[steps + 1];
		for ( int span = NoiseSteps; span > 1; span /= 2 )
		{
			for ( int start = 0; start < steps; start += span )
				_noise[start + span / 2] = (_noise[start] + _noise[start + span]) * 0.5f
					+ (Random.Shared.NextSingle() - 0.5f) * span * 0.25f;
		}
	}

	private void AddNoisePoints()
	{
		var delta = EndPosition - StartPosition;
		var length = delta.Length;
		if ( length < 0.01f ) return;
		int count = (int)(length * (Noise >= 0.5f ? 0.25f : 0.075f)) + 3;
		if ( Width > 0 ) count = Math.Min( count, (int)(length / (Width * 0.7071f)) + 1 );
		count = Math.Clamp( count, 2, NoiseSteps );
		if ( count == 2 ) return;

		UpdateNoise( NoiseSteps );

		var axis = Vector3.Cross( Scene.Camera.WorldRotation.Forward, delta ).Normal * (length * 0.02f * Noise);
		for ( int i = 1; i < count - 1; ++i )
		{
			float t = i / (float)(count - 1);
			Renderer.VectorPoints.Add( StartPosition + delta * t + axis * _noise[(int)(t * NoiseSteps)] );
		}
	}

	protected override void OnDisabled()
	{
		if ( Renderer.IsValid() ) Renderer.Enabled = false;
	}
}
