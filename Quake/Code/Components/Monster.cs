using Sandbox.Animation;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace Quake;

public abstract partial class Monster : BaseCombatNpc, BaseCombatWeapon.IEvents
{
	[Property] public Graph Idle { get; set; }
	[Property] public Graph Walk { get; set; }
	[Sync( SyncFlags.FromHost )] private bool Patrolling { get; set; }
	protected bool IsTravelling => Patrolling || Movement?.IsMoving == true;
	internal bool HasPatrolOrEnemy => PatrolCorner.IsValid() || ActiveSchedule is CombatEngageSchedule || awakenedBy.IsValid();
	protected Graph TravelGraph => Patrolling ? Walk ?? Run : Run;
	[Property] public Graph Run { get; set; }
	[Property] public Graph Death { get; set; }
	[Property] public Graph DeathC { get; set; }
	[Property] public string Backpack { get; set; }
	[Property] public string DeathReplacement { get; set; }
	[Property] public string[] Gibs { get; set; }
	[Property] public string DeathSound { get; set; }
	[Property] public string GibSound { get; set; }
	[Property] public Doo OnKilled { get; set; }
	[Property] public Mods.Mg3.HealthRelay[] HealthRelays { get; set; }
	[Property] public LevelTransition Level { get; set; }
	protected bool CanDamage( GameObject target ) =>
		DamageRules.CanDamage( this, WorldPosition + Vector3.Up * 24, target, Level.IsValid() && Level.CopperDamageTraces );

	public virtual void OnWeaponEvent( BaseCombatWeapon weapon, string name )
	{
		if ( Networking.IsHost && name == MonsterAttack.Windup && weapon == Weapon && weapon.Holder == this )
			BeginWeaponAttack();
	}

	protected virtual void BeginWeaponAttack() { }

	protected abstract float GibThreshold { get; }
	public override Relationship GetRelationship( GameObject other )
	{
		var relationship = base.GetRelationship( other );
		if ( relationship.Disposition == Disposition.Hostile && other.GetComponent<RingOfShadows>() is { Effective: true }
			&& !(ActiveSchedule is Sandbox.Npcs.Schedules.CombatEngageSchedule fight && fight.Target == other) )
			return new( Disposition.Neutral );
		return relationship;
	}

	private GameObject awakenedBy;

	public void Wake( GameObject user )
	{
		if ( !Networking.IsHost || Health <= 0 || ActiveSchedule is CombatEngageSchedule || awakenedBy.IsValid() ) return;
		if ( !user.IsValid() || user.GetComponentInParent<PlayerController>() is not { } player
			|| GetDisposition( player.GameObject ) != Disposition.Hostile
			|| player.GetComponent<RingOfShadows>() is { Effective: true } ) return;
		awakenedBy = player.GameObject;
		EndCurrentSchedule();
	}

	protected override BaseSchedule SelectSchedule()
	{
		var target = awakenedBy;
		awakenedBy = null;
		if ( target.IsValid() && Weapon.IsValid() && Weapon.IsActive && Weapon.Holder == this )
		{
			var fight = GetSchedule<CombatEngageSchedule>();
			fight.Target = target;
			fight.Weapon = Weapon;
			if ( Movement.IsValid() ) fight.EngageSpeed = Movement.RunSpeed;
			return fight;
		}
		var schedule = base.SelectSchedule();
		if ( schedule is CombatIdleSchedule idle ) return SelectPatrol( idle );
		return schedule;
	}

	[Property] public string MapTarget { get; set; }
	private float healthBeforeHit;
	private float deathHealth;

	protected override void OnDamaging( IDamageable.DamageEvent hit )
	{
		base.OnDamaging( hit );
		healthBeforeHit = Health;
	}

	protected TimeUntil NextPain { get; set; }

	protected virtual void OnPain( float damage ) { }

	protected sealed override void OnDamaged( IDamageable.DamageEvent hit )
	{
		base.OnDamaged( hit );
		deathHealth = healthBeforeHit - hit.AcceptedDamage;
		if ( Networking.IsHost && hit.AcceptedDamage > 0 && HealthRelays is not null )
			foreach ( var relay in HealthRelays )
				if ( relay.IsValid() ) relay.Check( healthBeforeHit, MaxHealth, hit.Instigator );
		if ( Health <= 0 || hit.AcceptedDamage <= 0 ) return;
		OnPain( hit.AcceptedDamage );
		if ( Level.IsValid() && Level.Skill == Skill.Nightmare ) NextPain = 5;
	}

	protected override void OnDeath( IDamageable.DeathEvent death )
	{
		if ( Networking.IsHost )
		{
			if ( DeathReplacement is not null && PrefabFile.Load( DeathReplacement ) is { } prefab )
			{
				var actor = GameObject.Clone( prefab, WorldTransform );
				var successor = actor.GetComponent<Monster>();
				successor.Level = Level;
				successor.OnKilled = OnKilled;
				if ( successor is Zombie && successor.Weapon.IsValid() ) successor.Weapon.Npc = successor.Weapon.Npc with { MaxRange = 100 };
				if ( Networking.IsActive ) actor.NetworkSpawn();
			}
			else if ( Level.IsValid() ) Level.MonsterKilled();
		}
		var activator = ActiveSchedule is CombatEngageSchedule fight && fight.Target.IsValid() ? fight.Target : death.Instigator;
		RunDoo( OnKilled, c => c.SetArgument( "user", activator ) );
		base.OnDeath( death );
	}

	protected override GameObject CreateRagdoll()
	{
		if ( !Renderer.IsValid() ) return null;
		if ( DeathReplacement is not null || deathHealth < GibThreshold )
		{
			PlayVoice( GibSound );
			return ThrowGibs();
		}
		PlayVoice( DeathSound );
		var corpse = new GameObject( true, $"{DisplayName} corpse" ) { WorldTransform = Renderer.WorldTransform };
		var remains = corpse.AddComponent<MonsterCorpse>();
		remains.Health = deathHealth;
		remains.MapTarget = MapTarget;
		remains.Head = Gibs?.FirstOrDefault();
		var skin = corpse.AddComponent<SkinnedModelRenderer>();
		skin.Model = Renderer.Model;
		skin.UseAnimGraph = true;
		skin.Animation.Graph = DeathC.IsValid() && Game.Random.Float() < 0.5f ? DeathC : Death;
		ConfigureCorpse( corpse );
		if ( Networking.IsActive ) corpse.NetworkSpawn();
		if ( Backpack is not null ) _ = DropBackpack( corpse, Backpack, WorldPosition );
		return corpse;
	}

	protected virtual void ConfigureCorpse( GameObject corpse )
	{
		if ( GetComponent<BoxCollider>() is not { } liveHull ) return;
		corpse.Tags.Add( "nocollide_props" );
		var support = corpse.AddComponent<BoxCollider>();
		support.Scale = liveHull.Scale.WithZ( 2 );
		var center = liveHull.Center + Vector3.Up * (1 - liveHull.Scale.z * 0.5f);
		support.Center = corpse.WorldTransform.PointToLocal( liveHull.WorldTransform.PointToWorld( center ) );
		support.ColliderFlags |= ColliderFlags.IgnoreTraces;
		var body = corpse.AddComponent<Rigidbody>();
		body.Locking = new() { Pitch = true, Yaw = true, Roll = true };
		body.EnableImpactDamage = false;
		if ( GetComponent<Rigidbody>() is { } liveBody ) body.Velocity = liveBody.Velocity;
	}

	protected void SwordStep( GameObject target, int distance, bool sideStep = false )
	{
		if ( distance == 0 )
		{
			Movement?.Stop();
			return;
		}
		var destination = target.WorldPosition;
		if ( sideStep ) destination -= WorldRotation.Right * 30;
		Movement?.MoveTo( destination, sideStep ? 0 : 35, distance * 10, target );
	}

	protected void SwordStrike( GameObject target )
	{
		if ( WorldPosition.DistanceSquared( target.WorldPosition ) <= 60 * 60 )
			Hit( target, (Game.Random.Float() + Game.Random.Float() + Game.Random.Float()) * 3 );
	}

	internal void Hit( GameObject victim, float damage ) =>
		victim.GetComponentInParent<IDamageable>()?.OnDamage( new DamageInfo( damage, GameObject, GameObject )
			{ Origin = WorldPosition, Position = victim.WorldPosition, Tags = ["melee"] } );

	protected void PlayVoice( string path )
	{
		if ( path is not null ) MapAudio.Play( path, Renderer.IsValid() ? Renderer.WorldPosition : WorldPosition );
	}

	private static async Task DropBackpack( GameObject corpse, string path, Vector3 feet )
	{
		await GameTask.DelaySeconds( 0.2f );
		if ( !corpse.IsValid() || path is null || PrefabFile.Load( path ) is not { } prefab ) return;
		var pack = GameObject.Clone( prefab, new Transform( feet ) );
		PlayerBackpack.Toss( pack );
	}

	private GameObject ThrowGibs()
	{
		GameObject head = null;
		foreach ( var path in Gibs ?? [] )
		{
			if ( path is null || Model.Load( path ) is not { IsError: false } model ) continue;
			var part = Gib.Throw( model, Renderer.WorldTransform, deathHealth, NetworkMode.Object );
			if ( head.IsValid() ) part.AddComponent<TemporaryEffect>().DestroyAfterSeconds = Game.Random.Float( 10, 20 );
			head ??= part;
			if ( Networking.IsActive ) part.NetworkSpawn();
		}
		return head;
	}
}
