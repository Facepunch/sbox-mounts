using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Tasks;

namespace Source1.Portal2;

[Library]
public static class Robots
{
	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All()
	{
		yield return Robot( "atlas", "Atlas", "ballbot", 32, 64 );
		yield return Robot( "pbody", "P-body", "eggbot", 26, 80 );
	}

	static EntityDefinition Robot( string name, string title, string model, float width, float height ) =>
		new( "portal2", EntityKind.Npc, name, title, $"models/player/{model}/{model}.mdl", CoopRobot.Idle )
		{
			Build = p =>
			{
				var robot = p.Npc<CoopRobot>();
				robot.IsAtlas = name == "atlas";
				robot.MaxHealth = robot.Health = 100;
				p.Navigation( radius: width / 2, height: height );
				p.Root.GetComponent<DoorNavigation>( true ).MovementMode = NavigationLayer.MovementModes.Kinematic;
				p.Box( width, height );
			}
		};
}

public sealed partial class CoopRobot : BaseNpc, Component.IPressable
{
	[Sync( SyncFlags.FromHost )] public GameObject Leader { get; private set; }
	[Property] public bool IsAtlas { get; set; }
	TimeUntil nextUse;

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => Npcs.FollowTooltip( true, Leader );
	bool IPressable.Press( IPressable.Event e ) { ToggleFollow( e.Source.GameObject ); return true; }

	[Rpc.Host]
	void ToggleFollow( GameObject source )
	{
		if ( Health <= 0 || nextUse > 0 || Npcs.FollowPlayer( source, WorldPosition ) is not { } user ) return;
		if ( Leader.IsValid() && Leader != user ) return;
		Leader = Leader == user ? null : user;
		if ( !Scared ) Express( Reaction.Hello, user );
		nextUse = 1;
		EndCurrentSchedule();
	}

	protected override BaseSchedule SelectSchedule()
	{
		if ( Scared )
		{
			var flee = GetSchedule<FleeSchedule>();
			flee.Source = threat;
			return flee;
		}
		if ( LeaderOutOfReach ) return GetSchedule<FollowSchedule>();
		if ( Attention.IsValid() ) return GetSchedule<VisitSchedule>();
		if ( Leader.IsValid() ) return GetSchedule<IdleSchedule>();

		var wander = GetSchedule<WanderSchedule>();
		wander.Radius = 180;
		return wander;
	}

	bool LeaderOutOfReach => Leader.IsValid() && IsLiveTarget( Leader ) && WorldPosition.Distance( Leader.WorldPosition ) > 140;

	sealed class VisitSchedule : BaseSchedule
	{
		protected override void OnStart()
		{
			var robot = (CoopRobot)Npc;
			var guest = robot.Attention;
			if ( robot.approaching && robot.WorldPosition.Distance( guest.WorldPosition ) > 112 )
				AddTask( new MoveToTask( guest, 92 ) { Speed = 110 } );
			AddTask( new LookAtTask( guest ) );
			AddTask( new WaitTask( 4 ) );
		}

		protected override bool ShouldCancel() => !((CoopRobot)Npc).Attention.IsValid() || ((CoopRobot)Npc).LeaderOutOfReach;
		protected override void OnEnd() => Npc.Animation.ClearLookTarget();
	}

	sealed class FollowSchedule : BaseSchedule
	{
		protected override void OnStart() => AddTask( new MoveToTask( ((CoopRobot)Npc).Leader, 100 ) );
	}

	protected override void OnDamaged( IDamageable.DamageEvent e )
	{
		base.OnDamaged( e );
		if ( e.AcceptedDamage <= 0 ) return;
		Spark( e.DamageInfo.Position );
		if ( Networking.IsHost && Health > 0 && e.Instigator.IsValid() && e.Instigator != GameObject )
		{
			Alarm( e.Instigator );
			if ( Senses.FindNearestVisible( "npc" )?.GetComponent<CoopRobot>() is { } witness
				&& witness != this && Nearby( witness.GameObject ) ) witness.Alarm( e.Instigator );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Spark( Vector3 position )
	{
		if ( !Application.IsDedicatedServer ) WeaponEffects.ElectricSpark( position, 1, Vector3.Up, "portal2" );
	}

	protected override void OnDestroy()
	{
		player.Dispose();
		base.OnDestroy();
	}
}
