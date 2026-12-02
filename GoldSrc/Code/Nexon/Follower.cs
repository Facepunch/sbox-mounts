namespace GoldSrc.Nexon;

[Title( "Counter-Strike Nexon Follower" )]
public class Follower : Actor, Component.IPressable
{
	[Sync( SyncFlags.FromHost )] protected GameObject Leader { get; set; }

	internal virtual float FollowDistance => 80;
	internal virtual void OnFollowStarted() { }

	internal override void IdleMovement() => Movement?.Stop();

	internal override bool FollowLeader()
	{
		if ( !IsLiveTarget( Leader ) ) return false;
		if ( WorldPosition.Distance( Leader.WorldPosition ) > FollowDistance )
			MoveToward( Leader.WorldPosition, FollowDistance );
		else
		{
			Movement?.Stop();
			Animation.SetLookTarget( Leader );
		}
		return true;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => Health <= 0 ? null
		: Leader.IsValid() && Leader == e.Source.GameObject ? new( "#npc.action.stop_following", "person_off", null )
		: new( "#npc.action.follow", "follow_the_signs", null );

	bool IPressable.CanPress( IPressable.Event e ) => Health > 0;
	bool IPressable.Press( IPressable.Event e )
	{
		ToggleFollow( e.Source.GameObject );
		return true;
	}

	[Rpc.Host]
	void ToggleFollow( GameObject source )
	{
		var player = UsePlayer( source );
		if ( !player.IsValid() ) return;
		Leader = Leader == player.GameObject ? null : player.GameObject;
		if ( Leader.IsValid() ) OnFollowStarted();
		else Movement?.Stop();
	}
}
