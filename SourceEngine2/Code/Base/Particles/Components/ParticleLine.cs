using Sandbox;
using System;
using System.Collections.Generic;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticleLine : Component, Component.ExecuteInEditor
{
	[Property] public LineRenderer Line { get; set; }
	[Property] public ParticleEffect Effect { get; set; }
	[Property] public Texture Sheet { get; set; }
	[Property] public Vector2 Detail { get; set; }
	[Property] public bool ReplaceAlpha { get; set; }
	[Property] public Curve? Opacity { get; set; }
	/// <summary>Opacity along the line, from its first to its last particle.</summary>
	[Property] public Curve? AlphaProfile { get; set; }
	[Property] public ParticleByIndex SizeByIndex { get; set; }
	[Property] public ParticleSkin Skin { get; set; }
	[Property] public float Scale { get; set; } = 1;

	TimeSince started;
	IDisposable update;
	Material ribbon;
	readonly List<Curve.Frame> radii = [];
	readonly List<float> times = [];
	readonly List<Particle> previous = [];
	readonly List<Vector3> previousPoints = [];
	Color? color;
	float? offset;

	protected override void OnEnabled()
	{
		started = 0;
		// Build the line after particle simulation and parent inheritance.
		update = Scene.AddHook( GameObjectSystem.Stage.FinishUpdate, 2, UpdateLine, nameof( ParticleLine ), "Update particle line" );
	}

	protected override void OnDisabled()
	{
		update?.Dispose();
		update = null;
		previous.Clear();
		previousPoints.Clear();
		if ( offset is { } authored && Line.IsValid() ) Line.Texturing = Line.Texturing with { Offset = authored };
		offset = null;
		if ( ribbon is null ) return;
		if ( Line.IsValid() ) Line.Texturing = Line.Texturing with { Material = null };
		ribbon.ReleaseCopy();
		ribbon = null;
		color = null;
	}

	void UpdateLine()
	{
		if ( !Line.IsValid() || !Effect.IsValid() ) return;
		var points = Line.VectorPoints ??= [];
		points.Clear();
		foreach ( var particle in Effect.Particles )
			points.Add( particle.Position );
		if ( points.Count < 2 ) return;
		var first = Effect.Particles[0];
		MeasureLine( points );
		CarryTexture( points );
		if ( Sheet.IsValid() )
		{
			if ( ribbon is null )
			{
				ribbon = Material.FromShader( "shaders/source2/particle_ribbon.shader" ).CreateCopy();
				ribbon.Set( "g_tColor", Sheet );
				ribbon.Set( "g_vDetail", Detail );
				Line.Texturing = Line.Texturing with { Material = ribbon };
			}
			var time = first.SequenceTime;
			ribbon.Set( "g_vSheet", Sheet.SequenceData );
			ribbon.Set( "g_vSequence", new Vector2( first.Sequence, time.x + time.y + time.z ) );
		}
		var tint = first.Color.WithAlphaMultiplied( (ReplaceAlpha ? 1 : first.Alpha) * (Opacity?.Evaluate( started ) ?? 1) );
		if ( Skin.IsValid() )
		{
			var profile = Skin.Width;
			profile.ValueRange *= Scale;
			Line.Width = profile;
			tint = Skin.Tint;
		}
		else if ( SizeByIndex.IsValid() )
		{
			// Map the particle-number spline onto the line, retaining its taper as the burst shrinks.
			var profile = SizeByIndex.Output;
			profile.TimeRange = SizeByIndex.Input / (points.Count - 1);
			var middle = Effect.Particles[points.Count / 2];
			profile.ValueRange *= 0.5f * (middle.StartScale > 0 ? Scale * middle.Size.x / middle.StartScale : Scale);
			Line.Width = profile;
		}
		else
		{
			UpdateWidth();
		}
		if ( ribbon is null && !Skin.IsValid() && Varies() )
		{
			color = null;
			Line.Color = ParticleColors( ReplaceAlpha, Opacity?.Evaluate( started ) ?? 1 );
		}
		else if ( color != tint )
		{
			color = tint;
			if ( ribbon is null ) Line.Color = AlphaProfile is { } profile ? Fade( tint, profile ) : tint;
			else ribbon.Set( "g_vTint", new Vector4( tint.r, tint.g, tint.b, tint.a ) );
		}
	}

	public static Gradient Fade( Color tint, Curve profile )
	{
		const int steps = 16;
		Gradient gradient = tint.WithAlpha( 1 );
		for ( int i = 0; i <= steps; i++ )
		{
			var t = (float)i / steps;
			gradient.AddAlpha( t, Math.Clamp( profile.Evaluate( t ), 0, 1 ) * tint.a );
		}
		return gradient;
	}

	// LineRenderer samples splines by distance and straight segments by point index.
	void MeasureLine( List<Vector3> points )
	{
		times.Clear();
		float length = 0;
		for ( int i = 0; i < points.Count; i++ )
		{
			if ( i > 0 ) length += Line.SplineInterpolation > 1 ? points[i].Distance( points[i - 1] ) : 1;
			times.Add( length );
		}
		for ( int i = 0; length > 0 && i < times.Count; i++ ) times[i] /= length;
	}

	// The texture stays on the particles when the oldest one dies, instead of jumping to the next.
	void CarryTexture( List<Vector3> points )
	{
		var texturing = Line.Texturing;
		if ( texturing.WorldSpace && texturing.UnitsPerTexture > 0 && previous.Count > 0 && previous[0] != Effect.Particles[0] )
		{
			int index = previous.IndexOf( Effect.Particles[0] );
			float length = 0;
			for ( int i = 1; i <= index; i++ ) length += previousPoints[i].Distance( previousPoints[i - 1] );
			offset ??= texturing.Offset;
			Line.Texturing = texturing with { Offset = (texturing.Offset + length / texturing.UnitsPerTexture) % 1 };
		}
		previous.Clear();
		previous.AddRange( Effect.Particles );
		previousPoints.Clear();
		previousPoints.AddRange( points );
	}

	bool Varies()
	{
		var first = Effect.Particles[0];
		foreach ( var particle in Effect.Particles )
			if ( particle.Color != first.Color || particle.Alpha != first.Alpha ) return true;
		return false;
	}

	Gradient ParticleColors( bool replaceAlpha, float opacity )
	{
		var colors = new Gradient.ColorFrame[times.Count];
		var alphas = new Gradient.AlphaFrame[times.Count];
		for ( int i = 0; i < times.Count; i++ )
		{
			var particle = Effect.Particles[i];
			var alpha = (replaceAlpha ? 1 : particle.Alpha) * opacity * (AlphaProfile?.Evaluate( times[i] ) ?? 1);
			colors[i] = new( times[i], particle.Color.WithAlpha( 1 ) );
			alphas[i] = new( times[i], Math.Clamp( particle.Color.a * alpha, 0, 1 ) );
		}
		return new Gradient( colors ) { Alphas = [.. alphas] };
	}

	void UpdateWidth()
	{
		radii.Clear();
		for ( int i = 0; i < times.Count; i++ )
		{
			if ( i > 0 && times[i] <= times[i - 1] ) continue;
			// Particle size is a diameter. The line extends by its width on each side.
			radii.Add( new Curve.Frame( times[i], Effect.Particles[i].Size.x * Scale * 0.5f ) { Mode = Curve.HandleMode.Linear } );
		}
		if ( radii.Count > 1 ) Line.Width = new Curve( radii );
	}
}
