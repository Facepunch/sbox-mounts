using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public BoxCollider CrawlHull { get; set; }
	[Property] public float CrawlSpeed { get; set; }
	[Property] public float ProneBegDuration { get; set; }
	enum CrawlStage { Upright, Falling, Prone, Begging, Cowering }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnCrawlChanged ) )] int CrawlPose { get; set; }
	float standingEyeHeight;
	bool MustCrawl => ((MissingLimbs & 12) != 0 || throatCrawl) && CrawlHull.IsValid();

	void OnCrawlChanged( int previous, int current )
	{
		Renderer?.Animation.Parameters.TrySet( "wounded_crawl", current != (int)CrawlStage.Upright );
		Renderer?.Animation.Parameters.TrySet( "prone_beg", current == (int)CrawlStage.Begging );
		Renderer?.Animation.Parameters.TrySet( "prone_cower", current == (int)CrawlStage.Cowering );
		if ( (previous >= (int)CrawlStage.Prone) == (current >= (int)CrawlStage.Prone) ) return;
		if ( !CrawlHull.IsValid() || GetComponent<CapsuleCollider>( true ) is not { } upright ) return;
		upright.Enabled = current < (int)CrawlStage.Prone;
		CrawlHull.Enabled = !upright.Enabled;
		if ( CrawlHull.Enabled )
		{
			standingEyeHeight = EyeHeight;
			// The original eye offset is 80% of the half-height above the cylinder centre.
			EyeHeight = CrawlHull.Center.z * 1.8f * WorldScale.z;
		}
		else
			EyeHeight = standingEyeHeight;
	}

	void CryWhenWounded()
	{
		if ( Crying is not { Length: > 0 } || (CrawlPose != (int)CrawlStage.Begging && nextPain > 0) ) return;
		nextPain = PleadOrCry( false ) + Game.Random.Float();
	}

	sealed class WoundedCrawlSchedule : BaseSchedule
	{
		public GameObject Attacker;
		public override int Priority => SchedulePriorities.Survival;

		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			pawn.Movement.Stop();
			pawn.CrawlPose = (int)CrawlStage.Falling;
			pawn.nextPain = 0;
			AddTask( new WaitTask( pawn.ForwardFallDuration ) );
			AddTask( new CrawlForwardTask( Attacker ) );
		}

		protected override void OnEnd()
		{
			var pawn = (MountedPawn)Npc;
			pawn.Movement.Stop();
			pawn.CrawlPose = (int)CrawlStage.Upright;
		}
	}

	sealed class CrawlForwardTask( GameObject attacker ) : BaseTask
	{
		TimeUntil retry;
		protected override TaskResult OnUpdate()
		{
			if ( retry > 0 ) return TaskResult.Running;
			var pawn = (MountedPawn)Npc;
			var hull = pawn.CrawlHull;
			if ( !hull.Enabled )
			{
				var half = hull.Scale * 0.5f * pawn.WorldScale;
				var center = pawn.WorldPosition + Vector3.Up * (half.z + 0.1f);
				var trace = pawn.Scene.Trace.Box( new BBox( -half, half ), center, center ).IgnoreGameObjectHierarchy( pawn.GameObject ).WithoutTags( "trigger", "debris" ).Run();
				if ( trace.StartedSolid || trace.Hit )
				{
					retry = 3;
					return TaskResult.Running;
				}
				pawn.CrawlPose = (int)CrawlStage.Prone;
				pawn.nextPain = 0;
				pawn.Vocalize( pawn.CowerSounds, interrupt: true );
			}
			const float range = 180 * Units.InchesPerUnit;
			bool begging = pawn.CrawlPose == (int)CrawlStage.Begging;
			bool cowering = pawn.CrawlPose == (int)CrawlStage.Cowering;
			if ( IsLiveTarget( attacker ) && attacker.WorldPosition.DistanceSquared( pawn.WorldPosition ) < range * range
				&& (begging || cowering || Threatens( pawn )) )
			{
				var toAttacker = (attacker.WorldPosition - pawn.WorldPosition).Normal;
				if ( cowering || (!begging && pawn.WorldRotation.Forward.Dot( toAttacker ) <= pawn.SeeViewCone && pawn.CowerDuration > 0) )
				{
					pawn.Movement.Stop();
					pawn.CrawlPose = (int)CrawlStage.Cowering;
					if ( !cowering ) pawn.Vocalize( pawn.CowerSounds, interrupt: true );
					retry = pawn.CowerDuration;
					return TaskResult.Running;
				}
				if ( pawn.ProneBegDuration > 0 )
				{
					pawn.Movement.Stop();
					if ( Game.Random.Float() <= 0.7f )
					{
						pawn.CrawlPose = (int)CrawlStage.Begging;
						pawn.PleadOrCry( Game.Random.Float() <= 0.7f );
						retry = pawn.ProneBegDuration;
					}
					else retry = Game.Random.Float( 3, 5 );
					return TaskResult.Running;
				}
			}
			if ( begging || cowering ) pawn.CrawlPose = (int)CrawlStage.Prone;
			if ( !pawn.Police && pawn.BodyNoticeRadius > 0 )
				DeadBodyMarker.NotifyWitnesses( pawn.GameObject, pawn.WorldTransform.PointToWorld( hull.Center ), pawn.BodyNoticeRadius );
			var destination = pawn.WorldPosition + pawn.WorldRotation.Forward * (64 * Units.InchesPerUnit);
			pawn.Movement.MoveTo( destination, 1, pawn.CrawlSpeed );
			retry = 3;
			return TaskResult.Running;
		}

		bool Threatens( MountedPawn pawn )
		{
			if ( attacker.GetComponent<BaseInventoryComponent>()?.ActiveItem is not BaseCombatWeapon weapon || weapon is Weapons.Weapon { Violent: false } ) return false;
			var facing = attacker.GetComponent<PlayerController>()?.EyeTransform.Rotation ?? attacker.WorldRotation;
			return facing.Forward.Dot( (pawn.WorldPosition - attacker.WorldPosition).Normal ) > ViewConeDot && pawn.HasLineOfSight( attacker );
		}
	}
}
