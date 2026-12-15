using System.Collections.Generic;
using System.Linq;
using Sandbox;
using System;

namespace SourceEngine2.CounterStrike2;

public sealed class Source2Inferno : Component
{
	private const float SpreadSpeed = 110;

	[Property] public SoundEvent Loop { get; set; }
	[Property] public SoundEvent FadeOut { get; set; }
	[Property] public float Duration { get; set; } = 7;

	private readonly List<(GameObject Flame, float At)> waiting = [];
	private SoundHandle burning;
	private PointLight light;
	private Color glow;
	private TimeSince started;
	private bool fading;

	protected override void OnStart()
	{
		started = 0;
		var center = WorldPosition + Vector3.Up * 24;
		foreach ( var flame in GameObject.Children.Where( x => x.Name == "Flame" ).ToArray() )
		{
			var target = flame.WorldPosition.WithZ( center.z );
			var wall = Trace( center, target );
			if ( wall.Hit )
				target = wall.EndPosition + wall.Normal * 8;

			var ground = Trace( target, target + Vector3.Down * 96 );
			flame.Enabled = false;
			if ( !ground.Hit )
				continue;

			flame.WorldPosition = ground.EndPosition;
			waiting.Add( (flame, flame.WorldPosition.Distance( WorldPosition ) / SpreadSpeed) );
		}

		light = GetComponent<PointLight>();
		if ( light.IsValid() )
			glow = light.LightColor;
		if ( Loop is not null )
			burning = Sound.Play( Loop, WorldPosition );
	}

	protected override void OnUpdate()
	{
		for ( var i = waiting.Count - 1; i >= 0; i-- )
		{
			if ( started < waiting[i].At )
				continue;

			waiting[i].Flame.Enabled = true;
			waiting.RemoveAt( i );
		}

		if ( light.IsValid() )
		{
			var flicker = 0.85f + 0.15f * MathF.Sin( Time.Now * 17 ) * MathF.Sin( Time.Now * 7.3f );
			light.LightColor = glow * (flicker * (Duration + 1 - started).Clamp( 0, 1 ));
		}

		if ( fading || started < Duration )
			return;

		fading = true;
		burning?.Stop( 1 );
		if ( FadeOut is not null )
			Sound.Play( FadeOut, WorldPosition );
	}

	protected override void OnDestroy() => burning?.Stop();

	private SceneTraceResult Trace( Vector3 from, Vector3 to )
		=> Scene.Trace.Ray( from, to ).WithoutTags( "player", "debris" ).Run();
}
