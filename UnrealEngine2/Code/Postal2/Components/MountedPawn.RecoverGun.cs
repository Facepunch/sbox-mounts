using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	bool TryGoForGun( GameObject attacker )
	{
		if ( !inventory.IsValid() ) inventory = GetComponent<BaseNpcInventory>();
		if ( !inventory.IsValid() ) return false;
		foreach ( var obj in Scene.FindInPhysics( new Sphere( WorldPosition, 2048 * Units.InchesPerUnit ) ) )
		{
			if ( obj.GetComponentInParent<BaseCombatWeapon>() is not { Inventory: null } gun || !CanFightWith( gun )
				|| !gun.CanPickup( inventory ) || !HasLineOfSight( gun.GameObject ) ) continue;

			var fetch = GetSchedule<RecoverGunSchedule>();
			fetch.Gun = gun;
			fetch.Attacker = attacker;
			observation = fetch;
			return true;
		}
		return false;
	}

	sealed class RecoverGunSchedule : BaseSchedule
	{
		public BaseCombatWeapon Gun;
		public GameObject Attacker;
		public override int Priority => SchedulePriorities.Survival;

		protected override bool ShouldCancel()
		{
			var pawn = (MountedPawn)Npc;
			if ( !IsLiveTarget( Attacker ) || !Gun.IsValid() || !pawn.inventory.IsValid() ) return true;
			if ( Gun.Inventory.IsValid() && Gun.Inventory != pawn.inventory ) return true;
			var offset = Npc.WorldPosition - Attacker.WorldPosition;
			const float range = 180 * Units.InchesPerUnit;
			if ( offset.LengthSquared >= range * range ) return false;
			var forward = Attacker.GetComponent<PlayerController>()?.EyeTransform.Rotation.Forward ?? Attacker.WorldRotation.Forward;
			return forward.Dot( offset.Normal ) > ViewConeDot && pawn.HasLineOfSight( Attacker );
		}

		protected override void OnStart()
		{
			if ( !Gun.IsValid() )
			{
				OnCancelled();
				return;
			}
			Npc.Animation.SetLookTarget( Gun.GameObject );
			AddTask( new CollectTask( this, Gun.GameObject ) { Speed = Npc.Movement.WalkSpeed } );
		}

		protected override void OnEnd() => Npc.Animation.ClearLookTarget();

		protected override void OnCancelled()
		{
			if ( !IsLiveTarget( Attacker ) ) return;
			var pawn = (MountedPawn)Npc;
			var beg = pawn.GetSchedule<BegSchedule>();
			beg.Attacker = Attacker;
			pawn.observation = beg;
		}

		sealed class CollectTask( RecoverGunSchedule fetch, GameObject target ) : MoveToTask( target )
		{
			protected override TaskResult OnUpdate()
			{
				var pawn = (MountedPawn)Npc;
				var gun = fetch.Gun;
				if ( gun.Inventory != pawn.inventory )
				{
					var status = base.OnUpdate();
					if ( status == TaskResult.Running ) return status;
					if ( status == TaskResult.Success ) pawn.inventory.PickupWorldItem( gun );
					if ( gun.Inventory != pawn.inventory )
					{
						fetch.OnCancelled();
						return TaskResult.Failed;
					}
				}
				pawn.inventory.Switch( gun );
				pawn.Vocalize( pawn.InsultReplies.Fight, interrupt: true );
				pawn.opponent = fetch.Attacker;
				return TaskResult.Success;
			}
		}
	}
}
