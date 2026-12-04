using Sandbox.Npcs.Layers;
using NativeDoor = Sandbox.Mapping.Door;

namespace Diesel;

/// <summary>
/// Requests opening of native doors encountered along the NPC's route.
/// The door enforces its own lock; navigation pauses while it remains closed.
/// </summary>
[Hide]
public sealed class PaydayDoorNavigation : NavigationLayer
{
	[Property] public bool OpensDoors { get; set; } = true;
	TimeUntil nextDoorCheck;
	TimeUntil nextOpenRequest;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || !OpensDoors || !Npc.IsValid() || !Npc.Active || Npc.Health <= 0
			|| !Agent.IsValid() || !Agent.IsNavigating || IsTraversingLink || Npc.IsAirborne || nextDoorCheck > 0 ) return;
		var velocity = Agent.WishVelocity.WithZ( 0 );
		if ( velocity.IsNearlyZero() ) return;
		nextDoorCheck = .2f;
		var center = WorldPosition + Vector3.Up * (Agent.Height * .5f);
		var hit = Scene.Trace.Ray( center, center + velocity.Normal * (Agent.Radius + 32) )
			.Radius( Math.Max( 1, Agent.Radius * .5f ) )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		for ( var target = hit.GameObject; target.IsValid(); target = target.Parent )
		{
			if ( target.GetComponent<NativeDoor>() is { } native )
			{
				if ( native.State != NativeDoor.DoorState.Open )
				{
					if ( native.IsUsable && nextOpenRequest <= 0 )
					{
						native.Open( Npc.GameObject );
						nextOpenRequest = 1;
					}
					HoldMovement( .15f );
				}
				return;
			}
		}
	}
}
