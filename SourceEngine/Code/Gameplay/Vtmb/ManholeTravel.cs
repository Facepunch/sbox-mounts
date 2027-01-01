namespace Source1.Vtmb;

[Hide]
public sealed class ManholeTravel : Component, Component.IPressable
{
	[Property] public Transform Destination { get; set; }
	[Property] public BoxCollider UseCollider { get; set; }

	bool IPressable.CanPress( IPressable.Event e ) => e.Source is PlayerController;

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => new( "Use manhole", "touch_app", null );

	bool IPressable.Press( IPressable.Event e )
	{
		if ( e.Source is not PlayerController player ) return false;
		Travel( player );
		return true;
	}

	[Rpc.Host]
	void Travel( PlayerController player )
	{
		if ( !Active || !player.IsValid() || player.Scene != Scene || !UseCollider.IsValid() ) return;
		if ( Rpc.Caller != Connection.Local && player.Network.Owner != Rpc.Caller ) return;
		var eye = player.EyePosition;
		var reach = player.ReachLength + 4f;
		if ( eye.DistanceSquared( UseCollider.FindClosestPoint( eye ) ) > reach * reach ) return;

		var destination = GameObject.Parent.WorldTransform.ToWorld( Destination );
		TeleportTrigger.MoveActor( player.GameObject, destination.Position, destination.Rotation, turn: true, stop: true );
	}
}
