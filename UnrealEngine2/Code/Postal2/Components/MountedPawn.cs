using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class MountedPawn : BaseNpc
{
	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Renderer.IsValid() && Animation.IsValid() )
			Renderer.Animation.Parameters.TrySet( "move_groundspeed", Animation.MoveVelocity.WithZ( 0 ).Length );
	}

	protected override BaseSchedule SelectSchedule() => GetSchedule<WanderSchedule>();
}
