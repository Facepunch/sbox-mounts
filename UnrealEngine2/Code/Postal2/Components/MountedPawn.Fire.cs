using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	bool PanickingOnFire => Burning.IsValid() && FireScale == 1 && !Animal && !Stationary;

	void StartFirePanic( GameObject attacker )
	{
		EndCurrentSchedule();
		if ( GetComponent<BaseNpcInventory>() is { ActiveItem: BaseCombatWeapon weapon } items )
		{
			weapon.WorldPosition = weapon.WorldModel.IsValid() ? weapon.WorldModel.WorldPosition : EyePosition;
			items.Drop( weapon );
		}
		opponent = null;
		if ( attacker != GameObject && IsLiveTarget( attacker ) ) danger = attacker;
	}

	sealed class RunOnFireSchedule : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Survival;
		public override bool Interruptible => false;
		protected override bool ShouldCancel() => !((MountedPawn)Npc).PanickingOnFire;

		protected override void OnStart()
		{
			const float range = 512 * Units.InchesPerUnit;
			var offset = new Vector3( Game.Random.Float( -range, range ), Game.Random.Float( -range, range ), 0 );
			if ( Npc.Movement.ProjectPoint( Npc.WorldPosition + offset ) is { } target )
				AddTask( new MoveToTask( target, 70 * Units.InchesPerUnit ) { Speed = Npc.Movement.RunSpeed } );
			else AddTask( new WaitTask( 0.5f ) );
		}
	}
}
