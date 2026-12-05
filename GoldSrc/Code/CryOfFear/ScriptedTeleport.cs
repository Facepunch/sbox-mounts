using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

/// <summary>cof_teleport moves the activating player or the named entity to the target marker.</summary>
[Hide]
public sealed class ScriptedTeleport : MapEntity
{
	[Property] public string SubjectName { get; set; }

	public override void Trigger( GameObject activator = null )
	{
		if ( !CanTrigger || !Networking.IsHost || !activator.IsValid() || !Map.IsValid() ) return;

		var destination = Map.Find( Target );
		if ( !destination.IsValid() ) return;

		if ( string.IsNullOrEmpty( SubjectName ) )
		{
			var player = activator.GetComponentInParent<PlayerController>();
			if ( player.IsValid() ) MovementTrigger.TeleportFromHost( player, destination.WorldTransform );
		}
		else if ( Map.Find( SubjectName ) is { } subject )
		{
			MovementTrigger.Teleport( subject.GameObject, destination.WorldTransform );
		}
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );
}
