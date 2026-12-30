using Sandbox;

namespace ShadowsOfTheEmpire;

// rbgn 3 owns the finale's effect stream. Its mesh and collision belong
// to each local level. No mounted resource or mission reference crosses peers.
public sealed partial class HothGenerator : Component
{
	[Sync( SyncFlags.FromHost )] internal bool Exiting { get; private set; }
	NpcFx.Sequence debris;
	Vector3 point;
	NpcClock clock;
	int age, restart;

	internal static HothGenerator Spawn( HothMission mission )
	{
		var pose = mission.Level.Battery.Positions[3].Pose;
		var obj = new GameObject( false, "rbgn 3" ) { NetworkMode = NetworkMode.Object,
			WorldTransform = mission.WorldTransform.ToWorld( pose ) };
		var generator = obj.AddComponent<HothGenerator>();
		generator.owner = mission;
		generator.MapId = mission.GetComponentInParent<MapInstance>()?.Id ?? default;
		if ( Networking.IsActive ) generator.SaveBattle( mission.Battle, 0 );
		obj.Enabled = true;
		if ( Networking.IsActive && !obj.NetworkSpawn( HothMission.SpawnOptions ) ) { obj.Destroy(); return null; }
		return generator;
	}

	internal void Exit()
	{
		if ( !Networking.IsHost || Exiting ) return;
		Exiting = true;
		Restart();
	}

	// 408DF0 enters state 4 on exit and again after each burst.
	void Restart()
	{
		age = 0;
		restart = (int)(40 + Game.Random.Float()*40);
		debris = new NpcFx.Sequence( true );
		point = WorldTransform.PointToWorld( new Vector3( Game.Random.Float( -80, -10 ),
			Game.Random.Float( -80, -10 ), Game.Random.Float( 0, 100 ) ) * PcMeshes.Scale );
	}

	// 408F20–40916E. Keep the one-shots out of the durable state.
	internal void Advance( float dt )
	{
		if ( !Networking.IsHost || !Exiting ) return;
		for ( int n = clock.Steps( dt ); n > 0; n-- )
		{
			if ( Game.Random.Int( 0, 3 ) == 0 )
			{
				var at = WorldTransform.PointToWorld( new Vector3( Game.Random.Float( -75, 75 ),
					Game.Random.Float( -75, 75 ), Game.Random.Float( 0, 100 ) ) * PcMeshes.Scale );
				NpcFx.Emit( this, at, Game.Random.Float( 10, 30 ), 0, hoth: true );
				NpcFx.Emit( this, at + NpcFx.Scatter( 7.5f, 5 ), Game.Random.Float( 10, 30 ), .5f,
					hoth: true, tint: NpcFx.Gray( 10, 150 ) );
				NpcFx.SoundAt( this, 29, at, Game.Random.Float( .0625f, .1875f ), 32000 );
			}
			if ( debris?.Advance( this, point ) == false ) debris = null;
			if ( ++age > restart ) Restart();
		}
	}

	protected override void OnDestroy()
	{
		debris = null;
		owner = null;
	}
}
