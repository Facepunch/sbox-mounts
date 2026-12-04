using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public string Gang { get; set; }
	[Property] public float SafeDistance { get; set; }
	[Property] public float FriendlyDamageRemaining { get; set; }
	GameObject danger;

	void NoticeAttacker( IDamageable.DamageEvent hit )
	{
		if ( (SafeDistance <= 0 && BiteDamage <= 0) || Stationary ) return;
		var attacker = hit.Instigator;
		if ( !attacker.IsValid() || attacker == GameObject ) return;
		var player = attacker.GetComponent<PlayerController>();
		var pawn = attacker.GetComponent<BaseNpc>();
		if ( !player.IsValid() && !pawn.IsValid() ) return;
		if ( BiteDamage > 0 )
		{
			Retaliate( attacker );
			return;
		}
		if ( GetComponentInChildren<BaseCombatWeapon>().IsValid() ) return;
		if ( player.IsValid() && FriendlyDamageRemaining > 0 )
		{
			FriendlyDamageRemaining -= hit.AcceptedDamage;
			if ( FriendlyDamageRemaining > 0 ) return;
		}
		if ( pawn is MountedPawn other && !string.IsNullOrEmpty( Gang ) && Gang == other.Gang ) return;
		if ( ActiveSchedule is EscapeSchedule escape && escape.Attacker == attacker ) return;
		danger = attacker;
		EndCurrentSchedule();
	}

	protected override BaseSchedule SelectSchedule()
	{
		if ( danger.IsValid() )
		{
			var escape = GetSchedule<EscapeSchedule>();
			escape.Attacker = danger;
			escape.Distance = BiteDamage > 0 ? (WorldPosition - danger.WorldPosition).WithZ( 0 ).Length + Game.Random.Float( 300, 600 ) * Units.InchesPerUnit : SafeDistance;
			danger = null;
			return escape;
		}
		if ( IsLiveTarget( quarry ) ) return GetSchedule<DogAttackSchedule>();
		return Stationary ? GetSchedule<IdleSchedule>() : GetSchedule<WanderSchedule>();
	}

	sealed class EscapeSchedule : BaseSchedule
	{
		public GameObject Attacker { get; set; }
		public float Distance { get; set; }
		public override int Priority => SchedulePriorities.Survival;
		public override bool Interruptible => false;
		protected override bool ShouldCancel() => !IsLiveTarget( Attacker );

		protected override void OnStart()
		{
			var offset = (GameObject.WorldPosition - Attacker.WorldPosition).WithZ( 0 );
			float distance = Distance;
			if ( offset.Length >= distance ) return;
			var away = offset.Length > 0 ? offset.Normal : GameObject.WorldRotation.Forward;
			var point = GameObject.WorldPosition + away * (distance - offset.Length);
			if ( Npc.Movement.ProjectPoint( point ) is { } target )
				AddTask( new MoveToTask( target ) { Speed = Npc.Movement.RunSpeed } );
		}
	}
}
