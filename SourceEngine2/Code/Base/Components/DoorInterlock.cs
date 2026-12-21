using Sandbox;
using Sandbox.Mapping;

namespace SourceEngine2.Base;

[Hide]
sealed class DoorInterlock : Component
{
	[Property] public Door Source { get; set; }
	[Property] public Door Other { get; set; }
	[Property] public bool WaitForOpen { get; set; }

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !Source.IsValid() || !Other.IsValid() ) return;
		if ( WaitForOpen && Source.State is Door.DoorState.Opening or Door.DoorState.Closing ) return;
		var locked = Source.State != Door.DoorState.Closed;
		if ( Other.IsLocked != locked ) Other.IsLocked = locked;
	}
}
