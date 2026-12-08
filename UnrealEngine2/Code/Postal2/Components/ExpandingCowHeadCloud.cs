using Sandbox;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class ExpandingCowHeadCloud : CowHeadCloud
{
	[Property] public float FullRadius { get; set; }
	[Property] public GameObject Particles { get; set; }
	[Sync( SyncFlags.FromHost )] TimeSince age { get; set; }
	GameObject visual;
	ParticleBoxEmitter[] layers;
	float initialWidth;
	float Growth => (FullRadius - Radius) * ((float)age / 10).Clamp( 0, 1 );
	protected override float DamageRadius => Radius + Growth;

	internal void StartCloud( GameObject attacker )
	{
		Attacker = attacker;
		age = 0;
	}

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer ) return;
		visual = Particles.Clone( WorldPosition );
		layers = visual.GetComponentsInChildren<ParticleBoxEmitter>().ToArray();
		initialWidth = layers[1].Size.x;
	}

	protected override void OnFixedUpdate()
	{
		// Stock ends the hurting state on its eleventh one-second timer tick.
		if ( age >= 21 )
		{
			if ( Networking.IsHost ) GameObject.Destroy();
			return;
		}
		base.OnFixedUpdate();
	}

	protected override void OnUpdate()
	{
		if ( layers is null ) return;
		var size = Vector3.One * (initialWidth + 2 * Growth);
		layers[0].Size = size * 0.5f;
		layers[1].Size = layers[2].Size = size;
	}

	protected override void OnDestroy()
	{
		if ( !visual.IsValid() || Scene.IsDestroyed ) return;
		foreach ( var layer in layers ) layer.Enabled = false;
		visual.AddComponent<TemporaryEffect>();
	}
}
