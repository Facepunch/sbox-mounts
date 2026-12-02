using Sandbox.Npcs.Schedules;

namespace Source1.Css;

[Title( "CS:S Bot" )]
public sealed class Bot : CombatNpc, DoorNavigation.IPlayerDoorUser
{
	protected override void OnStart()
	{
		base.OnStart();
		if ( !Networking.IsHost || Weapon is not Firearm || Game.Random.Float( 0, 100 ) >= 33.3f ) return;

		// Stock bots only choose flashbangs on teams without human teammates.
		var roll = Game.Random.Float( 0, 100 );
		var noHumanAlly = !Scene.GetAllComponents<PlayerController>().Any( p => GetDisposition( p.GameObject ) == Sandbox.Npcs.Disposition.Friendly );
		var grenade = roll < 10 ? "smokegrenade" : roll < 35 && noHumanAlly ? "flashbang" : "hegrenade";
		var prefab = GameObject.GetPrefab( $"mount://css/entities/weapons/{grenade}.prefab" );
		if ( prefab.IsValid() && Inventory.Pickup( prefab ) is GrenadeWeapon item ) Inventory.Switch( item );
	}

	internal float RunSpeed => Weapon is Firearm { MovementSpeed: > 0 } gun ? gun.MovementSpeed : 250;

	bool DoorNavigation.IPlayerDoorUser.ShouldWaitForDoor( MovingDoor door )
	{
		if ( door is not (PropDoor { State: PropDoor.DoorState.Closed } or BrushDoor { State: Sandbox.Mapping.Door.DoorState.Closed }) )
			return false;
		if ( door is BrushDoor { TouchOpens: true, IsUsable: false } ) return false;
		if ( door.IsLocked || (ActiveSchedule is CombatEngageSchedule && Weapon is not Knife) )
			return true;

		// Bots use the same handle and map permissions as players.
		var press = (IPressable)door;
		var use = new IPressable.Event( this );
		if ( !press.CanPress( use ) || !press.Press( use ) ) return true;
		(Movement as DoorNavigation)?.HoldMovement( 1 );
		return false;
	}

	protected override BaseSchedule SelectSchedule()
	{
		var schedule = base.SelectSchedule();
		if ( Weapon is not Knife || schedule is not CombatEngageSchedule { Target: { } target } ) return schedule;

		// The firing range includes the swing hull. Close to blade reach before committing to the attack.
		bool InReach() => !target.IsValid() || target.GetBounds().ClosestPoint( EyePosition ).Distance( EyePosition ) <= Knife.StabRange;
		if ( InReach() ) return schedule;
		var chase = GetSchedule<ChaseSchedule>();
		chase.Target = target;
		chase.Speed = RunSpeed;
		chase.InReach = false;
		chase.Reach = InReach;
		return chase;
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsHost && Movement.IsValid() )
		{
			var speed = RunSpeed;
			Movement.RunSpeed = speed;
			Movement.WalkSpeed = speed * 0.52f;
		}
		base.OnUpdate();
	}
}
