namespace Quake.Mods.Rogue;

[Hide]
public sealed class Finale : Component
{
	[Property] public Vector3 First { get; set; }
	[Property] public Vector3 Second { get; set; }
	[Property] public Model Ranger { get; set; }
	[Property] public Model Missile { get; set; }
	[Property] public string LaunchSound { get; set; }
	[Property] public Color32[] TeleportColors { get; set; }
	[Property] public Doo OpenPod { get; set; }

	private enum Stage { Idle, Approach, Fire, Retreat, Teleport, Done }
	private Stage stage;
	[Sync( SyncFlags.FromHost )] private SkinnedModelRenderer Actor { get; set; }
	private TimeMachine machine;
	private TimeUntil nextStep;
	[Sync( SyncFlags.FromHost ), Change( nameof( ApplyPose ) )] private int Frame { get; set; }
	private int fireFrame;
	private float fallSpeed;
	internal bool Running => stage != Stage.Idle;

	internal bool Begin( TimeMachine device )
	{
		if ( Running || !device.Transition.IsValid() || Ranger is not { IsError: false } ) return false;
		var players = Scene.GetAll<PlayerController>().Where( p => p.Active ).Take( 2 ).ToArray();
		if ( players.Length != 1 || !device.Transition.BeginCutscene( GameObject ) ) return false;
		machine = device;
		var origin = players[0].WorldPosition + Vector3.Up * 24;
		if ( GetComponentInParent<MapInstance>()?.GetComponentInChildren<LiquidMap>()?.Sample( origin ) == LiquidMap.Liquid.Lava ) origin = First;
		var go = new GameObject( true, "Ranger" ) { WorldPosition = origin, WorldRotation = players[0].WorldRotation };
		var renderer = go.AddComponent<SkinnedModelRenderer>();
		renderer.Model = Ranger;
		renderer.UseAnimGraph = false;
		if ( Networking.IsActive ) go.NetworkSpawn();
		Actor = renderer;
		stage = Stage.Approach;
		nextStep = 0.1f;
		return true;
	}

	protected override void OnFixedUpdate()
	{
		var actor = Actor;
		if ( !Networking.IsHost || !actor.IsValid() || nextStep > 0 ) return;
		nextStep = 0.1f;
		switch ( stage )
		{
			case Stage.Approach or Stage.Retreat:
				var goal = stage == Stage.Approach ? First : Second;
				if ( !CutsceneMovement.WalkTo( actor, goal, 15, ref fallSpeed ) )
				{
					Frame = Frame is >= 6 and < 11 ? Frame + 1 : 6;
					break;
				}
				if ( stage == Stage.Retreat )
				{
					Frame = 12;
					stage = Stage.Teleport;
					nextStep = 2;
					break;
				}
				Fire();
				stage = Stage.Fire;
				break;
			case Stage.Fire:
				if ( ++fireFrame >= 21 )
				{
					RunDoo( OpenPod, c => c.SetArgument( "user", actor.GameObject ) );
					stage = Stage.Retreat;
					break;
				}
				Frame = fireFrame <= 5 ? 107 + fireFrame : 12 + (fireFrame - 6) % 5;
				if ( fireFrame == 4 && machine.IsValid() ) machine.Crash( actor.GameObject );
				nextStep = 0.15f;
				break;
			case Stage.Teleport:
				if ( TeleportColors is { Length: > 0 } ) Teleport( actor.WorldPosition );
				actor.GameObject.Destroy();
				stage = Stage.Done;
				return;
		}
		WorldRotation = Rotation.LookAt( actor.WorldPosition - WorldPosition );
	}

	private void Fire()
	{
		var actor = Actor;
		Frame = 107;
		if ( !machine.IsValid() ) return;
		var start = actor.WorldPosition + Vector3.Up * 16;
		var rotation = Rotation.LookAt( machine.WorldPosition + Vector3.Down * 32 - start );
		actor.WorldRotation = Rotation.FromYaw( rotation.Yaw() );
		if ( LaunchSound is not null ) MapAudio.Play( LaunchSound, start );
		machine.Transition.FinishEpisode();
		if ( Missile is not { IsError: false } ) return;
		var go = new GameObject( false, "Rocket" ) { WorldPosition = start, WorldRotation = rotation };
		go.Tags.Add( "projectile" );
		go.AddComponent<TrailModelRenderer>().Model = Missile;
		var rocket = go.AddComponent<LauncherProjectile>();
		rocket.Attacker = actor.GameObject;
		rocket.ExplosionSprite = machine.BlastSprite;
		rocket.ExplosionSound = machine.BlastSound;
		rocket.BlastDamage = 120;
		go.Enabled = true;
		if ( Networking.IsActive ) go.NetworkSpawn();
	}

	internal bool FiredByRanger( GameObject attacker ) => stage == Stage.Fire && Actor.IsValid() && Actor.GameObject == attacker;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void Teleport( Vector3 position )
	{
		if ( !Application.IsHeadless ) Splash.Teleport( position, TeleportColors );
	}

	private void ApplyPose( int previous, int next )
	{
		if ( !Actor.IsValid() ) return;
		if ( previous > 0 ) Actor.Morphs.Set( AliasModel.Channel( previous ), 0, 0 );
		Actor.Morphs.Set( AliasModel.Channel( next ), 1, 0 );
	}

	protected override void OnDestroy()
	{
		if ( Networking.IsHost && Actor.IsValid() ) Actor.GameObject.Destroy();
	}
}
