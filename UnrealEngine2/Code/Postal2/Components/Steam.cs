using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class Steam : Component
{
	[Property] public GameObject Mist { get; set; }
	[Property] public SoundPointComponent Sound { get; set; }
	[Property] public float PlayTime { get; set; }
	[Property] public float FinishTime { get; set; }
	[Sync( SyncFlags.FromHost )] internal bool Finishing { get; private set; }
	TimeUntil remaining;
	ParticleEmitter emitter;

	internal void Refresh( Vector3 point )
	{
		WorldPosition = point;
		remaining = PlayTime;
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsHost && remaining <= 0 )
		{
			if ( Finishing ) { GameObject.Destroy(); return; }
			Finishing = true;
			remaining = FinishTime;
		}
		if ( Application.IsDedicatedServer ) return;
		if ( !emitter.IsValid() && !Finishing )
			emitter = Mist.Clone( global::Transform.Zero, GameObject ).GetComponentInChildren<ParticleEmitter>();
		if ( emitter.IsValid() ) emitter.Enabled = !Finishing;
		if ( Sound.IsValid() ) Sound.Enabled = !Finishing;
	}
}
