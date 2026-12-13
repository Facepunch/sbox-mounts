using Sandbox;
using Sandbox.Animation;
using System.Collections.Generic;

namespace UnrealEngine2.Base;

public sealed class AnimationSounds : Component, Component.IAnimationEvent
{
	public record struct Cue( SoundFile Sample, float MinPitch, float MaxPitch );
	[Property] public Dictionary<string, Cue> NotifySounds { get; set; }

	/// <summary>How far past a notify's UE2 <c>Radius</c> its sound is still heard (see <see cref="AnimationSound.Radius"/>).</summary>
	const float RadiusScale = 8;
	/// <summary>The shortest distance (inches) a notify sound carries.</summary>
	const float MinimumDistance = 512;
	/// <summary>
	/// How far a loud notify carries (inches): one whose UE2 volume is above 1 (Killing Floor's Siren scream stores 255).
	/// Its main attack would otherwise fall off like a footstep; this matches how far KF's Zed voices carry.
	/// </summary>
	const float LoudDistance = 2048;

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
		var path = sound.Samples is { Length: > 0 } group ? group[Game.Random.Int( 0, group.Length - 1 )] : sound.Sample;
		var sample = SoundFile.Load( path );
		if ( sample is null ) return;
		// UE2 volumes run 0-1, but some notifies store 255 (Killing Floor's Siren scream).
		var handle = Sound.PlayFile( sample, System.Math.Clamp( sound.Volume, 0, 1 ) );
		if ( !handle.IsValid() ) return;
		handle.Position = sound.Renderer.WorldPosition;
		// UE2's Radius is where a sound starts to fade (OpenAL's reference distance), not where it falls silent, so
		// it carries well past it: a 150-unit scream is heard across a room.
		if ( sound.Radius > 0 ) handle.Distance = System.MathF.Max( sound.Radius * RadiusScale, MinimumDistance );
		// A longer falloff only: holding it at full volume out to its radius as well was far too loud.
		if ( sound.Volume > 1 ) handle.Distance = System.MathF.Max( handle.Distance, LoudDistance );
	}
}
