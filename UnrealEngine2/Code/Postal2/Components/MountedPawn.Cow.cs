using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public float CowCalmDownChance { get; set; } = -1;
	[Property] public CowHeadWound CowHead { get; set; }
	float cowHeadDamage;
	bool CowHeadLost;
	int scaredCowRuns;
	[Property] public float MilkRemaining { get; set; }
	[Property] public bool DiesAfterMilked { get; set; }
	Weapons.Bucket milker;
	bool BeingMilked => milker.IsValid() && milker.IsActive && milker.ActiveCow == this;

	internal float DrawMilk( Weapons.Bucket bucket, float amount )
	{
		if ( BeingMilked && milker != bucket ) return 0;
		milker = bucket;
		if ( ActiveSchedule is WanderSchedule ) EndCurrentSchedule();
		float drawn = System.MathF.Min( MilkRemaining, amount );
		MilkRemaining -= drawn;
		if ( MilkRemaining == 0 && DiesAfterMilked )
			((IDamageable)this).OnDamage( new DamageInfo( Health, null, null ) );
		return drawn;
	}

	public sealed record GrazingSettings( float FeedChance, float StandChance, float FeedTime, float StandTime );
	[Property] public GrazingSettings Grazing { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( OnFeedingChanged ) )] bool Feeding { get; set; }

	void OnFeedingChanged( bool previous, bool feeding ) => Renderer?.Animation.Parameters.TrySet( "feed", feeding );

	GrazeSchedule ChooseGrazing()
	{
		if ( Game.Random.Float() < IdleChance ) Vocalize( IdleSounds, idle: true );
		bool stand = Game.Random.Float() < Grazing.StandChance;
		if ( !stand && Game.Random.Float() >= Grazing.FeedChance ) return null;
		var schedule = GetSchedule<GrazeSchedule>();
		schedule.StandFirst = stand;
		return schedule;
	}

	sealed class GrazeSchedule : BaseSchedule
	{
		public bool StandFirst { get; set; }
		public override int Priority => SchedulePriorities.Ambient;

		protected override void OnStart()
		{
			var cow = (MountedPawn)Npc;
			cow.Movement.Stop();
			if ( StandFirst )
			{
				if ( Game.Random.Float() < cow.IdleChance ) cow.Vocalize( cow.IdleSounds, idle: true );
				AddTask( new WaitTask( cow.Grazing.StandTime ) );
			}
			AddTask( new FeedTask() );
		}

		sealed class FeedTask : BaseTask
		{
			TimeUntil next;
			protected override void OnStart()
			{
				var cow = (MountedPawn)Npc;
				cow.Feeding = true;
				next = cow.Grazing.FeedTime;
			}

			protected override TaskResult OnUpdate()
			{
				if ( next > 0 ) return TaskResult.Running;
				var cow = (MountedPawn)Npc;
				if ( Game.Random.Float() >= cow.Grazing.FeedChance ) return TaskResult.Success;
				next = cow.Grazing.FeedTime;
				return TaskResult.Running;
			}

			protected override void OnEnd() => ((MountedPawn)Npc).Feeding = false;
		}
	}

	internal void StartleWhileWalking()
	{
		if ( ActiveSchedule is WanderSchedule && Movement.Status == MovementLayer.MovementStatus.Moving ) ScareCow();
	}

	void ScareCow()
	{
		if ( Health <= 0 || PanickingOnFire || ActiveSchedule is ScaredCowSchedule or BackKickSchedule or CowChargeSchedule ) return;
		scaredCowRuns = 2;
		EndCurrentSchedule();
	}

	internal void KickBehind( CowContact contact )
	{
		if ( Health <= 0 || ActiveSchedule is not (WanderSchedule or GrazeSchedule) || observation is not null ) return;
		EndCurrentSchedule();
		var kick = GetSchedule<BackKickSchedule>();
		kick.Contact = contact;
		observation = kick;
	}

	sealed class BackKickSchedule : BaseSchedule
	{
		public CowContact Contact { get; set; }
		public override int Priority => SchedulePriorities.Survival;
		public override bool Interruptible => false;

		protected override void OnStart()
		{
			var cow = (MountedPawn)Npc;
			cow.Movement.Stop();
			cow.PlayGesture( "backkick" );
			AddTask( new KickTask( Contact.Duration ) );
		}

		sealed class KickTask( float duration ) : WaitTask( duration )
		{
			protected override void OnEnd()
			{
				if ( Status == TaskResult.Success ) ((MountedPawn)Npc).scaredCowRuns = 1;
			}
		}
	}

	internal bool TryRunningBump( CowContact contact, GameObject actor, BaseNpc npc, Vector3 point )
	{
		var charge = ActiveSchedule as CowChargeSchedule;
		if ( charge is null && ActiveSchedule is not ScaredCowSchedule ) return false;
		if ( charge is not null && !LoweredHorns )
		{
			if ( npc.IsValid() || actor.GetComponent<PlayerController>().IsValid() ) charge.BumpedByPawn = true;
			return true;
		}
		if ( Health <= 0 || npc == this || npc is { Health: <= 0 } || SameGang( npc as MountedPawn )
			|| (!npc.IsValid() && !actor.GetComponent<PlayerController>().IsValid())
			|| actor.GetComponentInChildren<IDamageable>() is not { } target ) return true;

		var direction = (actor.WorldPosition - WorldPosition).WithZ( 0 ).Normal;
		if ( Vector3.Dot( WorldRotation.Forward, direction ) <= 0.8f
			&& (npc?.GetComponent<NavMeshAgent>()?.Radius ?? 0) <= 50 * Units.InchesPerUnit )
		{
			if ( npc is not MountedPawn { Animal: true } animal ) return true;
			animal.StartledByAnimal( this );
		}
		else
		{
			var impulse = GetVelocity( GameObject ).WithZ( 0 ) * (contact.Mass * (charge is null ? 0.01f : 0.013f));
			impulse.z = impulse.Length * Game.Random.Float( 0.5f, 0.8f );
			float amount = npc is MountedPawn { Animal: false, ResistsCharge: false } ? npc.Health : charge is null ? contact.RunDamage : CowCharge.Damage;
			ApplyAnimalImpact( actor, target, WorldPosition, point, impulse, amount );
		}
		Movement.Stop();
		if ( charge is not null )
		{
			charge.Hit = true;
			LoweredHorns = false;
			return true;
		}
		scaredCowRuns = 1;
		EndCurrentSchedule();
		return true;
	}

	void StartledByAnimal( MountedPawn animal )
	{
		if ( Stationary || PanickingOnFire || ActiveSchedule?.Priority >= SchedulePriorities.Survival ) return;
		if ( Cat.IsValid() )
		{
			danger = animal.GameObject;
			EndCurrentSchedule();
		}
		else if ( BiteDamage > 0 )
		{
			if ( ActiveSchedule is WatchPersonSchedule { Alerted: true, Staring: false } ) return;
			EndCurrentSchedule();
			if ( HatesGang( animal.GameObject ) ) quarry = animal.GameObject;
			else observation = WatchPerson( animal.GameObject, alerted: true );
		}
		else if ( CowCalmDownChance >= 0 ) ScareCow();
		else if ( Rearing is not null )
		{
			EndCurrentSchedule();
			observation = PrepareRearUp( null, Game.Random.Float() <= 0.5f ? Rearing.Gesture : "idle" );
		}
	}

	void StrikeBehind()
	{
		var back = -WorldRotation.Forward.WithZ( 0 );
		var origin = CollisionCenter + back * (0.8f * GetComponent<NavMeshAgent>( true ).Radius);
		var impulse = back.WithZ( 0.5f ) * (1000 * Units.InchesPerUnit);
		foreach ( var obj in Scene.FindInPhysics( new Sphere( origin, 180 * Units.InchesPerUnit ) ) )
		{
			if ( obj == GameObject || obj.GetComponent<IDamageable>() is not { } target ) continue;
			var point = obj.GetComponent<Collider>()?.GetWorldBounds().Center ?? obj.WorldPosition;
			if ( Scene.Trace.Ray( origin, point ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( obj ).IgnoreDynamic().WithoutTags( "trigger" ).Run().Hit ) continue;
			ApplyAnimalImpact( obj, target, origin, point, impulse );
		}
	}

	sealed class ScaredCowSchedule : AnimalRunSchedule
	{
		public override int Priority => SchedulePriorities.Survival;
		public override bool Interruptible => false;

		protected override void OnStart()
		{
			var cow = (MountedPawn)Npc;
			if ( cow.Scene.NavMesh.GetRandomPoint( cow.WorldPosition, 2048 * Units.InchesPerUnit ) is not { } point )
			{
				cow.scaredCowRuns = 0;
				return;
			}

			base.OnStart();
			// The first dash always leads to another. Later destinations give the cow a chance to settle.
			if ( cow.scaredCowRuns > 1 || Game.Random.Float() < cow.CowCalmDownChance ) cow.scaredCowRuns--;
			if ( Game.Random.Float() < 0.5f ) cow.Vocalize( cow.HurtSounds );
			AddTask( new MoveToTask( point, 70 * Units.InchesPerUnit ) { Speed = cow.Movement.RunSpeed } );
		}
	}
}
