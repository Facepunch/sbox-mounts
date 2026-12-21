using Sandbox;
using Sandbox.Animation;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class RaptorFootsteps : Component, Component.IAnimationEvent
{
	[Property] public string[] Walk { get; set; }
	[Property] public string[] Run { get; set; }

	[Property] public string[] Roar { get; set; }

	void Component.IAnimationEvent.OnAnimationEvent( AnimationEvent data )
	{
		if ( Application.IsDedicatedServer || data is not Base.AnimationNotify notify ) return;
		var samples = notify.Name switch { "Notify_RaptorStep" => Walk, "Notify_RaptorStomp" => Run, "Notify_RaptorRoar" => Roar, _ => null };
		if ( samples is not { Length: > 0 } || SoundFile.Load( Game.Random.FromArray( samples ) ) is not { } sound ) return;
		var handle = Sound.PlayFile( sound );
		if ( handle.IsValid() ) handle.Position = WorldPosition;
	}
}
