using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;
using UnrealEngine2.Postal2.Weapons;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	public readonly record struct VoiceLine( string Path, float Duration );
	[Property] public VoiceLine[] Surprised { get; set; }
	[Property] public VoiceLine[] PhotoReaction { get; set; }
	[Property] public VoiceLine[] WetReaction { get; set; }
	[Property] public string VomitSequence { get; set; }
	[Property] public float VomitDuration { get; set; }
	[Property] public float Stomach { get; set; }
	[Property] public string[] NauseaSounds { get; set; }
	[Property] public string[] VomitSounds { get; set; }
	[Property] public float Curiosity { get; set; }
	bool vomiting, hasVomited, sick, lookForTrouble;
	GameObject startledBy, vomitedOnBy;

	internal void HitByVomit( GameObject source )
	{
		if ( BiteDamage > 0 ) { ReactToDogSplash( source ); return; }
		if ( Health <= 0 || Stationary || vomiting || VomitDuration <= 0 || ActiveSchedule is VomitReactionSchedule
			|| (ActiveSchedule is StartleReactionSchedule && sick) || !IsLiveTarget( source ) ) return;
		vomitedOnBy = source;
		EndCurrentSchedule();
	}

	sealed class VomitReactionSchedule : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Survival;
		public override bool Interruptible => false;

		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			if ( !pawn.Police && !pawn.opponent.IsValid() ) pawn.danger = pawn.vomitedOnBy;
			pawn.vomitedOnBy = null;
			AddTask( new VomitTask() );
		}
	}
	bool flee, retreatFirst, reactingToPhoto;
	VoiceLine response;

	internal void DousedInGas( GameObject source )
	{
		if ( Cat.IsValid() || BiteDamage > 0 ) Splashed( source );
		else if ( !vomiting ) Startle( source, Surprised );
	}

	bool hissBeforeEscape;
	internal void Splashed( GameObject source )
	{
		if ( BiteDamage > 0 ) { ReactToDogSplash( source ); return; }
		if ( vomiting ) return;
		if ( WetReaction is not null && IsLiveTarget( source ) )
		{
			Startle( source, CanWitness( source ) ? WetReaction : Surprised, retreat: true );
			return;
		}
		if ( !Cat.IsValid() || Health <= 0 || !IsLiveTarget( source ) || danger.IsValid() || ActiveSchedule is EscapeSchedule ) return;
		hissBeforeEscape = Cat.HissDuration > 0 && Game.Random.Float() < 0.25f;
		danger = source;
		EndCurrentSchedule();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayHiss()
	{
		Renderer.Animation.Parameters.TryTrigger( "hiss" );
		if ( !Application.IsDedicatedServer && Cat.Hiss is { } sound ) StartVoice( sound, false );
	}

	internal float ShownChampPhoto( GameObject source, out bool recognized )
	{
		recognized = false;
		if ( TellOffLines is { Length: > 0 } ) return AnswerPetition( PetitionAnswer.TellOff );
		var duration = Startle( source, PhotoReaction, photo: true );
		recognized = duration.HasValue;
		return duration ?? 0;
	}

	float? Startle( GameObject source, VoiceLine[] lines, bool photo = false, bool retreat = false )
	{
		if ( !Networking.IsHost || Health <= 0 || Stationary || SafeDistance <= 0 || !IsLiveTarget( source )
			|| opponent.IsValid() || danger.IsValid() || startledBy.IsValid() || ActiveSchedule is EscapeSchedule ) return null;
		startledBy = source;
		reactingToPhoto = photo;
		flee = photo || FarFirearm is null || Health < FleeBelowHealth;
		sick = retreat && !hasVomited && VomitDuration > 0 && Stomach < 1 && Game.Random.Float() >= Stomach * 0.9f;
		retreatFirst = retreat && !flee && !sick;
		response = lines is { Length: > 0 } ? Game.Random.FromArray( lines ) : default;
		EndCurrentSchedule();
		return response.Duration;
	}

	BaseSchedule SelectStartleReaction()
	{
		if ( IsLiveTarget( vomitedOnBy ) ) return GetSchedule<VomitReactionSchedule>();
		if ( !startledBy.IsValid() ) return null;
		if ( opponent.IsValid() || danger.IsValid() || !IsLiveTarget( startledBy ) )
		{
			startledBy = null;
			return null;
		}
		var reaction = GetSchedule<StartleReactionSchedule>();
		reaction.Source = startledBy;
		startledBy = null;
		return reaction;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayVomit( string sound )
	{
		Renderer.Animation.Parameters.TryTrigger( VomitSequence );
		if ( !Application.IsDedicatedServer && sound is not null ) StartVoice( sound, false );
	}

	sealed class VomitTask : BaseTask
	{
		TimeUntil wait;
		bool started;

		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			pawn.vomiting = true;
			pawn.Vocalize( pawn.NauseaSounds );
			wait = Game.Random.Float( 0.5f, 1.5f );
		}

		protected override TaskResult OnUpdate()
		{
			if ( wait > 0 ) return TaskResult.Running;
			if ( started ) return TaskResult.Success;
			var pawn = (MountedPawn)Npc;
			started = true;
			pawn.hasVomited = true;
			pawn.PlayVomit( pawn.VomitSounds is { Length: > 0 } ? Game.Random.FromArray( pawn.VomitSounds ) : null );
			wait = pawn.VomitDuration;
			return TaskResult.Running;
		}

		protected override void OnEnd()
		{
			var pawn = (MountedPawn)Npc;
			pawn.vomiting = false;
			if ( Status == TaskResult.Success && pawn.Police && !pawn.opponent.IsValid() ) pawn.lookForTrouble = true;
		}
	}

	sealed class LookForTroubleSchedule : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Alert;
		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			pawn.lookForTrouble = false;
			pawn.EquipFirearm( pawn.FarFirearm );
			float wait = 2 + pawn.Curiosity;
			AddTask( new WaitTask( wait ) );
			do
			{
				AddTask( new LookAroundTask( wait ) );
				AddTask( new LookAroundTask( wait ) );
			} while ( Game.Random.Float() < pawn.Curiosity.Clamp( 0, 1 ) * 0.5f );
		}
		protected override void OnEnd() => Npc.Animation.ClearLookTarget();
	}

	sealed class LookAroundTask( float duration ) : WaitTask( duration )
	{
		protected override void OnStart()
		{
			base.OnStart();
			var direction = Rotation.FromYaw( Game.Random.Float( -90, 90 ) ) * Npc.WorldRotation.Forward;
			Npc.Animation.SetLookTarget( Npc.EyePosition + direction * (4096 * Units.InchesPerUnit) );
		}
	}

	sealed class StartleReactionSchedule : BaseSchedule
	{
		public GameObject Source { get; set; }
		public override int Priority => SchedulePriorities.Alert;
		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			if ( pawn.flee ) pawn.danger = Source;
			else pawn.opponent = Source;

			AddTask( new LookAtTask( Source ) );
			var line = pawn.response;
			if ( line.Path is not null )
			{
				pawn.PlayVoice( line.Path, false, interrupt: pawn.reactingToPhoto );
				AddTask( new WaitTask( line.Duration ) );
			}
			if ( pawn.sick )
				AddTask( new VomitTask() );
			if ( pawn.retreatFirst )
			{
				var away = (pawn.WorldPosition - Source.WorldPosition).WithZ( 0 ).Normal;
				if ( pawn.Movement.ProjectPoint( pawn.WorldPosition + away * (300 * Units.InchesPerUnit) ) is { } point )
					AddTask( new MoveToTask( point ) { Speed = pawn.Movement.RunSpeed } );
			}
		}

		public override bool Interruptible => false;
		protected override bool ShouldCancel() => !IsLiveTarget( Source );
		protected override void OnEnd() => Npc.Animation.ClearLookTarget();
	}
}
