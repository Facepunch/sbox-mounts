using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class ProjectileFlightSound : Component
{
	[Property] public string SamplePath { get; set; }
	[Property] public float Interval { get; set; }
	[Property] public float Pitch { get; set; } = 1;
	SoundFile sample;
	TimeUntil next;

	protected override void OnStart()
	{
		if ( !Application.IsDedicatedServer ) sample = SoundFile.Load( SamplePath );
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || next > 0 || sample is null ) return;
		next = Interval;
		var sound = Sound.PlayFile( sample, 1, Pitch );
		if ( !sound.IsValid() ) return;
		sound.Position = WorldPosition;
		sound.Parent = GameObject;
		sound.LocalTransform = global::Transform.Zero;
		sound.FollowParent = true;
	}
}
