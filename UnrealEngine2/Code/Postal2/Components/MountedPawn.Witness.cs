using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn : Component.IDamageable.IEvents
{
	[Property] public float WitnessRange { get; set; }
	[Property] public float DogAttackRange { get; set; }
	[Property] public string[] AttackAnimal { get; set; }
	[Property] public float SwitchWeaponFrequency { get; set; }
	[Property] public bool GunCrazy { get; set; }
	[Property] public byte ViolenceTolerance { get; set; }
	[Property] public float Patience { get; set; }
	[Property] public float Anger { get; set; }
	[Property] public float Reactivity { get; set; }
	[Property] public float Temper { get; set; }
	public record struct PoliceCommands( VoiceLine[] Freeze, VoiceLine[] DropWeapon, VoiceLine[] Disobeyed, VoiceLine[] PouringGas );
	[Property] public VoiceLine[] Disgusted { get; set; }
	[Property] public PoliceCommands Commands { get; set; }
	[Property] public float Courage { get; set; }
	[Property] public string[] Screams { get; set; }
	Stimulus? lastGunshot;
	GameObject lastThreat;
	TimeUntil calm;
	BaseSchedule observation;

	Component bodyFire;

	internal void ReactToBump( GameObject carrier )
	{
		if ( Health <= 0 || ActiveSchedule is not WanderSchedule || opponent.IsValid() || danger.IsValid() || !IsLiveTarget( carrier ) ) return;
		if ( carrier.GetComponent<PlayerController>().IsValid() )
		{
			if ( PlayerIsFriend && !PlayerIsEnemy ) return;
		}
		else if ( carrier.GetComponent<BaseNpc>() is not { } npc || npc is MountedPawn other
			&& (other.Authority || (Gang is { Length: > 0 } && Gang == other.Gang)) ) return;

		if ( HasUsableFirearm ) Confront( carrier );
		else FleeFromThreat( carrier );
	}

	bool ConcernedAboutWeapon( Weapons.Weapon weapon ) => weapon is not null
		&& (weapon.Threat.Rank > ViolenceTolerance || (weapon.Violent && weapon.IsFiring));

	internal void NoticeDrawnWeapon( PlayerController player, Weapons.Weapon weapon )
	{
		var threat = weapon.Threat;
		if ( Health <= 0 || Stationary || Animal || (!Police && (Authority || SafeDistance <= 0)) || PlayerIsFriend
			|| observation is not null ) return;
		bool concerning = Police ? threat.Rank > ViolenceTolerance || weapon is Weapons.GasCan or Weapons.CowHeadWeapon
			: ConcernedAboutWeapon( weapon );
		if ( !concerning && (Police || !threat.Gross) ) return;
		if ( ActiveSchedule is not WanderSchedule && !(Police && ActiveSchedule is InvestigateSchedule)
			&& !(ActiveSchedule is WatchThreatSchedule && threat.Rank > ViolenceTolerance) ) return;
		var rangeSquared = threat.RecognitionDistance * threat.RecognitionDistance;
		var distanceSquared = WorldPosition.DistanceSquared( player.WorldPosition );
		if ( distanceSquared >= rangeSquared * (Police ? 4 : 1) ) return;
		var offset = (WorldPosition - player.WorldPosition).WithZ( 0 );
		var distance = offset.Length;
		var forward = player.EyeTransform.Rotation.Forward.WithZ( 0 ).Normal;
		if ( distance < 1 || forward.Dot( offset.Normal ) <= -0.7f || !CanWitness( player.GameObject ) ) return;
		if ( Police )
		{
			if ( distanceSquared >= rangeSquared )
			{
				var inspect = GetSchedule<IdentifyWeaponSchedule>();
				inspect.Weapon = weapon;
				observation = inspect;
			}
			else if ( FarFirearm is null ) return;
			else if ( weapon is Weapons.CowHeadWeapon head )
			{
				var watch = GetSchedule<WatchCowHeadSchedule>();
				watch.Head = head;
				observation = watch;
			}
			else
			{
				if ( threat.Rank < 3 && weapon is not Weapons.GasCan ) return;
				var warn = GetSchedule<PoliceWarningSchedule>();
				warn.Weapon = weapon;
				observation = warn;
			}
			EndCurrentSchedule();
			return;
		}

		if ( threat.Gross && Game.Random.Float() < 0.25f )
		{
			var watch = GetSchedule<DisgustSchedule>();
			watch.Player = player.GameObject;
			observation = watch;
			EndCurrentSchedule();
			return;
		}
		if ( !concerning ) return;
		if ( HasUsableFirearm && Game.Random.Float() < Courage )
		{
			if ( threat.Rank > ViolenceTolerance ) Confront( player.GameObject );
			else
			{
				var watch = GetSchedule<WatchThreatSchedule>();
				watch.Weapon = weapon;
				observation = watch;
				EndCurrentSchedule();
			}
			return;
		}

		var safeRange = SafeDistance * (0.3f * threat.Rank);
		if ( distance >= safeRange - 70 * Units.InchesPerUnit ) return;
		if ( GiveSpace( player, offset, distance, safeRange ) is not { } schedule ) return;
		observation = schedule;
		EndCurrentSchedule();
	}

	GiveSpaceSchedule GiveSpace( PlayerController player, Vector3 offset, float distance, float safeRange )
	{
		var side = Vector3.Cross( Vector3.Up, offset.Normal );
		if ( side.Dot( player.EyeTransform.Rotation.Forward ) > 0 ) side = -side;
		if ( Movement.ProjectPoint( WorldPosition + side * ((safeRange - distance) * 0.5f) ) is not { } point ) return null;
		var shy = GetSchedule<GiveSpaceSchedule>();
		shy.Destination = point;
		shy.Player = player.GameObject;
		shy.Run = distance < safeRange * 0.3f || Game.Random.Float() > Patience;
		return shy;
	}

	sealed class DisgustSchedule : BaseSchedule
	{
		public GameObject Player;
		public override int Priority => SchedulePriorities.Alert;
		protected override void OnStart()
		{
			var pawn = (MountedPawn)Npc;
			Npc.Animation.SetLookTarget( Player );
			AddTask( new WaitTask( 2 - pawn.Reactivity ) );
			if ( pawn.Disgusted is { Length: > 0 } lines )
				AddTask( new SurprisedLineTask( Player, Game.Random.FromArray( lines ) ) );
		}
		protected override void OnEnd() => Npc.Animation.ClearLookTarget();
	}

	sealed class WatchThreatSchedule : BaseSchedule
	{
		public Weapons.Weapon Weapon;
		public override int Priority => SchedulePriorities.Alert;

		protected override void OnStart()
		{
			if ( !Weapon.IsValid() || Weapon.Holder is not PlayerController player ) return;
			var pawn = (MountedPawn)Npc;
			if ( pawn.GunCrazy || Game.Random.Float() < pawn.SwitchWeaponFrequency )
			{
				if ( pawn.FarFirearm is { } path ) pawn.EquipFirearm( path );
				else if ( pawn.CarriedFirearm() is { } carried ) pawn.inventory.Switch( carried );
			}
			Npc.Animation.SetLookTarget( player.GameObject );
			AddTask( new WatchThreatTask( player, Weapon.Threat.Rank ) );
		}

		protected override void OnEnd() => Npc.Animation.ClearLookTarget();

		sealed class WatchThreatTask( PlayerController player, int rank ) : BaseTask
		{
			readonly float interval = Game.Random.Float( 0, 0.5f ) + 0.1f - rank / 10f;
			readonly int patience = Game.Random.Int( 0, 12 ) + rank + 5;
			TimeUntil nextCheck;
			int missed;

			protected override TaskResult OnUpdate()
			{
				if ( !player.IsValid() || !IsLiveTarget( player.GameObject ) ) return TaskResult.Success;
				if ( nextCheck > 0 ) return TaskResult.Running;
				nextCheck = interval;
				var held = player.GetComponent<BaseInventoryComponent>()?.ActiveItem;
				if ( held is Weapons.Weapon { Violent: true } && ((MountedPawn)Npc).HasLineOfSight( player.GameObject ) )
					missed = 0;
				else if ( ++missed > patience ) return TaskResult.Success;
				return TaskResult.Running;
			}
		}
	}

	sealed class WatchCowHeadSchedule : BaseSchedule
	{
		public Weapons.CowHeadWeapon Head;
		public override int Priority => SchedulePriorities.Alert;
		protected override bool ShouldCancel() => !Head.IsValid() || !Head.IsActive || Head.Holder is not PlayerController;
		protected override void OnStart()
		{
			if ( ShouldCancel() ) return;
			var player = (PlayerController)Head.Holder;
			Npc.Animation.SetLookTarget( player.GameObject );
			AddTask( new WatchHeadTask( player, Head ) );
		}
		protected override void OnEnd() => Npc.Animation.ClearLookTarget();

		sealed class WatchHeadTask( PlayerController player, Weapons.CowHeadWeapon head ) : BaseTask
		{
			TimeUntil nextCheck;
			bool aimed;
			protected override void OnStart() => nextCheck = 2 - ((MountedPawn)Npc).Reactivity;
			protected override TaskResult OnUpdate()
			{
				if ( nextCheck > 0 ) return TaskResult.Running;
				var pawn = (MountedPawn)Npc;
				nextCheck = 2 - pawn.Reactivity;
				if ( !pawn.HasLineOfSight( player.GameObject ) ) return TaskResult.Success;
				if ( head.IsThrowing )
				{
					var warn = pawn.GetSchedule<PoliceWarningSchedule>();
					warn.Weapon = head;
					pawn.observation = warn;
					return TaskResult.Success;
				}
				var offset = pawn.WorldPosition - player.WorldPosition;
				bool pointed = offset.Length < 200 * Units.InchesPerUnit && player.EyeTransform.Rotation.Forward.Dot( offset.Normal ) > 0.995f;
				if ( pointed && !aimed && pawn.Disgusted is { Length: > 0 } lines )
				{
					var line = Game.Random.FromArray( lines );
					pawn.PlayVoice( line.Path, false, interrupt: true );
					nextCheck += line.Duration;
				}
				aimed = pointed;
				return TaskResult.Running;
			}
		}
	}

	sealed class PoliceWarningSchedule : BaseSchedule
	{
		public Weapons.Weapon Weapon;
		MountedPawn leader;
		public override int Priority => SchedulePriorities.Alert;
		protected override bool ShouldCancel() => !Weapon.IsValid() || !Weapon.IsActive || Weapon.Holder is not PlayerController;
		protected override void OnStart()
		{
			if ( ShouldCancel() ) return;
			var pawn = (MountedPawn)Npc;
			var player = (PlayerController)Weapon.Holder;
			Npc.Animation.SetLookTarget( player.GameObject );
			leader = pawn;
			foreach ( var obj in pawn.Scene.FindInPhysics( new Sphere( pawn.WorldPosition, 2048 * Units.InchesPerUnit ) ) )
			{
				var other = obj.GetComponent<MountedPawn>();
				if ( other == pawn || other?.ActiveSchedule is not PoliceWarningSchedule warning || warning.leader != other
					|| warning.Weapon != Weapon || !pawn.HasLineOfSight( other.GameObject ) ) continue;
				leader = other;
				break;
			}
			AddTask( new OrderTask( this, player ) );
		}
		protected override void OnEnd()
		{
			leader = null;
			Npc.Animation.ClearLookTarget();
		}

		sealed class OrderTask( PoliceWarningSchedule warning, PlayerController player ) : BaseTask
		{
			TimeUntil nextOrder;
			bool? askedToFreeze;
			bool noticedGas;
			Stimulus? initialNoise;
			Vector3 lastSeen;
			protected override void OnStart()
			{
				initialNoise = Npc.Senses.Disturbance;
				if ( warning.Weapon is Weapons.GasCan ) nextOrder = 2 - ((MountedPawn)Npc).Reactivity;
				lastSeen = player.WorldPosition;
			}
			protected override TaskResult OnUpdate()
			{
				var pawn = (MountedPawn)Npc;
				var shot = pawn.Senses.Disturbance;
				bool leaderEngaged = warning.leader.IsValid() && warning.leader != pawn && warning.leader.opponent == player.GameObject;
				if ( shot is { Kind: StimulusKinds.Gunshot } && shot != initialNoise
					&& (shot.Value.Source == player.GameObject || (leaderEngaged && shot.Value.Source == warning.leader.GameObject)) )
				{
					pawn.lastGunshot = shot;
					pawn.Confront( player.GameObject );
					return TaskResult.Success;
				}
				if ( warning.leader != pawn )
					return leaderEngaged || warning.leader.IsValid() && warning.leader.ActiveSchedule is PoliceWarningSchedule other
						&& other.leader == warning.leader && other.Weapon == warning.Weapon ? TaskResult.Running : TaskResult.Success;
				if ( nextOrder > 0 ) return TaskResult.Running;
				if ( !pawn.HasLineOfSight( player.GameObject ) )
				{
					pawn.observation = pawn.Investigate( lastSeen, pawn.Movement.RunSpeed );
					return TaskResult.Success;
				}
				lastSeen = player.WorldPosition;
				if ( warning.Weapon is Weapons.GasCan can && !noticedGas )
				{
					nextOrder = 2 - pawn.Reactivity;
					if ( !can.IsPouring ) return TaskResult.Running;
					noticedGas = true;
					if ( pawn.Commands.PouringGas is { Length: > 0 } linesAboutGas )
					{
						var warningLine = Game.Random.FromArray( linesAboutGas );
						pawn.PlayVoice( warningLine.Path, false, interrupt: true );
						nextOrder = warningLine.Duration;
					}
					return TaskResult.Running;
				}
				if ( askedToFreeze.HasValue && warning.Weapon is Weapons.GasCan { IsPouring: true } )
				{
					pawn.Confront( player.GameObject );
					return TaskResult.Success;
				}
				bool moving = player.WishVelocity.WithZ( 0 ).LengthSquared > 0;
				if ( askedToFreeze == false && pawn.Anger > Game.Random.Float() )
				{
					if ( pawn.Commands.Disobeyed is { Length: > 0 } replies )
						pawn.PlayVoice( Game.Random.FromArray( replies ).Path, false, interrupt: true );
					pawn.Confront( player.GameObject );
					return TaskResult.Success;
				}
				if ( askedToFreeze == moving ) pawn.Anger = System.MathF.Min( 1, pawn.Anger + pawn.Temper );
				askedToFreeze = moving;
				var lines = moving ? pawn.Commands.Freeze : pawn.Commands.DropWeapon;
				if ( lines is not { Length: > 0 } ) return TaskResult.Success;
				var line = Game.Random.FromArray( lines );
				pawn.PlayVoice( line.Path, false, interrupt: true );
				nextOrder = line.Duration + pawn.Patience * (moving ? 2 : 4) + 0.1f;
				return TaskResult.Running;
			}
		}
	}

	sealed class IdentifyWeaponSchedule : BaseSchedule
	{
		public Weapons.Weapon Weapon;
		public override int Priority => SchedulePriorities.Alert;
		protected override bool ShouldCancel() => !Weapon.IsValid() || !Weapon.IsActive || Weapon.Holder is not PlayerController player
			|| Npc.WorldPosition.DistanceSquared( player.WorldPosition ) < Weapon.Threat.RecognitionDistance * Weapon.Threat.RecognitionDistance;
		protected override void OnStart()
		{
			if ( ShouldCancel() ) return;
			var player = (PlayerController)Weapon.Holder;
			Npc.Animation.SetLookTarget( player.GameObject );
			AddTask( new WatchTask( player, this ) );
		}
		protected override void OnEnd() => Npc.Animation.ClearLookTarget();

		sealed class WatchTask( PlayerController player, IdentifyWeaponSchedule schedule ) : BaseTask
		{
			TimeUntil check;
			protected override void OnStart() => check = 2;
			protected override TaskResult OnUpdate()
			{
				if ( check > 0 ) return TaskResult.Running;
				var pawn = (MountedPawn)Npc;
				if ( !pawn.HasLineOfSight( player.GameObject ) ) return TaskResult.Success;
				if ( Game.Random.Float() < pawn.Curiosity )
				{
					schedule.AddTask( new MoveToTask( player.GameObject ) { Speed = pawn.Movement.WalkSpeed } );
					return TaskResult.Success;
				}
				check = 2;
				return TaskResult.Running;
			}
		}
	}

	sealed class GiveSpaceSchedule : BaseSchedule
	{
		public Vector3 Destination;
		public GameObject Player;
		public bool Run;
		public override int Priority => SchedulePriorities.Alert;
		protected override void OnStart()
		{
			AddTask( new MoveToTask( Destination ) { Speed = Run ? Npc.Movement.RunSpeed : Npc.Movement.WalkSpeed, FaceTarget = Run ? null : Player } );
			AddTask( new LookAtTask( Player ) );
		}
		protected override void OnEnd() => Npc.Animation.ClearLookTarget();
	}

	BaseSchedule WitnessReaction()
	{
		if ( bodyFire.IsValid() )
		{
			var watch = GetSchedule<WatchFireSchedule>();
			watch.Fire = bodyFire;
			return watch;
		}
		if ( observation is { } pending )
		{
			observation = null;
			return pending;
		}
		if ( (WitnessRange <= 0 && Cat is not { HearsDanger: true }) || Senses?.Disturbance is not { Kind: StimulusKinds.Gunshot } shot || shot == lastGunshot ) return null;
		lastGunshot = shot;
		if ( calm > 0 || (ActiveSchedule?.Priority >= SchedulePriorities.Alert && ActiveSchedule is not WatchPersonSchedule) ) return null;
		if ( Cat is { HearsDanger: true } )
		{
			var escape = GetSchedule<EscapeSchedule>();
			escape.NoisePosition = shot.Position;
			escape.Distance = WorldPosition.Distance( shot.Position ) + Senses.SightRange;
			return escape;
		}
		if ( BiteDamage > 0 )
		{
			if ( ActiveSchedule is FetchSchedule { Carrying: true } || !IsLiveTarget( shot.Source ) ) return null;
			var shooter = shot.Source.GetComponent<BaseNpc>();
			if ( affection > 0 && shot.Source == Hero && shooter?.ActiveSchedule is CombatEngageSchedule ownerFight && IsLiveTarget( ownerFight.Target ) )
			{
				quarry = ownerFight.Target;
				return GetSchedule<DogAttackSchedule>();
			}
			bool defending = affection > 0 && Hero.IsValid() && shooter?.ActiveSchedule is CombatEngageSchedule fight && fight.Target == Hero;
			if ( defending || GunCrazy || HatesGang( shot.Source ) )
			{
				quarry = shot.Source;
				return GetSchedule<DogAttackSchedule>();
			}
			return ActiveSchedule is WatchPersonSchedule ? null : WatchPerson( shot.Source, alerted: true );
		}
		return Police ? Investigate( shot.Position ) : Watch( shot.Position );
	}

	InvestigateSchedule Investigate( Vector3 point, float? speed = null )
	{
		var investigate = GetSchedule<InvestigateSchedule>();
		investigate.TargetPosition = point;
		investigate.Speed = speed;
		return investigate;
	}

	WatchNoiseSchedule Watch( Vector3 point, GameObject interest = null )
	{
		var watch = GetSchedule<WatchNoiseSchedule>();
		watch.Position = point;
		watch.Interest = interest;
		watch.Response = interest.IsValid() && Surprised is { Length: > 0 } ? Game.Random.FromArray( Surprised ) : default;
		return watch;
	}

	sealed class WatchNoiseSchedule : BaseSchedule
	{
		public Vector3 Position { get; set; }
		public GameObject Interest { get; set; }
		public VoiceLine Response { get; set; }
		public override int Priority => SchedulePriorities.Alert;
		protected override void OnStart()
		{
			if ( Interest.IsValid() )
			{
				Npc.Animation.SetLookTarget( Position );
				AddTask( new WaitTask( Game.Random.Float() ) );
				AddTask( new SurprisedLineTask( Interest, Response ) );
			}
			else AddTask( new LookAtTask( Position ) );
			AddTask( new WaitTask( 1f ) );
		}
		protected override void OnEnd() => Npc.Animation.ClearLookTarget();
	}

	sealed class SurprisedLineTask( GameObject interest, VoiceLine line ) : WaitTask( line.Duration )
	{
		protected override void OnStart()
		{
			base.OnStart();
			if ( interest.IsValid() ) Npc.Animation.SetLookTarget( interest );
			if ( line.Path is not null ) ((MountedPawn)Npc).PlayVoice( line.Path, false );
		}
	}

	sealed class WatchFireSchedule : BaseSchedule
	{
		public Component Fire { get; set; }
		public override int Priority => SchedulePriorities.Alert;
		protected override void OnStart()
		{
			Npc.Animation.SetLookTarget( Fire.GameObject.Root );
			AddTask( new WatchTask( Fire ) );
		}
		protected override void OnEnd()
		{
			((MountedPawn)Npc).bodyFire = null;
			Npc.Animation.ClearLookTarget();
		}

		sealed class WatchTask( Component fire ) : BaseTask
		{
			TimeUntil nextSightCheck;
			protected override TaskResult OnUpdate()
			{
				if ( !fire.IsValid() || !fire.Active ) return TaskResult.Success;
				if ( nextSightCheck > 0 ) return TaskResult.Running;
				nextSightCheck = 0.25f;
				var pawn = (MountedPawn)Npc;
				var actor = fire.GameObject.Root;
				return IsLiveTarget( actor ) && pawn.WorldPosition.DistanceSquared( actor.WorldPosition ) <= pawn.WitnessRange * pawn.WitnessRange
					&& pawn.CanWitness( actor ) ? TaskResult.Running : TaskResult.Success;
			}
		}
	}

	void IDamageable.IEvents.OnDamaged( IDamageable.DamageEvent hit )
	{
		var victim = hit.Victim;
		var attacker = hit.Instigator;
		if ( !Networking.IsHost || Health <= 0 || WitnessRange <= 0 || hit.AcceptedDamage <= 0
			|| victim == GameObject || !victim.IsValid()
			|| opponent.IsValid() ) return;
		if ( !victim.GetComponent<BaseNpc>().IsValid() && !victim.GetComponent<PlayerController>().IsValid() ) return;
		if ( hit.DamageInfo.Tags.Has( "burn" ) && !Police && BiteDamage <= 0 && !bodyFire.IsValid()
			&& !(ActiveSchedule?.Priority >= SchedulePriorities.Alert) && !danger.IsValid()
			&& WorldPosition.DistanceSquared( victim.WorldPosition ) <= WitnessRange * WitnessRange
			&& (victim.GetComponentInChildren<FireDamage>() as Component ?? victim.GetComponentInChildren<BodyFire>()) is { Active: true } fire && CanWitness( victim ) )
		{
			EndCurrentSchedule();
			bodyFire = fire;
			return;
		}
		if ( attacker == GameObject || victim == attacker || !attacker.IsValid() || (calm > 0 && lastThreat == attacker) ) return;
		var actor = attacker.GetComponent<BaseNpc>();
		if ( !actor.IsValid() && !attacker.GetComponent<PlayerController>().IsValid() ) return;
		if ( DogAttackRange > 0 && actor is MountedPawn { BiteDamage: > 0 } dog && hit.DamageInfo.Tags.Has( "slash" )
			&& dog.ActiveSchedule is DogAttackSchedule attack && attack.Target == victim )
		{
			if ( WorldPosition.DistanceSquared( dog.WorldPosition ) > DogAttackRange * DogAttackRange ) return;
			if ( !Police && PlayerIsFriend && dog.Hero.IsValid() && dog.Hero.GetComponent<PlayerController>().IsValid() )
				observation = Watch( dog.WorldPosition );
			else if ( HasUsableFirearm )
			{
				opponent = attacker;
				Vocalize( AttackAnimal );
			}
			else
				danger = attacker;

			lastThreat = attacker;
			calm = 3f;
			EndCurrentSchedule();
			return;
		}
		if ( WorldPosition.DistanceSquared( victim.WorldPosition ) > WitnessRange * WitnessRange ) return;
		if ( BiteDamage > 0 && affection > 0 && actor is MountedPawn bitingDog
			&& bitingDog.ActiveSchedule is DogAttackSchedule bite && bite.Target == victim && hit.DamageInfo.Tags.Has( "slash" ) )
		{
			if ( victim == Hero ) HelpCompanion( attacker, defending: true );
			else if ( bitingDog.Hero == Hero ) HelpCompanion( victim, defending: false );
			return;
		}
		if ( actor is MountedPawn other && ((Gang is { Length: > 0 } && Gang == other.Gang) || (Police && (other.Authority || other.FriendOfAuthority))) ) return;
		bool shot = hit.DamageInfo.Tags.Has( "bullet" ) || hit.DamageInfo.Tags.Has( "buckshot" );
		if ( !shot )
		{
			var weapon = hit.DamageInfo.Weapon?.GetComponent<BaseCombatWeapon>();
			if ( !weapon.IsValid() || weapon is Weapons.Weapon { Violent: false } ) return;
		}

		if ( BiteDamage > 0 )
		{
			if ( victim == Hero ) HelpCompanion( attacker, defending: true );
			else if ( attacker == Hero ) HelpCompanion( victim, defending: false );
			return;
		}
		bool friend = !Police && PlayerIsFriend && attacker.GetComponent<PlayerController>().IsValid();
		if ( !(friend && shot) && (!CanWitness( victim ) || !CanWitness( attacker )) ) return;
		lastThreat = attacker;
		calm = 3f;
		if ( friend )
			observation = HasLineOfSight( attacker ) ? Watch( victim.WorldPosition, attacker ) : Investigate( attacker.WorldPosition, Movement.RunSpeed );
		else if ( HasUsableFirearm && Health >= FleeBelowHealth && (Police || Game.Random.Float() < Courage) )
		{
			bool helpingGang = Gang is { Length: > 0 } && victim.GetComponent<MountedPawn>()?.Gang == Gang;
			if ( Police || GunCrazy || helpingGang || attacker.GetComponent<PlayerController>().IsValid() )
				opponent = attacker;
			else
				observation = Watch( attacker.WorldPosition );
		}
		else if ( SafeDistance > 0 )
		{
			danger = attacker;
			Vocalize( Screams );
		}
		else return;
		EndCurrentSchedule();
	}

	bool CanWitness( GameObject actor )
	{
		var delta = (actor.WorldPosition - WorldPosition).WithZ( 0 );
		if ( delta.LengthSquared > 1 && Vector3.GetAngle( WorldRotation.Forward.WithZ( 0 ), delta ) > Senses.FieldOfView * 0.5f ) return false;
		return HasLineOfSight( actor );
	}

	bool HasLineOfSight( GameObject actor )
	{
		var point = actor.GetComponent<BaseNpc>()?.EyePosition ?? actor.GetComponent<PlayerController>()?.EyeTransform.Position ?? actor.GetBounds().Center;
		var trace = Scene.Trace.Ray( EyePosition, point ).IgnoreGameObjectHierarchy( GameObject )
			.IgnoreGameObjectHierarchy( actor ).WithoutTags( "trigger" ).Run();
		return !trace.Hit;
	}
}
