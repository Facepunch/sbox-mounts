using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public float HurtIdleDuration { get; set; }
	[Property] public bool LimpsWhenOwnerHits { get; set; }
	[Property] public bool AlwaysLoyal { get; set; }
	const int MaxAffection = 130;
	bool hurtByOwner;
	int affection;
	TimeUntil nextAffectionLoss;
	bool excited, wantsAttention;

	void RewardCompanion( GameObject partner, int amount )
	{
		if ( CannotTrain ) return;
		if ( Hero != partner )
		{
			if ( AlwaysLoyal || !partner.GetComponent<PlayerController>().IsValid() ) affection = MaxAffection;
			else affection = quarry == partner ? -30 : 0;
		}
		Hero = partner;
		affection = System.Math.Min( MaxAffection, affection + amount );
		if ( quarry == Hero && affection >= 0 ) quarry = null;
		excited = affection > 0;
		wantsAttention = affection == 0;
		nextAffectionLoss = 30;
	}

	void HelpCompanion( GameObject target, bool defending )
	{
		if ( affection <= 0 || !Hero.IsValid() || target == Hero || ActiveSchedule is FetchSchedule { Carrying: true } ) return;
		if ( !IsLiveTarget( target ) || target == quarry || ActiveSchedule is DogAttackSchedule attack && attack.Target == target ) return;
		if ( target.GetComponent<MountedPawn>() is { } pawn && (pawn.Hero == Hero || (!defending && pawn.PlayerIsFriend)) ) return;
		EndCurrentSchedule();
		danger = null;
		quarry = target;
	}

	void UpdateCompanion()
	{
		if ( !Hero.IsValid() ) affection = 0;
		else if ( affection is > 0 and < MaxAffection && nextAffectionLoss <= 0 )
		{
			affection--;
			wantsAttention |= affection is 0 or 8 or 20 || (excited && affection <= 20);
			excited = false;
			if ( wantsAttention && ActiveSchedule is CompanionSchedule ) EndCurrentSchedule();
			nextAffectionLoss = 10;
		}

		if ( affection == 0 && (!Hero.IsValid() || !wantsAttention) )
		{
			Hero = null;
			hurtByOwner = false;
			if ( ActiveSchedule is CompanionSchedule ) EndCurrentSchedule();
		}
	}

	sealed class AskForAttentionSchedule : BaseSchedule
	{
		public override int Priority => SchedulePriorities.Ambient;
		protected override bool ShouldCancel() => !((MountedPawn)Npc).wantsAttention || !IsLiveTarget( ((MountedPawn)Npc).Hero );

		protected override void OnStart()
		{
			var dog = (MountedPawn)Npc;
			dog.Animation.SetLookTarget( dog.Hero );
			do
			{
				AddTask( new WaitTask( Game.Random.Float() ) );
				AddTask( new PlayTask( "bark", dog.BarkDuration ) );
			}
			while ( Game.Random.Float() < 0.5f );
		}

		protected override void OnEnd()
		{
			var dog = (MountedPawn)Npc;
			dog.wantsAttention = false;
			if ( dog.affection == 0 ) dog.Hero = null;
			Npc.Animation.ClearLookTarget();
		}
	}

	sealed class CompanionSchedule : BaseSchedule
	{
		const float NearHero = 450 * Units.InchesPerUnit;
		bool restingHurt;

		protected override bool ShouldCancel()
		{
			var dog = (MountedPawn)Npc;
			return restingHurt && ((!dog.hurtByOwner && dog.Health >= dog.MaxHealth) || !dog.Hero.IsValid() || dog.WorldPosition.DistanceSquared( dog.Hero.WorldPosition ) >= NearHero * NearHero);
		}

		public override int Priority => SchedulePriorities.Ambient;
		protected override void OnStart()
		{
			var dog = (MountedPawn)Npc;
			if ( dog.WorldPosition.DistanceSquared( dog.Hero.WorldPosition ) < NearHero * NearHero )
			{
				restingHurt = dog.hurtByOwner || (dog.Health < dog.MaxHealth && dog.HurtIdleDuration > 0 && Game.Random.Float() < 0.4f);
				if ( restingHurt )
				{
					dog.Animation.SetLookTarget( dog.Hero );
					dog.PlayGesture( "limp" );
					if ( dog.Whimper is not null ) dog.PlayVoice( dog.Whimper, false );
				}
				AddTask( new WaitTask( restingHurt ? dog.HurtIdleDuration : 0.5f ) );
				return;
			}

			var speed = dog.excited || dog.affection > 20 ? dog.Movement.RunSpeed
				: dog.affection > 8 ? dog.TrotSpeed : dog.Movement.WalkSpeed;
			AddTask( new MoveToTask( dog.Hero, Game.Random.Float( 70, 470 ) * Units.InchesPerUnit ) { Speed = speed } );
		}
		protected override void OnEnd()
		{
			((MountedPawn)Npc).hurtByOwner = false;
			if ( !restingHurt ) return;
			restingHurt = false;
			((MountedPawn)Npc).PlayGesture( "gesture_end" );
			Npc.Animation.ClearLookTarget();
		}
	}
}
