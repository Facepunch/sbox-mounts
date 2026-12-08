using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	public record struct ReportLines( VoiceLine[] Snicker, VoiceLine[] Killer, VoiceLine[] Shooter, VoiceLine[] Identify );
	[Property] public ReportLines Report { get; set; }

	void SeekPolice( GameObject attacker )
	{
		if ( Report.Snicker is { Length: > 0 } snickers )
			PlayVoice( Game.Random.FromArray( snickers ).Path, false, interrupt: true );

		SearchForPolice( attacker, attacker.WorldPosition, SafeDistance );
	}

	void SearchForPolice( GameObject attacker, Vector3 dangerPosition, float distance )
	{
		const float searchRadius = 2048 * Units.InchesPerUnit;
		foreach ( var obj in Scene.FindInPhysics( new Sphere( WorldPosition, searchRadius ) ) )
		{
			if ( obj.GetComponentInParent<MountedPawn>() is not { Police: true, PlayerIsFriend: false, Health: > 0 } officer || officer == this || officer.GameObject == attacker ) continue;
			var report = GetSchedule<ReportDangerSchedule>();
			report.Officer = officer;
			report.Attacker = attacker;
			report.Position = IsLiveTarget( attacker ) && WorldPosition.DistanceSquared( attacker.WorldPosition ) < searchRadius * searchRadius
				&& HasLineOfSight( attacker ) ? attacker.WorldPosition : dangerPosition;
			observation = report;
			return;
		}
		var escape = GetSchedule<FleeAndFindPoliceSchedule>();
		escape.Attacker = attacker;
		escape.DangerPosition = dangerPosition;
		escape.Distance = System.MathF.Max( distance, (WorldPosition - dangerPosition).WithZ( 0 ).Length ) * 1.1f;
		observation = escape;
	}

	sealed class FleeAndFindPoliceSchedule : EscapeSchedule
	{
		public Vector3 DangerPosition;

		protected override void OnStart()
		{
			NoisePosition = DangerPosition;
			base.OnStart();
		}

		protected override void AddEscapeMove( MoveToTask move )
		{
			if ( (move.TargetPosition.Value - Npc.WorldPosition).WithZ( 0 ).LengthSquared <= move.StopDistance * move.StopDistance ) return;
			AddTask( move );
			AddTask( new SearchAgainTask( this ) );
		}

		sealed class SearchAgainTask( FleeAndFindPoliceSchedule escape ) : WaitTask( Game.Random.Float( 0.1f, 0.6f ) )
		{
			protected override void OnEnd()
			{
				if ( Status == TaskResult.Success )
					((MountedPawn)Npc).SearchForPolice( escape.Attacker, escape.DangerPosition, escape.Distance );
			}
		}
	}

	sealed class ReportDangerSchedule : BaseSchedule
	{
		public MountedPawn Officer;
		public GameObject Attacker;
		public Vector3 Position;
		public override int Priority => SchedulePriorities.Survival;
		protected override bool ShouldCancel() => !Officer.IsValid() || Officer.Health <= 0;

		protected override void OnCancelled()
		{
			var witness = (MountedPawn)Npc;
			if ( IsLiveTarget( Attacker ) && witness.HasLineOfSight( Attacker ) )
				witness.SearchForPolice( Attacker, Attacker.WorldPosition, witness.SafeDistance );
		}

		protected override void OnStart()
		{
			if ( ShouldCancel() ) return;
			Npc.Animation.SetLookTarget( Officer.GameObject );
			AddTask( new MoveToTask( Officer.GameObject, 256 * Units.InchesPerUnit ) { Speed = Npc.Movement.RunSpeed } );
			AddTask( new ReportTask( this ) );
		}

		protected override void OnEnd() => Npc.Animation.ClearLookTarget();

		sealed class ReportTask( ReportDangerSchedule report ) : WaitTask( 0.5f )
		{
			protected override void OnStart()
			{
				base.OnStart();
				Npc.Animation.SetLookTarget( report.Position );
			}

			protected override void OnEnd()
			{
				if ( Status != TaskResult.Success || !report.Officer.IsValid() || report.Officer.Health <= 0 ) return;
				var pawn = (MountedPawn)Npc;
				var lines = IsLiveTarget( report.Attacker ) ? pawn.Report.Killer : pawn.Report.Shooter;
				var line = lines is { Length: > 0 } ? Game.Random.FromArray( lines ) : default;
				pawn.PlayGesture( "s_angry" );
				if ( line.Path is not null ) pawn.PlayVoice( line.Path, false, interrupt: true );

				var officer = report.Officer;
				if ( !officer.opponent.IsValid() && !(officer.ActiveSchedule?.Priority >= SchedulePriorities.Combat) )
				{
					var listen = officer.GetSchedule<HearReportSchedule>();
					listen.Witness = pawn.GameObject;
					listen.TargetPosition = report.Position;
					listen.Duration = line.Duration;
					officer.observation = listen;
					officer.EndCurrentSchedule();
				}
				report.AddTask( new WaitTask( line.Duration + 1.5f ) );
				report.AddTask( new ReturnToSceneTask( report, pawn.SafeDistance ) { Speed = pawn.Movement.RunSpeed } );
			}
		}

		sealed class ReturnToSceneTask( ReportDangerSchedule report, float distance ) : MoveToTask( report.Position, distance )
		{
			protected override void OnEnd()
			{
				base.OnEnd();
				if ( Status != TaskResult.Success ) return;
				var witness = (MountedPawn)Npc;
				if ( !IsLiveTarget( report.Attacker ) || !witness.HasLineOfSight( report.Attacker ) )
				{
					witness.observation = witness.Watch( report.Position );
					return;
				}

				Npc.Animation.SetLookTarget( report.Attacker );
				witness.PlayGesture( "s_angry" );
				var line = witness.Report.Identify is { Length: > 0 } lines ? Game.Random.FromArray( lines ) : default;
				report.AddTask( new IdentifyTask( report, line ) );
			}
		}

		sealed class IdentifyTask( ReportDangerSchedule report, VoiceLine line ) : VoiceLineTask( line )
		{
			protected override void OnEnd()
			{
				if ( Status != TaskResult.Success || !IsLiveTarget( report.Attacker ) || !report.Officer.IsValid() || report.Officer.Health <= 0 ) return;
				var officer = report.Officer;
				if ( officer.Commands.Thanks is { Length: > 0 } lines )
					officer.PlayVoice( Game.Random.FromArray( lines ).Path, false, interrupt: true );
				var witness = (MountedPawn)Npc;
				witness.observation = witness.Watch( report.Attacker.WorldPosition );
				officer.opponent = report.Attacker;
				officer.EndCurrentSchedule();
			}
		}
	}

	sealed class HearReportSchedule : InvestigateSchedule
	{
		public GameObject Witness;
		public float Duration;
		public override int Priority => SchedulePriorities.Alert;

		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			Npc.Movement.Stop();
			if ( Witness.IsValid() ) Npc.Animation.SetLookTarget( Witness );
			AddTask( new WaitTask( Duration ) );
			if ( pawn.Commands.Investigate is { Length: > 0 } lines )
				AddTask( new VoiceLineTask( Game.Random.FromArray( lines ) ) );
			Speed = pawn.Movement.RunSpeed;
			base.OnStart();
		}
	}
}
