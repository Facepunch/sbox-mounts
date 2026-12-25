using Sandbox;
using System;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticleLine : Component, Component.ExecuteInEditor
{
	[Property] public LineRenderer Line { get; set; }
	[Property] public ParticleEffect Effect { get; set; }
	[Property] public Texture Sheet { get; set; }
	[Property] public Curve? Opacity { get; set; }
	[Property] public ParticleByIndex SizeByIndex { get; set; }
	[Property] public ParticleSkin Skin { get; set; }
	[Property] public float Scale { get; set; } = 1;

	TimeSince started;
	IDisposable update;
	Material ribbon;
	float? width;
	Color? color;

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
		if ( ribbon is null ) return;
		if ( Line.IsValid() ) Line.Texturing = Line.Texturing with { Material = null };
		ribbon.ReleaseCopy();
		ribbon = null;
	}

	void UpdateLine()
	{
		if ( !Line.IsValid() || !Effect.IsValid() ) return;
		var points = Line.VectorPoints ??= [];
		points.Clear();
		foreach ( var particle in Effect.Particles )
			points.Add( particle.Position );
		if ( points.Count == 0 ) return;
		var first = Effect.Particles[0];
		if ( Sheet.IsValid() )
		{
			if ( ribbon is null )
			{
				ribbon = Material.FromShader( "shaders/source2/particle_ribbon.shader" ).CreateCopy();
				ribbon.Set( "g_tColor", Sheet );
				Line.Texturing = Line.Texturing with { Material = ribbon };
			}
			var time = first.SequenceTime;
			ribbon.Set( "g_vSheet", Sheet.SequenceData );
			ribbon.Set( "g_vSequence", new Vector2( first.Sequence, time.x + time.y + time.z ) );
		}
		var tint = first.Color.WithAlpha( first.Alpha * (Opacity?.Evaluate( started ) ?? 1) );
		if ( Skin.IsValid() )
		{
			var profile = Skin.Width;
			profile.ValueRange *= Scale;
			Line.Width = profile;
			tint = Skin.Tint;
		}
		else if ( SizeByIndex.IsValid() && points.Count > 1 )
		{
			// Map the particle-number spline onto the line, retaining its taper as the burst shrinks.
			var profile = SizeByIndex.Output;
			profile.TimeRange = SizeByIndex.Input / (points.Count - 1);
			var middle = Effect.Particles[points.Count / 2];
			profile.ValueRange *= middle.StartScale > 0 ? Scale * middle.Size.x / middle.StartScale : Scale;
			Line.Width = profile;
		}
		else if ( width != first.Size.x )
		{
			width = first.Size.x;
			Line.Width = first.Size.x * Scale;
		}
		if ( color != tint )
		{
			color = tint;
			Line.Color = tint;
		}
	}
}
