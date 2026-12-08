using Sandbox;
using Sandbox.Animation;
using System.Collections.Generic;

namespace UnrealEngine2.Base;

public sealed class AnimationSounds : Component, Component.IAnimationEvent
{
	public record struct Cue( SoundFile Sample, float MinPitch, float MaxPitch );
	[Property] public Dictionary<string, Cue> NotifySounds { get; set; }

	void Component.IAnimationEvent.OnAnimationEvent( AnimationEvent data )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( data is AnimationNotify notify && NotifySounds is not null && NotifySounds.TryGetValue( notify.Name, out var cue ) )
		{
			var playback = Sound.PlayFile( cue.Sample, pitch: cue.MinPitch == cue.MaxPitch ? cue.MinPitch : Game.Random.Float( cue.MinPitch, cue.MaxPitch ) );
			if ( playback.IsValid() ) playback.Position = notify.Renderer.WorldPosition;
			return;
		}
		if ( data is not AnimationSound sound ) return;
		var sample = SoundFile.Load( sound.Sample );
		if ( sample is null ) return;
		var handle = Sound.PlayFile( sample, sound.Volume );
		if ( !handle.IsValid() ) return;
		handle.Position = sound.Renderer.WorldPosition;
		if ( sound.Radius > 0 ) handle.Distance = sound.Radius;
	}
}
