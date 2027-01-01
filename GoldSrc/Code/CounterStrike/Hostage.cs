using GoldSrc.HalfLife;

namespace GoldSrc.CounterStrike;

[Title( "Hostage" ), Category( "Counter-Strike" )]
[NpcDefinition( "hostage_entity", "hostage", MonsterClass.HumanPassive, 100, 10, 62, 200,
	Mount = "cstrike", Blood = BloodColor.Red )]
public class Hostage : Npc, Component.IPressable
{
	[Sync( SyncFlags.FromHost )] GameObject Leader { get; set; }

	internal virtual string FollowSample => "hostage/hos";

	internal override void IdleMovement() => Movement?.Stop();

	internal override bool FollowLeader()
	{
		if ( !IsLiveTarget( Leader ) ) return false;
		if ( WorldPosition.DistanceSquared( Leader.WorldPosition ) > 80 * 80 )
			MoveToward( Leader.WorldPosition, 80 );
		else
		{
			Movement?.Stop();
			Animation.SetLookTarget( Leader );
		}
		return true;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => Leader == e.Source.GameObject
		? new( "#npc.action.stop_following", "person_off", null )
		: new( "#npc.action.follow", "follow_the_signs", null );

	bool IPressable.CanPress( IPressable.Event e ) => Health > 0;
	bool IPressable.Press( IPressable.Event e )
	{
		Follow( e.Source.GameObject );
		return true;
	}

	[Rpc.Host]
	void Follow( GameObject source )
	{
		var player = source?.GetComponentInParent<PlayerController>();
		if ( Health <= 0 || !player.IsValid() || player.WorldPosition.DistanceSquared( WorldPosition ) > 160 * 160 ||
			(Rpc.Caller is not null && player.Network.Owner != Rpc.Caller) ) return;

		Leader = Leader == player.GameObject ? null : player.GameObject;
		if ( Leader.IsValid() ) EmitSound( FollowSample, WorldPosition );
		else Movement?.Stop();
	}
}
