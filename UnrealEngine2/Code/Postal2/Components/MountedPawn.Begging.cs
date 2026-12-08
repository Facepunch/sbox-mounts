using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public float BegChance { get; set; }
	[Property] public string PleaGroup { get; set; }
	[Property] public VoiceLine[] Pleas { get; set; }
	[Property] public VoiceLine[] Crying { get; set; }
	[Property] public VoiceLine[] FrightenedApologies { get; set; }
	[Property] public VoiceLine[] TrashTalk { get; set; }

	[Sync( SyncFlags.FromHost ), Change( nameof( OnBeggingChanged ) )] bool Begging { get; set; }
	void OnBeggingChanged( bool before, bool after ) => Renderer?.Animation.Parameters.TrySet( "begging", after );

	float PleadOrCry( bool plead )
	{
		var lines = plead ? Pleas : Crying;
		if ( lines is not { Length: > 0 } ) return 0;
		var line = Scene.GetSystem<DialogueVoices>().Next( DialogueClass, plead ? PleaGroup : "lCrying", lines );
		PlayVoice( line.Path, false, interrupt: true );
		return line.Duration;
	}

	enum BegReaction { None, Police, TalkBack, FindGun }

	sealed class BegSchedule : BaseSchedule
	{
		public GameObject Attacker;
		bool hasBegged;
		public override int Priority => SchedulePriorities.Survival;
		protected override bool ShouldCancel() => !IsLiveTarget( Attacker );

		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			pawn.Movement.Stop();
			pawn.GetComponent<BaseNpcInventory>()?.Switch( null, allowHolster: true );
			pawn.Begging = true;
			pawn.Animation.SetLookTarget( Attacker );
			if ( hasBegged && pawn.FrightenedApologies is { Length: > 0 } lines )
				AddTask( new VoiceLineTask( pawn.Scene.GetSystem<DialogueVoices>().Next( pawn.DialogueClass, "lFrightenedApology", lines ) ) );
			hasBegged = true;
			var reaction = BegReaction.None;
			if ( Game.Random.Float() < pawn.Courage ) reaction = BegReaction.Police;
			else if ( Attacker.GetComponent<MountedPawn>() is not { Animal: true } && Game.Random.Float() < pawn.Rebel )
				reaction = BegReaction.TalkBack;
			else if ( Game.Random.Float() < pawn.Rebel && Game.Random.Float() < pawn.Courage )
				reaction = BegReaction.FindGun;
			AddTask( new PleadTask( Attacker, reaction ) );
		}

		protected override void OnEnd()
		{
			var pawn = (MountedPawn)Npc;
			pawn.Begging = false;
			pawn.PlayGesture( "gesture_end" );
			pawn.Animation.ClearLookTarget();
		}
	}

	sealed class PleadTask( GameObject attacker, BegReaction reaction ) : BaseTask
	{
		TimeUntil nextLine;
		int pleas;
		bool hasSpoken;

		protected override TaskResult OnUpdate()
		{
			if ( nextLine > 0 ) return TaskResult.Running;
			var pawn = (MountedPawn)Npc;
			if ( hasSpoken && !IsThreatened( pawn ) )
			{
				if ( reaction == BegReaction.Police && pawn.Health > pawn.MaxHealth * 0.4f && Game.Random.Float() < pawn.Courage )
				{
					pawn.SeekPolice( attacker );
					return TaskResult.Success;
				}
				if ( reaction == BegReaction.FindGun && pawn.Health > pawn.MaxHealth * 0.4f && pawn.TryGoForGun( attacker ) )
					return TaskResult.Success;
				if ( reaction == BegReaction.TalkBack && pawn.TrashTalk is { Length: > 0 } && Game.Random.Float() < pawn.Rebel )
				{
					var defy = pawn.GetSchedule<DefyAttackerSchedule>();
					defy.Attacker = attacker;
					defy.LastPosition = attacker.WorldPosition;
					pawn.observation = defy;
					return TaskResult.Success;
				}
				if ( pleas > Game.Random.Float( 0, 10 ) )
				{
					pawn.danger = attacker;
					return TaskResult.Success;
				}
			}

			hasSpoken = true;
			bool plead = Game.Random.Float() <= 0.7f;
			if ( plead )
			{
				pleas++;
				pawn.PlayGesture( Game.Random.Int( 0, 1 ) == 0 ? "c_beg1" : "c_beg2" );
			}
			nextLine = pawn.PleadOrCry( plead ) + Game.Random.Float( 0, 2 );
			return TaskResult.Running;
		}

		bool IsThreatened( MountedPawn pawn )
		{
			var weapon = attacker.GetComponent<BaseInventoryComponent>()?.ActiveItem;
			if ( weapon is not BaseCombatWeapon || weapon is Weapons.Weapon { Violent: false } ) return false;
			var offset = pawn.WorldPosition - attacker.WorldPosition;
			if ( weapon is Weapons.Weapon { Threat.TraceDistance: { } reach } && offset.LengthSquared > 4 * reach * reach ) return false;
			return pawn.IsWatchedBy( attacker );
		}
	}

	bool IsWatchedBy( GameObject attacker )
	{
		if ( attacker.GetComponent<MountedPawn>() is { } watcher ) return watcher.CanWitness( GameObject );
		var forward = attacker.GetComponent<PlayerController>()?.EyeTransform.Rotation.Forward ?? attacker.WorldRotation.Forward;
		return forward.Dot( WorldPosition - attacker.WorldPosition ) >= 0 && HasLineOfSight( attacker );
	}

	sealed class DefyAttackerSchedule : BaseSchedule
	{
		public GameObject Attacker;
		public Vector3 LastPosition;
		public override int Priority => SchedulePriorities.Survival;

		protected override void OnStart()
		{
			if ( !IsLiveTarget( Attacker ) )
			{
				var pawn = (MountedPawn)Npc;
				pawn.observation = pawn.EscapeNoise( LastPosition );
				return;
			}
			Npc.Animation.SetLookTarget( Attacker );
			AddTask( new TauntTask( this ) );
		}

		protected override void OnEnd()
		{
			((MountedPawn)Npc).PlayGesture( "gesture_end" );
			Npc.Animation.ClearLookTarget();
		}
	}

	sealed class TauntTask( DefyAttackerSchedule schedule ) : BaseTask
	{
		TimeUntil check;
		int checks;

		protected override void OnStart()
		{
			Taunt( (MountedPawn)Npc );
			check = 0.3f;
		}

		protected override TaskResult OnUpdate()
		{
			if ( check > 0 ) return TaskResult.Running;
			check = 0.3f;
			var pawn = (MountedPawn)Npc;
			var attacker = schedule.Attacker;
			if ( !IsLiveTarget( attacker ) )
			{
				pawn.observation = pawn.EscapeNoise( schedule.LastPosition );
				return TaskResult.Success;
			}
			schedule.LastPosition = attacker.WorldPosition;
			if ( pawn.IsWatchedBy( attacker ) )
			{
				var beg = pawn.GetSchedule<BegSchedule>();
				beg.Attacker = attacker;
				pawn.observation = beg;
				return TaskResult.Success;
			}
			if ( ++checks == 8 )
			{
				checks = 0;
				Taunt( pawn );
			}
			return TaskResult.Running;
		}

		static void Taunt( MountedPawn pawn )
		{
			pawn.PlayGesture( Game.Random.Int( 0, 1 ) == 0 ? "s_angry" : "s_midfinger" );
			var line = pawn.Scene.GetSystem<DialogueVoices>().Next( pawn.DialogueClass, "lTrashTalk", pawn.TrashTalk );
			pawn.PlayVoice( line.Path, false, interrupt: true );
		}
	}

}
