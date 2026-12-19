using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
namespace SourceEngine2.CounterStrike2;

public sealed class Source2Bounce : Component, Component.ICollisionListener
{
	[Property] public SoundEvent Sound { get; set; }
	[Property] public List<string> Files { get; set; } = [];
	[Property] public float Volume { get; set; } = 0.2f;

	private TimeSince bounced = 1;

	protected override void OnStart()
	{
		if ( GetComponent<Rigidbody>()?.PhysicsBody is { } body )
			body.EnableCollisionSounds = false;
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( bounced < 0.15f || collision.Contact.Speed.Length < 40 )
			return;

		bounced = 0;
		if ( Sound is not null )
			Sandbox.Sound.Play( Sound, WorldPosition );
		else if ( Files.Count > 0 )
			Sandbox.Sound.PlayFile( SoundFile.Load( Files[System.Random.Shared.Next( Files.Count )] ), Volume ).Position = WorldPosition;
	}
}
