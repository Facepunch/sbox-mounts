using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;
using System;
using System.Linq;
using UnrealEngine2.KillingFloor.Npcs;

namespace UnrealEngine2.KillingFloor.Components;

/// <summary>
/// A Killing Floor specimen. Hostile to players and their allies (the engine's <see cref="Factions.Monster"/> faction):
/// it hunts the best visible target, walks up to it and attacks with its KF melee animations and damage.
/// <see cref="Special"/> adds each type's trademark move, simplified from KF's UnrealScript (see <see cref="ZedSpecial"/>).
/// </summary>
[Title( "Killing Floor Zed" )]
[Category( "Killing Floor" )]
[Icon( "coronavirus" )]
public sealed partial class KfZed : KfNpc
{
	public override string Faction => Factions.Monster;

	[Property, Group( "Killing Floor" )] public ZedSpecial Special { get; set; }
	[Property, Group( "Combat" )] public float MeleeDamage { get; set; } = 10;
	/// <summary>How close (inches) the Zed gets before swinging.</summary>
	[Property, Group( "Combat" )] public float MeleeRange { get; set; } = 40;
	/// <summary>Seconds from the start of a swing until it lands.</summary>
	[Property, Group( "Combat" )] public float HitDelay { get; set; } = 0.4f;
	[Property, Group( "Combat" )] public float AttackInterval { get; set; } = 1.2f;
	/// <summary>
	/// Chance (0-1) that an attack is made on the move: it keeps chasing, and its graph plays the attack on the upper
	/// body only (<c>attack_move</c> or <c>bile_move</c>) so the legs keep walking. KF's values are in
	/// <c>NpcCatalog.MovingAttacks</c>: Scrake and Fleshpound always, the Gorefast's swings only while charging, and the
	/// Bloat's vomit.
	/// </summary>
	[Property, Group( "Combat" ), Range( 0, 1 )] public float MovingAttackChance { get; set; }
	/// <summary>Mount URL of a KF effect prefab played where it dies: the Bloat's <c>BileExplosion</c>.</summary>
	[Property, Group( "Effects" )] public string DeathEffect { get; set; }
	/// <summary>A projectile prefab for ranged specials (Husk fireballs, Patriarch rockets).</summary>
	[Property, Group( "Combat" )] public GameObject RangedProjectile { get; set; }
	[Property, Group( "Sounds" )] public SoundEvent MoanSound { get; set; }
	[Property, Group( "Sounds" )] public SoundEvent MeleeHitSound { get; set; }
	[Property, Group( "Sounds" )] public SoundEvent ChallengeSound { get; set; }

	/// <summary>
	/// How long each special's KF clip plays (seconds), by trigger name. The Zed stands still for that long, as KF's
	/// <c>bShotAnim</c> stops a pawn until its animation ends: the Fleshpound's rage, the Siren's scream, the Husk's
	/// fireball, the Patriarch's heal, rocket and minigun.
	/// </summary>
	[Property, Group( "Combat" )] public System.Collections.Generic.Dictionary<string, float> GestureLengths { get; set; } = new();

	[Sync( SyncFlags.FromHost )] public bool Enraged { get; private set; }
	/// <summary>A Gorefast running at its target (KF's <c>RunningState</c>).</summary>
	[Sync( SyncFlags.FromHost )] public bool Charging { get; private set; }
	/// <summary>Whether its last attack was made on the move, so the hunt keeps chasing instead of standing still.</summary>
	internal bool ActingOnTheMove { get; private set; }
	TimeUntil _nextMoan, _nextSpecial, _chargeCheck, _standUntil;

	/// <summary>Whether a standing special (<see cref="StandFor"/>) is still playing.</summary>
	internal bool StandingStill => !_standUntil;

	/// <summary>
	/// Plays a special that the Zed stands still for: stops it for the clip's length (plus <paramref name="extra"/>
	/// seconds, such as the Patriarch's minigun burst after its wind-up), then it carries on.
	/// </summary>
	void StandFor( string gesture, float extra = 0 )
	{
		PlayGesture( gesture );
		float length = (GestureLengths.TryGetValue( gesture, out var clip ) ? clip : 1) + extra;
		_standUntil = length;
		Movement?.Stop();
		(Movement as NavigationLayer)?.HoldMovement( length );
	}
	float _baseSpeed, _baseWalkSpeed;
	int _healsLeft = 3;

	protected override void OnStart()
	{
		base.OnStart();
		_nextMoan = Game.Random.Float( 3, 10 );
		_nextSpecial = 3;
		if ( !IsProxy ) ApplyDifficulty();
		if ( Movement is { } movement ) { _baseSpeed = movement.RunSpeed; _baseWalkSpeed = movement.WalkSpeed; }
		if ( !IsProxy ) { _baseSpeed *= _speedScale; _baseWalkSpeed *= _speedScale; ApplySpeed(); }
	}

	float _speedScale = 1;
	/// <summary>The Siren's scream damage (KF's <c>ScreamDamage</c>), after <see cref="KfDifficulty"/>.</summary>
	float _screamDamage = 8;

	/// <summary>
	/// <c>KFMonster.PostBeginPlay</c>: health, attack damage and speed by <see cref="KfDifficulty"/>, once, as the Zed
	/// spawns. Damage is never scaled below 1.
	/// </summary>
	void ApplyDifficulty()
	{
		float health = KfDifficulty.Health, damage = KfDifficulty.Damage;
		MaxHealth *= health;
		Health *= health;
		MeleeDamage = MathF.Max( MathF.Floor( MeleeDamage * damage ), 1 );
		_screamDamage = MathF.Max( MathF.Floor( _screamDamage * damage ), 1 );
		_speedScale = KfDifficulty.Speed;
	}

	protected override BaseSchedule SelectSchedule()
	{
		var target = Senses?.FindBestTarget();
		if ( !target.IsValid() ) target = NearestHostile();
		if ( !target.IsValid() ) return GetSchedule<WanderSchedule>();
		var hunt = GetSchedule<ZedHuntSchedule>();
		hunt.Target = target;
		return hunt;
	}

	/// <summary>
	/// KF's <c>KFMonsterController.FindNewEnemy</c>: Zeds don't need to see or hear their prey, they hunt the nearest
	/// living human anywhere on the map. Here that is the nearest player or NPC it is hostile to. The senses layer
	/// alone only notices what is in front of it, so a Zed facing away from a player stood still.
	/// </summary>
	GameObject NearestHostile()
	{
		GameObject best = null;
		float bestDistance = float.MaxValue;
		var candidates = Scene.GetAllComponents<PlayerController>().Select( p => p.GameObject )
			.Concat( Scene.GetAllComponents<BaseNpc>().Where( n => n != this ).Select( n => n.GameObject ) );
		foreach ( var candidate in candidates )
		{
			if ( !candidate.IsValid() || GetDisposition( candidate ) != Disposition.Hostile || !IsLiveTarget( candidate ) ) continue;
			float distance = candidate.WorldPosition.DistanceSquared( WorldPosition );
			if ( distance < bestDistance ) { best = candidate; bestDistance = distance; }
		}
		return best;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		BurnThink();
		UpdateBurnEffect();
		if ( Special == ZedSpecial.Cloak && Renderer.IsValid() )
		{
			// Stalkers shimmer into view when close to their prey or when hurt.
			var target = Senses?.FindBestTarget();
			bool visible = Health < MaxHealth * 0.99f || (target.IsValid() && target.WorldPosition.Distance( WorldPosition ) < 150);
			Renderer.Tint = Renderer.Tint.WithAlpha( Renderer.Tint.a.Approach( visible ? 1f : 0.08f, Time.Delta * 2 ) );
		}
		if ( !Networking.IsHost ) return;
		if ( _nextMoan ) { _nextMoan = Game.Random.Float( 6, 14 ); PlaySoundEvent( MoanSound ); }
		ChargeThink();
	}

	/// <summary>
	/// KF's Gorefast <c>RunningState</c>: it charges while a target is within 700 units, checking every 0.5-1 s
	/// (<c>CheckCharge</c>). A standing attack ends the charge (see <see cref="Swing"/>).
	/// </summary>
	void ChargeThink()
	{
		if ( Special != ZedSpecial.Charge || !_chargeCheck ) return;
		_chargeCheck = Game.Random.Float( 0.5f, 1f );
		var target = Senses?.FindBestTarget();
		SetCharging( Health > 0 && !IsStunned && target.IsValid() && target.WorldPosition.Distance( WorldPosition ) < Units.Inches( 700 ) );
	}

	void SetCharging( bool charging )
	{
		if ( Charging == charging ) return;
		Charging = charging;
		ApplySpeed();
	}

	/// <summary>Called by <see cref="ZedHuntSchedule"/> while chasing. Returns true if a special move was used.</summary>
	internal bool TrySpecial( GameObject target )
	{
		ActingOnTheMove = false;
		if ( !_nextSpecial || !target.IsValid() || IsStunned ) return false;
		float distance = target.WorldPosition.Distance( WorldPosition );
		switch ( Special )
		{
			case ZedSpecial.Leap when distance > Units.Inches( 133 ) && distance < Units.Inches( 583 ):
				PlayGesture( "leap" );
				Launch( (target.WorldPosition - WorldPosition).WithZ( 0 ).Normal * Units.Inches( 867 ) + Vector3.Up * Units.Inches( 367 ) );
				_nextSpecial = 4;
				return true;
			case ZedSpecial.Scream when distance < Units.Inches( 667 ):
				StandFor( "scream" );
				Delayed( 1.0f, () => Blast( Chest( this ), Units.Inches( 667 ), _screamDamage, "sonic" ) );
				_nextSpecial = 6;
				return true;
			// KF's ZombieBloat.RangedAttack: vomits within 250 units when not close enough to claw, sometimes on the move.
			case ZedSpecial.Bile when distance < Units.Inches( 250 ) && distance > MeleeRange + Units.Inches( 27 ):
				ActingOnTheMove = Game.Random.Float() < MovingAttackChance;
				if ( !ActingOnTheMove ) Movement?.Stop();
				PlayGesture( ActingOnTheMove ? "bile_move" : "bile" );
				Delayed( 0.8f, () => Vomit( target ) );
				_nextSpecial = 5;
				return true;
			case ZedSpecial.Fireball when distance > Units.Inches( 333 ) && distance < Units.Inches( 2500 ):
				StandFor( "fireball" );
				Delayed( 0.9f, () => Fire( target ) );
				_nextSpecial = 6;
				return true;
			case ZedSpecial.Patriarch:
				if ( Health < MaxHealth * 0.5f && _healsLeft > 0 )
				{
					_healsLeft--;
					StandFor( "heal" );
					Delayed( 2.5f, () => Health = MathF.Min( Health + MaxHealth * 0.4f, MaxHealth ) );
					_nextSpecial = 8;
					return true;
				}
				if ( distance > Units.Inches( 667 ) && Game.Random.Float() < 0.5f )
				{
					StandFor( "rocket" );
					Delayed( 1.8f, () => Fire( target ) );
				}
				else if ( distance > Units.Inches( 333 ) )
				{
					StandFor( "minigun_start", 12 * 0.08f );
					for ( int i = 0; i < 12; i++ ) Delayed( 1.6f + i * 0.08f, () => { PlayGesture( "minigun" ); Shoot( target, 6 ); } );
				}
				else return false;
				_nextSpecial = 7;
				return true;
		}
		return false;
	}

	/// <summary>Movement speed from the Zed's state: raging Scrakes and Fleshpounds run, burning Zeds slow by 20%.</summary>
	void ApplySpeed()
	{
		if ( Movement is not { } movement || _baseSpeed <= 0 ) return;
		float scale = IsBurning ? 0.8f : 1f;
		float boost = Enraged ? 2.2f : Charging ? NpcCatalog.GorefastChargeScale : 1f;
		movement.RunSpeed = _baseSpeed * boost * scale;
		movement.WalkSpeed = boost > 1 ? movement.RunSpeed : _baseWalkSpeed * scale;
	}

	/// <summary>Full-body stuns it can still take: -1 is unlimited, Scrakes and Fleshpounds have one (KF's StunsRemaining).</summary>
	[Property, Group( "Combat" )] public int StunsRemaining { get; set; } = -1;
	/// <summary>Seconds a stun stops it attacking (KF's StunTime).</summary>
	[Property, Group( "Combat" )] public float StunTime { get; set; } = 1;

	TimeUntil _stunned;
	/// <summary>Stunned Zeds don't attack (KF's <c>bSTUNNED</c> in <c>CanAttack</c>).</summary>
	public bool IsStunned => _stunned > 0;

	/// <summary>
	/// KF's <c>KFMonster.PlayDirectionalHit</c>: an upper-body flinch towards the side the hit came from. A hit from
	/// the front stuns instead (a full-body <c>HitAnims</c> clip) if it took half the Zed's health, or more than a
	/// tenth of it from a player's melee within twice the Zed's reach.
	/// </summary>
	protected override string HitGesture( IDamageable.DamageEvent e )
	{
		var info = e.DamageInfo;
		var from = info is not null && info.Position != Vector3.Zero ? info.Position
			: e.Instigator.IsValid() ? e.Instigator.WorldPosition : WorldPosition;
		var dir = (from - WorldPosition).WithZ( 0 );
		dir = dir.Length < 1 ? Vector3.Random.WithZ( 0 ).Normal : dir.Normal;

		float forward = Vector3.Dot( dir, WorldRotation.Forward );
		if ( forward > 0.7f )
		{
			float damage = e.AcceptedDamage;
			bool playerMelee = info?.Tags.Has( "melee" ) == true && e.Instigator?.Root.GetComponent<PlayerController>() is not null
				&& e.Instigator.WorldPosition.Distance( WorldPosition ) <= MeleeRange * 2;
			if ( StunsRemaining != 0 && (damage >= MaxHealth * 0.5f || (playerMelee && damage > MaxHealth * 0.1f)) )
			{
				if ( StunsRemaining > 0 ) StunsRemaining--;
				_stunned = StunTime;
				return "hit";
			}
			return "hit_f";
		}
		if ( forward < -0.7f ) return "hit_b";
		return Vector3.Dot( dir, WorldRotation.Right ) > 0 ? "hit_r" : "hit_l";
	}

	protected override void OnDamaged( IDamageable.DamageEvent e )
	{
		base.OnDamaged( e );
		BurnOnDamaged( e );
		if ( Special == ZedSpecial.Rage && !Enraged && Health < MaxHealth * 0.6f && Health > 0 )
		{
			Enraged = true;
			// KF's Fleshpound stops to pound its chest (ZombieFleshPound's BeginRaging state); the Scrake's rage clip is
			// its charge, so it keeps running.
			if ( ClassName?.Contains( "FleshPound", StringComparison.OrdinalIgnoreCase ) == true ) StandFor( "rage" );
			else PlayGesture( "rage" );
			PlaySoundEvent( ChallengeSound );
			ApplySpeed();
		}
	}

	/// <summary>Bloats ignore bile, theirs or another Bloat's (KF's <c>ZombieBloat.TakeDamage</c> and <c>DamTypeVomit</c>).</summary>
	protected override void OnDamaging( IDamageable.DamageEvent e )
	{
		base.OnDamaging( e );
		if ( Special == ZedSpecial.Bile && e.DamageInfo?.Tags.Has( "vomit" ) == true ) e.Cancelled = true;
	}

	protected override void OnDeath( IDamageable.DeathEvent e )
	{
		SetCharging( false );
		base.OnDeath( e );
	}

	/// <summary>
	/// The Bloat's corpse bursts as in KF's <c>PlayDyingAnimation</c>: its upper body is gone (<c>HideBone(SpineBone2)</c>,
	/// <c>CHR_Spine3</c>) and its <c>BileExplosion</c> plays. <see cref="KfBloatBurst"/> does both on every client.
	/// </summary>
	protected override GameObject CreateRagdoll()
	{
		var ragdoll = base.CreateRagdoll();
		if ( Special == ZedSpecial.Bile && ragdoll.IsValid() )
		{
			var burst = ragdoll.AddComponent<KfBloatBurst>();
			burst.HideFromBone = "CHR_Spine3";
			burst.Effect = DeathEffect;
			ragdoll.Network.Refresh();
			// KF's BileJet: four globs of bile thrown up and around from the body. They come from the corpse and ignore
			// it, or they would burst inside it at once.
			var center = WorldPosition + Vector3.Up * EyeHeight * 0.6f;
			for ( int i = 0; i < 4; i++ )
				Launch( center, Rotation.From( -Game.Random.Float( 30, 75 ), Game.Random.Float( 0, 360 ), 0 ), ragdoll );
		}
		return ragdoll;
	}

	/// <summary>
	/// Starts a melee swing at the target; damage lands after <see cref="HitDelay"/> if it is still in reach. Returns
	/// whether the swing is made on the move (see <see cref="MovingAttackChance"/>).
	/// </summary>
	internal bool Swing( GameObject target )
	{
		// The Bloat's moving attack is its vomit; the Gorefast only swings on the move while charging.
		bool moving = Special != ZedSpecial.Bile && (Special != ZedSpecial.Charge || Charging) && Game.Random.Float() < MovingAttackChance;
		// KF's Gorefast stops running once it attacks standing still.
		if ( !moving ) SetCharging( false );
		ActingOnTheMove = moving;
		PlayGesture( Special == ZedSpecial.Patriarch && Game.Random.Float() < 0.3f ? "impale" : moving ? "attack_move" : "attack" );
		Delayed( HitDelay, () =>
		{
			if ( !target.IsValid() || Health <= 0 ) return;
			if ( target.WorldPosition.Distance( WorldPosition ) > MeleeRange + Units.Inches( 67 ) ) return;
			if ( target.GetComponentInParent<IDamageable>() is not { } victim ) return;
			float damage = Enraged ? MeleeDamage * 2 : MeleeDamage;
			victim.OnDamage( new DamageInfo( damage, GameObject, GameObject ) { Position = Chest( target ), Origin = WorldPosition } );
			PlaySoundEvent( MeleeHitSound );
			// KF's ZombieClot.ClawDamageTarget: a hit player can't move while the Clot holds on.
			if ( Special == ZedSpecial.Grab && target.GetComponentInParent<PlayerController>() is { } player )
				KfGrabbedMoveMode.Hold( player.GameObject, GameObject );
		} );
		return moving;
	}

	void Fire( GameObject target )
	{
		if ( RangedProjectile is null || !target.IsValid() || Health <= 0 ) return;
		var origin = WorldPosition + Vector3.Up * EyeHeight * 0.85f + WorldRotation.Forward * Units.Inches( 50 );
		Launch( origin, Rotation.LookAt( Chest( target ) - origin ) );
	}

	/// <summary>
	/// KF's <c>ZombieBloat.SpawnTwoShots</c>: three <c>KFBloatVomit</c> globs from in front of its mouth, aimed at the
	/// target, the outer two half its width to each side and turned 1200 units (6.6 degrees) out.
	/// </summary>
	void Vomit( GameObject target )
	{
		if ( Health <= 0 ) return;
		if ( RangedProjectile is null )
		{
			Blast( Chest( this ) + WorldRotation.Forward * Units.Inches( 100 ), Units.Inches( 150 ), 6, "vomit" );
			return;
		}
		var origin = WorldPosition + WorldRotation * new Vector3( Units.Inches( 30 ), 0, Units.Inches( 64 ) );
		var aim = Rotation.LookAt( (target.IsValid() ? Chest( target ) : origin + WorldRotation.Forward * 100) - origin );
		float side = Units.Inches( 13 ), turn = 1200f / 65536f * 360f;
		Launch( origin, aim );
		Launch( origin - aim.Right * side, aim * Rotation.FromYaw( turn ) );
		Launch( origin + aim.Right * side, aim * Rotation.FromYaw( -turn ) );
	}

	/// <summary>
	/// Fires <see cref="RangedProjectile"/> from <paramref name="origin"/> along <paramref name="aim"/>. It passes through
	/// <paramref name="source"/> (the Zed itself by default).
	/// </summary>
	void Launch( Vector3 origin, Rotation aim, GameObject source = null )
	{
		if ( RangedProjectile is null ) return;
		var shot = RangedProjectile.Clone( new CloneConfig { StartEnabled = false, Transform = new Transform( origin, aim ) } );
		// Still disabled here: include disabled components or the projectile is never aimed.
		if ( shot.GetComponent<KfProjectile>( true ) is { } projectile )
		{
			projectile.Attacker = source ?? GameObject;
			projectile.Weapon = source ?? GameObject;
			if ( source is not null ) projectile.Spared = source;
			projectile.Velocity = aim.Forward * projectile.Speed;
		}
		shot.Enabled = true;
		shot.NetworkSpawn();
	}

	void Shoot( GameObject target, float damage )
	{
		if ( !target.IsValid() || Health <= 0 ) return;
		// From the Patriarch's gun barrel (its "tip" bone, KF's MuzzleBone), or chest height on anything without one.
		var origin = Renderer.IsValid() && Renderer.TryGetBoneTransform( "tip", out var tip ) ? tip.Position : WorldPosition + Vector3.Up * EyeHeight * 0.85f;
		var direction = (Chest( target ) - origin).Normal + Vector3.Random * 0.06f;
		var tr = Scene.Trace.Ray( origin, origin + direction * Units.Inches( 5000 ) ).IgnoreGameObjectHierarchy( GameObject ).UseHitboxes().Run();
		if ( tr.GameObject?.GetComponentInParent<IDamageable>() is { } victim )
			victim.OnDamage( new DamageInfo( damage, GameObject, GameObject, tr.Hitbox ) { Position = tr.EndPosition, Origin = origin } );
		ShotEffects( origin, tr.EndPosition );
	}

	/// <summary>
	/// The engine's default muzzle flash and bullet tracer, as a held gun draws them (BaseWeaponModel), so the
	/// Patriarch's minigun shots can be seen: KF draws a tracer (KFNewTracer) and its 3rd-person minigun flash.
	/// </summary>
	[Rpc.Broadcast]
	void ShotEffects( Vector3 from, Vector3 to )
	{
		if ( Application.IsDedicatedServer ) return;
		var rotation = Rotation.LookAt( to - from );
		GameObject.GetPrefab( "prefabs/effects/default_muzzleflash.prefab" )?.Clone( new Transform( from, rotation ) );
		var tracer = GameObject.GetPrefab( "prefabs/effects/default_tracer.prefab" )?.Clone( new Transform( from, rotation ) );
		foreach ( var effect in tracer?.Components.GetAll<ITargetedEffect>( FindMode.EverythingInSelfAndDescendants ) ?? [] )
			effect.SetTarget( to );
	}

	/// <summary>Roughly chest height on a player or NPC (two thirds of its height), for aiming and hit positions.</summary>
	static Vector3 Chest( GameObject target ) => target.WorldPosition + Vector3.Up * (target.GetComponent<Sandbox.Npcs.BaseNpc>() is { } npc ? npc.EyeHeight * 0.75f : 48);

	static Vector3 Chest( KfZed zed ) => Chest( zed.GameObject );

	void Blast( Vector3 center, float radius, float damage, string tag )
	{
		if ( Health <= 0 ) return;
		var info = new DamageInfo { Damage = damage, Attacker = GameObject, Weapon = GameObject, Position = center, Origin = center };
		info.Tags.Add( tag );
		Sandbox.RadiusDamage.ApplyDamage( new Sphere( center, radius ), info, 0.2f, ignore: GameObject );
	}

	async void Delayed( float seconds, Action action )
	{
		await Task.DelaySeconds( seconds );
		if ( IsValid ) action();
	}
}

/// <summary>Chase the target, use a special when ready, and swing when in reach. Ends so the Zed re-picks a target.</summary>
public sealed class ZedHuntSchedule : BaseSchedule
{
	public GameObject Target { get; set; }
	public override int Priority => SchedulePriorities.Combat;

	protected override void OnStart()
	{
		AddTask( new ZedHuntTask( Target ) );
	}

	protected override bool ShouldCancel() => !Target.IsValid();
}

/// <summary>Moves toward the target and attacks; succeeds after a swing or special so the schedule re-evaluates.</summary>
public sealed class ZedHuntTask( GameObject target ) : BaseTask
{
	TimeSince _repath = 10;
	TimeUntil _recover;
	bool _acted;

	protected override TaskResult OnUpdate()
	{
		if ( Npc is not KfZed zed || !target.IsValid() ) return TaskResult.Failed;
		// Raging, screaming or winding up a special: no chasing or swinging until it ends.
		if ( zed.StandingStill ) return TaskResult.Running;
		if ( _acted )
		{
			if ( zed.ActingOnTheMove ) Chase( zed );
			return _recover ? TaskResult.Success : TaskResult.Running;
		}
		Npc.Animation?.SetLookTarget( target );

		if ( zed.TrySpecial( target ) ) return Acted( 1.5f );
		float distance = target.WorldPosition.WithZ( 0 ).Distance( Npc.WorldPosition.WithZ( 0 ) );
		if ( distance <= zed.MeleeRange + Units.Inches( 27 ) && !zed.IsStunned )
		{
			if ( !zed.Swing( target ) ) Npc.Movement?.Stop();
			return Acted( zed.AttackInterval );
		}
		Chase( zed );
		return TaskResult.Running;

		void Chase( KfZed zed )
		{
			if ( _repath <= 0.4f || zed.StandingStill ) return;
			_repath = 0;
			Npc.Movement?.MoveTo( target.WorldPosition, zed.MeleeRange * 0.5f, null, target );
		}

		TaskResult Acted( float recover )
		{
			_acted = true;
			_recover = recover;
			return TaskResult.Running;
		}
	}

	protected override void OnEnd() => Npc.Movement?.Stop();
}
