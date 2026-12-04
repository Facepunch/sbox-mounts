using Sandbox;
using Sandbox.Animation;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class MountedPawn : BaseNpc
{
	[Property] public bool Stationary { get; set; }
	[Property] public string DeathGraph { get; set; }

	protected override GameObject CreateRagdoll()
	{
		if ( DeathGraph is null || !Renderer.IsValid() || Graph.Load( DeathGraph ) is not { } graph ) return null;
		var body = Renderer.GameObject.Clone( Renderer.WorldTransform, startEnabled: false, name: $"{DisplayName} corpse" );
		body.Tags.Add( "removable", "corpse" );
		body.GetComponent<SkinnedModelRenderer>( true ).Animation.Graph = graph;
		body.Enabled = true;
		body.NetworkSpawn( true, null );
		return body;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Stationary && Renderer.IsValid() && Animation.IsValid() )
			Renderer.Animation.Parameters.TrySet( "move_groundspeed", Animation.MoveVelocity.WithZ( 0 ).Length );
	}

	protected override BaseSchedule SelectSchedule() => Stationary ? GetSchedule<IdleSchedule>() : GetSchedule<WanderSchedule>();
}
