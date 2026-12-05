using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public int BiteDamage { get; set; }
	[Property] public float BiteDuration { get; set; }
	[Property] public string Whimper { get; set; }
	[Property] public string BiteSound { get; set; }
	[Property] public GameObject Hero { get; set; }
	GameObject quarry;

	Weapons.Weapon fetchTarget;

	internal static void NoticeDroppedWeapon( Weapons.Weapon weapon, GameObject thrower )
	{
		MountedPawn closest = null;
		float range = 2048 * Units.InchesPerUnit;
		foreach ( var dog in weapon.Scene.GetAllComponents<MountedPawn>() )
		{
			if ( dog.BiteDamage <= 0 || dog.Health <= 0 ) continue;
			var distance = dog.WorldPosition.Distance( weapon.WorldPosition );
			if ( distance >= range ) continue;
			closest = dog;
			range = distance;
		}
		if ( closest is null || closest.Hero.IsValid() && closest.Hero != thrower || closest.quarry.IsValid()
			|| closest.danger.IsValid() || closest.ActiveSchedule?.Priority >= SchedulePriorities.Combat ) return;
		closest.EndCurrentSchedule();
		closest.fetchTarget = weapon;
	}

	sealed class FetchSchedule : BaseSchedule
	{
		Weapons.Weapon target;
		public override int Priority => SchedulePriorities.Ambient;
		protected override bool ShouldCancel() => !target.IsValid() || target.Inventory.IsValid();

		protected override void OnStart()
		{
			var dog = (MountedPawn)Npc;
			target = dog.fetchTarget;
			dog.fetchTarget = null;
			AddTask( new MoveToTask( target.GameObject, dog.GetComponent<NavMeshAgent>().Radius ) { Speed = dog.Movement.RunSpeed } );
		}
	}

	void Retaliate( GameObject attacker )
	{
		bool retreat = attacker == Hero || Game.Random.Float() < 0.25f;
		if ( !retreat && (quarry == attacker || ActiveSchedule is DogAttackSchedule attack && attack.Target == attacker) ) return;
		EndCurrentSchedule();
		danger = retreat ? attacker : null;
		quarry = attacker == Hero ? null : attacker;
	}

	sealed class DogAttackSchedule : BaseSchedule
	{
		public GameObject Target { get; private set; }
		public override int Priority => SchedulePriorities.Combat;
		public override bool Interruptible => false;
		protected override bool ShouldCancel() => !IsLiveTarget( Target );

		protected override void OnStart()
		{
			var dog = (MountedPawn)Npc;
			Target = dog.quarry;
			dog.quarry = null;
			AddTask( new MoveToTask( Target, dog.GetComponent<NavMeshAgent>().Radius ) { Speed = dog.Movement.RunSpeed, FaceTarget = Target } );
			AddTask( new BiteTask( Target ) );
		}
	}

	sealed class BiteTask( GameObject target ) : BaseTask
	{
		bool hasBitten;
		TimeUntil nextBite;
		protected override TaskResult OnUpdate()
		{
			var dog = (MountedPawn)Npc;
			if ( nextBite > 0 ) return TaskResult.Running;
			if ( !dog.TryBite( target ) )
			{
				// Chase again if the victim moved out of reach during the animation.
				if ( hasBitten && IsLiveTarget( target ) )
					dog.quarry = target;
				return TaskResult.Failed;
			}
			hasBitten = true;
			nextBite = dog.BiteDuration;
			return TaskResult.Running;
		}
	}

	bool TryBite( GameObject victim )
	{
		if ( !IsLiveTarget( victim ) ) return false;
		var start = EyePosition;
		var collider = victim.GetComponentInChildren<Collider>();
		if ( !collider.IsValid() ) return false;
		var bounds = collider.GetWorldBounds();
		var aim = bounds.Center.WithZ( start.z.Clamp( bounds.Mins.z, bounds.Maxs.z ) );
		var reach = Renderer.Model.Bounds.Maxs.x * Renderer.WorldScale.x;
		var end = start + (aim - start).Normal * reach;
		var hit = Scene.Trace.Ray( start, end ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		if ( !hit.Hit || hit.GameObject.GetComponentInParent<IDamageable>() is not { } target || target != victim.GetComponentInChildren<IDamageable>() ) return false;
		PlayBite();
		var damage = new DamageInfo( BiteDamage, GameObject, GameObject ) { Position = hit.EndPosition };
		damage.Tags.Add( "slash" );
		target.OnDamage( damage );
		return true;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayBite()
	{
		Renderer.Animation.Parameters.TryTrigger( "bite" );
		if ( !Application.IsDedicatedServer && BiteSound is not null ) StartVoice( BiteSound, false );
	}
}
