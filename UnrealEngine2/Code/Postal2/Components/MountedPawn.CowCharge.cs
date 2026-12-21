using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;
using System.Linq;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	public sealed record CowChargeSettings( float TargetChance, float Speed, float Damage, float Windup, float Recovery, string Sound );
	[Property] public CowChargeSettings CowCharge { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnHornsChanged ) )] bool LoweredHorns { get; set; }

	public sealed record CowStunSettings( string Sound, float Enter, float Exit );
	[Property] public CowStunSettings WallStun { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnCowStunned ) )] bool CowStunned { get; set; }

	void OnCowStunned( bool before, bool after ) => Renderer?.Animation.Parameters.TrySet( "cow_stunned", after );

	internal void HitWallDuringCharge()
	{
		if ( WallStun is null || !LoweredHorns || ActiveSchedule is not CowChargeSchedule charge ) return;
		charge.HitWall = true;
		LoweredHorns = false;
		Movement.Stop();
	}

	void OnHornsChanged( bool before, bool after ) => Renderer?.Animation.Parameters.TrySet( "cow_charge", after ? 1f : 0f );

	BaseSchedule SelectCowRun()
	{
		if ( ActiveSchedule is CowChargeSchedule or ScaredCowSchedule ) return ActiveSchedule;
		if ( CowCharge is not null && Game.Random.Float() < CowCharge.TargetChance )
		{
			var players = Scene.GetAllComponents<PlayerController>().Where( p => p.Active ).ToArray();
			if ( players.Length > 0 && Game.Random.FromArray( players ).GameObject is { } target && HasLineOfSight( target ) )
			{
				var charge = GetSchedule<CowChargeSchedule>();
				charge.Target = target;
				return charge;
			}
		}
		return GetSchedule<ScaredCowSchedule>();
	}

	sealed class CowChargeSchedule : BaseSchedule
	{
		public GameObject Target { get; set; }
		public bool BumpedByPawn { get; set; }
		public bool Hit { get; set; }
		public bool HitWall { get; set; }
		public override int Priority => SchedulePriorities.Survival;
		public override bool Interruptible => false;

		protected override void OnStart()
		{
			var cow = (MountedPawn)Npc;
			BumpedByPawn = Hit = HitWall = false;
			cow.Movement.Stop();
			cow.Animation.SetLookTarget( Target );
			cow.PlayGesture( "precharge" );
			cow.PlayVoice( cow.CowCharge.Sound, false );
			AddTask( new Windup( cow.CowCharge.Windup, this ) );
		}

		sealed class Windup( float duration, CowChargeSchedule charge ) : WaitTask( duration )
		{
			protected override TaskResult OnUpdate() => charge.BumpedByPawn ? TaskResult.Success : base.OnUpdate();

			protected override void OnEnd()
			{
				var cow = (MountedPawn)Npc;
				if ( Status != TaskResult.Success || !charge.Target.IsValid() || !cow.HasLineOfSight( charge.Target ) ) return;
				cow.Animation.ClearLookTarget();
				cow.LoweredHorns = true;
				var end = cow.WorldPosition + (charge.Target.WorldPosition - cow.WorldPosition).WithZ( 0 ).Normal * (2000 * Units.InchesPerUnit);
				charge.AddTask( new Dash( end, charge ) { Speed = cow.CowCharge.Speed } );
			}
		}

		sealed class Dash( Vector3 end, CowChargeSchedule charge ) : MoveToTask( end )
		{
			protected override TaskResult OnUpdate() => charge.Hit || charge.HitWall ? TaskResult.Success : base.OnUpdate();
			protected override void OnEnd()
			{
				base.OnEnd();
				var cow = (MountedPawn)Npc;
				cow.LoweredHorns = false;
				if ( Status != TaskResult.Success ) return;
				if ( !charge.HitWall )
				{
					charge.AddTask( new PlayTask( "finishcharge", cow.CowCharge.Recovery ) );
					return;
				}
				cow.PlayVoice( cow.WallStun.Sound, false, interrupt: true );
				cow.CowStunned = true;
				charge.AddTask( new Stun( cow.WallStun.Enter + Game.Random.Float( 10, 12 ) ) );
				charge.AddTask( new WaitTask( cow.WallStun.Exit ) );
			}
		}

		sealed class Stun( float duration ) : WaitTask( duration )
		{
			protected override void OnEnd() => ((MountedPawn)Npc).CowStunned = false;
		}

		protected override void OnEnd()
		{
			Npc.Animation.ClearLookTarget();
			((MountedPawn)Npc).LoweredHorns = false;
		}
	}
}
