using Sandbox.Animation;

namespace Quake;

public sealed class OldOne : Component, Component.IDamageable
{
	private FrameInterpolation pose;

	public enum Stage { Idle, Dying, Teleport, Thrash, Finished }
	[Sync( SyncFlags.FromHost )] private Stage Phase { get; set; }
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public Graph Thrash { get; set; }
	[Property] public string TeleportSound { get; set; }
	[Property] public string DeathSound { get; set; }
	[Property] public string PopSound { get; set; }
	[Property] public LevelTransition Level { get; set; }
	[Property] public GameObject Viewpoint { get; set; }
	[Property] public GameObject Orb { get; set; }
	[Property] public string[] Gibs { get; set; }
	[Property] public SkinnedModelRenderer Ranger { get; set; }
	[Sync( SyncFlags.FromHost )] private TimeSince DeathTime { get; set; }
	private const float BurstTime = 7.9f;
	public float MaxHealth => 40000;
	float IDamageable.Health { get => Phase == Stage.Idle ? MaxHealth : 0; set { } }

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || Phase != Stage.Idle || DamageRules.FromAttacker( hit.Damage, hit.Attacker ) < MaxHealth ) return;
		Phase = Stage.Dying;
		if ( Level.IsValid() ) Level.BeginCutscene( Viewpoint );
		if ( Orb.IsValid() ) Orb.Destroy();
		DeathTime = 0;
		if ( GetComponent<Collider>() is { } hull ) hull.Enabled = false;
	}

	protected override void OnUpdate()
	{
		if ( Phase == Stage.Idle ) return;
		if ( Networking.IsHost )
		{
			if ( Phase == Stage.Dying && DeathTime >= 1 ) Advance( Stage.Teleport, TeleportSound );
			if ( Phase == Stage.Teleport && DeathTime >= 3 ) Advance( Stage.Thrash, DeathSound );
			if ( Phase == Stage.Thrash && DeathTime >= BurstTime )
			{
				Advance( Stage.Finished, PopSound );
				Burst();
				if ( Level.IsValid() ) Level.FinishEpisode();
			}
		}
		if ( !Renderer.IsValid() ) return;
		if ( Phase == Stage.Thrash )
		{
			if ( Renderer.Animation.Graph != Thrash ) Renderer.Animation.Graph = Thrash;
			pose.Show( Renderer, ThrashFrame( (int)((DeathTime - 3) * 10) ) );
		}
		if ( Phase != Stage.Finished ) return;
		Renderer.Enabled = false;
		if ( Ranger.IsValid() && !Ranger.Enabled )
		{
			Ranger.Enabled = true;
			Ranger.Animation.Parameters.TrySet( "frame", 1f );
		}
	}

	internal static int ThrashFrame( int tick )
	{
		tick = System.Math.Clamp( tick, 0, 49 );
		int pose = tick < 45 ? tick % 15 : tick - 30;
		return pose < 12 ? pose : pose + 1;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void Burst()
	{
		if ( Application.IsHeadless || Gibs is not { Length: 3 } ) return;
		var models = Gibs.Select( path => path is null ? null : Model.Load( path ) ).ToArray();
		for ( int z = 16; z <= 144; z += 96 )
		for ( int x = -64; x <= 64; x += 32 )
		for ( int y = -64; y <= 64; y += 32 )
		{
			float roll = Game.Random.Float();
			if ( models[roll < 0.3f ? 0 : roll < 0.6f ? 1 : 2] is not { IsError: false } model ) continue;
			var position = WorldPosition + new Vector3( x, y, z + 24 );
			var gib = Gib.Throw( model, new Transform( position ), -999, NetworkMode.Never );
			gib.AddComponent<TemporaryEffect>().DestroyAfterSeconds = Game.Random.Float( 10, 20 );
		}
	}

	private void Advance( Stage next, string sound )
	{
		Phase = next;
		if ( sound is not null ) MapAudio.Play( sound, WorldPosition + Vector3.Up * 24 );
	}
}
