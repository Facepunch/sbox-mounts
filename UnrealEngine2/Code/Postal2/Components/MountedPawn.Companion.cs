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
	bool excited;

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
			excited = false;
			nextAffectionLoss = 10;
		}

		if ( affection == 0 )
		{
			Hero = null;
			hurtByOwner = false;
			if ( ActiveSchedule is CompanionSchedule ) EndCurrentSchedule();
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
