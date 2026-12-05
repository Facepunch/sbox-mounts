using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public bool AnswersQuestions { get; set; }
	[Property] public CatchableCat Cat { get; set; }
	[Property] public float CatScareSpeed { get; set; }
	[Property] public string[] CallCat { get; set; }
	[Property] public string[] HateCat { get; set; }

	internal void BumpedBy( BaseNpc npc )
	{
		var running = ActiveSchedule is EscapeSchedule;
		if ( npc is MountedPawn person )
		{
			if ( !running && Cat.FriendlyCalls )
			{
				if ( Game.Random.Float() < 0.16f ) person.Vocalize( person.CallCat );
			}
			else if ( (person.Police || person.Authority) && Game.Random.Float() < 0.16f )
				person.Vocalize( person.HateCat );
			else if ( Game.Random.Float() < (running ? 0.03f : 0.16f) )
				person.Vocalize( Game.Random.Float() < 0.5f ? person.CallCat : person.HateCat );
		}

		if ( running || danger.IsValid() ) return;
		danger = npc.GameObject;
		EndCurrentSchedule();
	}

	internal bool CanConverse => AnswersQuestions && !opponent.IsValid() && !danger.IsValid()
		&& !(ActiveSchedule?.Priority >= SchedulePriorities.Combat);

	[Property] public string Gang { get; set; }
	[Property] public float SafeDistance { get; set; }
	[Property] public float FriendlyDamageRemaining { get; set; }
	GameObject danger;
	const int BurningRun = -1;
	[Sync( SyncFlags.FromHost ), Change( nameof( OnScaredRunChanged ) )] int ScaredRun { get; set; }

	void OnScaredRunChanged( int before, int after )
	{
		if ( !Renderer.IsValid() ) return;
		var parameters = Renderer.Animation.Parameters;
		parameters.TrySet( "scared_run", after != 0 ? 1f : 0f );
		parameters.TrySet( "scared_style", after == BurningRun ? -1f : System.Math.Max( 0, after - 1 ) );
	}

	void NoticeAttacker( IDamageable.DamageEvent hit )
	{
		if ( (SafeDistance <= 0 && BiteDamage <= 0 && FarFirearm is null && !Cat.IsValid()) || Stationary ) return;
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
		if ( player.IsValid() && FriendlyDamageRemaining > 0 )
		{
			FriendlyDamageRemaining -= hit.AcceptedDamage;
			if ( FriendlyDamageRemaining > 0 ) return;
		}
		if ( pawn is MountedPawn other && !string.IsNullOrEmpty( Gang ) && Gang == other.Gang ) return;
		if ( Health >= FleeBelowHealth && HasUsableFirearm )
		{
			if ( (Police || Authority) && pawn is MountedPawn ally && (ally.Authority || ally.FriendOfAuthority) ) return;
			if ( Police && pawn is not MountedPawn { Animal: true } )
			{
				var weapon = hit.DamageInfo.Weapon?.GetComponent<BaseCombatWeapon>();
				bool threat = weapon is Weapons.Weapon postal ? postal.Violent : weapon.IsValid()
					|| hit.DamageInfo.Tags.Has( "bullet" ) || hit.DamageInfo.Tags.Has( "buckshot" );
				if ( !threat ) return;
			}
			if ( opponent == attacker ) return;
			opponent = attacker;
			EndCurrentSchedule();
			return;
		}
		if ( ActiveSchedule is EscapeSchedule escape && escape.Attacker == attacker ) return;
		if ( opponent is not null && inventory.IsValid() ) inventory.Switch( null, allowHolster: true );
		opponent = null;
		danger = attacker;
		EndCurrentSchedule();
	}

	protected override BaseSchedule SelectSchedule()
	{
		if ( PanickingOnFire ) return GetSchedule<RunOnFireSchedule>();
		if ( SelectStartleReaction() is { } reaction ) return reaction;
		if ( SelectGunfight() is { } gunfight ) return gunfight;
		if ( Cat.IsValid() && ActiveSchedule is not RestNearPersonSchedule && !danger.IsValid() && Senses.VisibleThreats.Count > 0 )
		{
			var runner = Senses.VisibleThreats[0];
			var escape = GetSchedule<EscapeSchedule>();
			escape.Attacker = runner;
			escape.Distance = Senses.SightRange;
			return escape;
		}
		if ( danger.IsValid() )
		{
			var escape = GetSchedule<EscapeSchedule>();
			escape.Attacker = danger;
			escape.Distance = BiteDamage > 0 ? (WorldPosition - danger.WorldPosition).WithZ( 0 ).Length + Game.Random.Float( 300, 600 ) * Units.InchesPerUnit : SafeDistance;
			if ( Cat.IsValid() ) escape.Distance = WorldPosition.Distance( danger.WorldPosition ) + Senses.SightRange;
			danger = null;
			return escape;
		}
		if ( insultedBy.IsValid() ) return GetSchedule<InsultSchedule>();
		if ( lookForTrouble ) return GetSchedule<LookForTroubleSchedule>();
		if ( WitnessReaction() is { } alert ) return alert;
		if ( RecognitionRange > 0 && ActiveSchedule is not RecognizePlayerSchedule && retryRecognition <= 0 && Senses?.FindBestTarget() is { } target && target.GetComponent<PlayerController>().IsValid() )
		{
			var recognize = GetSchedule<RecognizePlayerSchedule>();
			recognize.Player = target;
			return recognize;
		}
		if ( PlayerIsEnemy && SafeDistance > 0 && Senses?.FindNearestVisible( Disposition.Fearful )?.GetComponent<PlayerController>() is { } player
			&& !HasViolentWeapon )
		{
			var offset = (WorldPosition - player.WorldPosition).WithZ( 0 );
			var distance = offset.Length;
			if ( distance > SafeDistance - 70 * Units.InchesPerUnit ) distance = 256 * Units.InchesPerUnit;
			if ( GiveSpace( player, offset, distance, SafeDistance ) is { } shy ) return shy;
		}
		if ( hurtByOwner && Hero.IsValid() ) return GetSchedule<CompanionSchedule>();
		if ( fetchTarget.IsValid() && !fetchTarget.Inventory.IsValid() && (!IsLiveTarget( quarry ) || fetchTarget is FoodPickup && fetchPartner == quarry) )
			return GetSchedule<FetchSchedule>();
		if ( IsLiveTarget( quarry ) ) return GetSchedule<DogAttackSchedule>();
		if ( HateGangTag is { Length: > 0 } && Senses.FindBestTarget() is { } enemy && HatesGang( enemy ) )
		{
			quarry = enemy;
			return GetSchedule<DogAttackSchedule>();
		}
		if ( IsLiveTarget( watchTarget ) ) return WatchPerson( watchTarget );
		if ( readyForThrow.Partner.IsValid() ) return GetSchedule<ReadyForThrowSchedule>();
		if ( conversation.IsValid() && conversation.Speaker.IsValid() && conversation.Speaker.IsActive )
			return GetSchedule<ConversationSchedule>();
		if ( passerby.IsValid() ) return GetSchedule<GreetingSchedule>();
		if ( Hero.IsValid() && wantsAttention ) return GetSchedule<AskForAttentionSchedule>();
		if ( Hero.IsValid() && affection > 0 ) return GetSchedule<CompanionSchedule>();
		if ( kickBody.IsValid() ) return GetSchedule<KickBodySchedule>();
		if ( searchBody.IsValid() ) return GetSchedule<SearchBodySchedule>();
		if ( Cat is { Resting: true } ) return GetSchedule<RestNearPersonSchedule>();
		if ( catPartner.IsValid() ) return GetSchedule<InvestigateCatSchedule>();
		if ( ActiveSchedule is null && !Stationary && !Hero.IsValid() && RestDurations.Loop > 0 && Game.Random.Float() < 0.4f )
			return GetSchedule<IdleDogSchedule>();
		return Stationary ? GetSchedule<IdleSchedule>() : GetSchedule<WanderSchedule>();
	}

	internal bool CanCatchCat => !(ActiveSchedule?.Priority >= SchedulePriorities.Survival)
		|| ActiveSchedule is EscapeSchedule { Hissing: true };

	sealed class HissTask( EscapeSchedule escape, float duration ) : WaitTask( duration )
	{
		protected override void OnStart()
		{
			base.OnStart();
			escape.Hissing = true;
			((MountedPawn)Npc).PlayHiss();
		}

		protected override void OnEnd() => escape.Hissing = false;
	}

	sealed class EscapeSchedule : BaseSchedule
	{
		public GameObject Attacker { get; set; }
		public bool Hissing { get; set; }
		public Vector3? NoisePosition { get; set; }
		public float Distance { get; set; }
		public override int Priority => SchedulePriorities.Survival;
		public override bool Interruptible => false;
		protected override bool ShouldCancel() => !NoisePosition.HasValue && !IsLiveTarget( Attacker );

		protected override void OnEnd()
		{
			NoisePosition = null;
			((MountedPawn)Npc).ScaredRun = 0;
		}

		protected override void OnStart()
		{
			if ( Npc is MountedPawn { Cat: not null } cat )
			{
				if ( cat.hissBeforeEscape )
				{
					cat.hissBeforeEscape = false;
					AddTask( new HissTask( this, cat.Cat.HissDuration ) );
				}
				else cat.Vocalize( cat.HurtSounds );
			}
			var origin = NoisePosition ?? Attacker.WorldPosition;
			var offset = (GameObject.WorldPosition - origin).WithZ( 0 );
			float distance = Distance;
			if ( offset.Length >= distance ) return;
			var away = offset.Length > 0 ? offset.Normal : GameObject.WorldRotation.Forward;
			var point = GameObject.WorldPosition + away * (distance - offset.Length);
			if ( Npc.Movement.ProjectPoint( point ) is { } target )
			{
				var pawn = (MountedPawn)Npc;
				if ( pawn.Renderer.Animation.Parameters.TryGetFloat( "scared_run", out _ ) )
				{
					var threat = (origin - pawn.WorldPosition).Normal;
					pawn.ScaredRun = pawn.Animal || threat.Dot( pawn.WorldRotation.Forward ) < -0.5f ? 1 : Game.Random.Int( 2, 3 );
				}
				AddTask( new MoveToTask( target ) { Speed = Npc.Movement.RunSpeed } );
			}
		}
	}
}
