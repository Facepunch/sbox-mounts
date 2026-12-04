using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Schedules;

namespace CreationEngine;

/// <summary>
/// A weapon that's swung. The first attack swings it one way and then the other, and the second is slower and hurts more.
/// </summary>
[Title( "Creation Engine Melee Weapon" )]
[Category( "Creation Engine" )]
public sealed class CreationMeleeWeapon : CreationWeapon
{
	/// <summary>How far to the sides of where it's aimed it still hits.</summary>
	const float SwingRadius = 10;

	/// <summary>What NPCs of other games take its range to be until they can reach whoever they're after, and then.</summary>
	const float ApproachRange = 10, StrikeRange = 1000;

	/// <summary>How much of its reach they leave, as whoever they're after could move away.</summary>
	const float StrikeReach = 0.9f;
	const float RangeInterval = 0.1f, ApproachInterval = 0.5f;

	/// <summary>How much of an attack other bodies are done with it during.</summary>
	const float BodyAttackOverlap = 0.35f;

	[Property, Group( "Creation Engine" )] public List<MeleeAttack> Attacks { get; set; } = [];
	[Property, Group( "Creation Engine" )] public MeleeAttack PowerAttack { get; set; }

	int attackCount;
	MeleeAttack current;
	int nextHit, nextSwing;
	TimeSince sinceAttack, sinceShownAttack;
	MeleeAttack shown;

	// What a body that isn't from the game is seen to do.
	MeleeAttack bodyAttack;
	TimeSince sinceBodyAttack;
	TimeUntil nextRange, nextApproach;

	public CreationMeleeWeapon()
	{
		UsesAmmo = false;
		UsesClips = false;
		AttackDamageTags = ["melee"];
	}

	public override bool CanSecondaryAttack() => PowerAttack is not null && base.CanSecondaryAttack();

	public override void PrimaryAttack()
	{
		if ( Attacks.Count > 0 )
			Begin( attackCount++ % Attacks.Count );
	}

	public override void SecondaryAttack() => Begin( -1 );

	MeleeAttack AttackAt( int index ) => index < 0 ? PowerAttack : index < Attacks.Count ? Attacks[index] : null;

	void Begin( int index )
	{
		current = AttackAt( index );
		sinceAttack = 0;
		nextHit = 0;
		SetNextFire( current.Recovery / Speed );
		ShowAttack( index );
	}

	protected override void Think()
	{
		base.Think();
		UpdateAttack();
	}

	void UpdateAttack()
	{
		if ( current is null )
			return;

		float time = sinceAttack * Speed;
		while ( current is not null && nextHit < current.Hits.Count && time >= current.Hits[nextHit] )
		{
			nextHit++;
			Strike( current.Strength );
		}
		if ( current is not null && nextHit >= current.Hits.Count )
			current = null;
	}

	void Strike( float strength )
	{
		var ray = SwingRay;
		var hit = BulletTrace( ray, Reach, 0 ).Run();
		if ( !hit.Hit )
			hit = BulletTrace( ray, Math.Max( Reach - SwingRadius, 0 ), SwingRadius ).Run();
		if ( !hit.Hit )
			return;

		hit.Direction = ray.Forward;
		float damage = Ballistics.Damage * strength;
		ShootBullet( hit, damage, damage * ImpulsePerDamage, hitboxTags: false );
		ShootEffects( new ShotEffect( hit.HitPosition, true, hit.Normal, hit.GameObject, hit.Surface, ray.Position, NoEvents: true ) );
	}

	/// <summary>Swings are aimed from the eyes, not from the weapon.</summary>
	Ray SwingRay
	{
		get
		{
			if ( Holder is PlayerController player )
				return player.EyeTransform.ForwardRay;
			if ( Holder is not BaseNpc npc )
				return AimRay;

			var eye = npc.EyePosition;
			if ( !npc.Animation.IsValid() || !npc.Animation.IsLooking )
				return new Ray( eye, npc.WorldRotation.Forward );

			// The eyes of anything larger are out of reach.
			var target = npc.Animation.CalculateLookPosition();
			return new Ray( eye, (target.WithZ( Math.Min( target.z, eye.z ) ) - eye).Normal );
		}
	}

	/// <summary>
	/// NPCs of other games go up to a part of its range from the outside of whoever they're after, but then attack only
	/// with the middle of them in range. Nothing with a short one would ever be used.
	/// </summary>
	void UpdateNpcRange()
	{
		if ( Holder is not BaseCombatNpc npc || !npc.Animation.IsValid() || !nextRange )
			return;
		nextRange = RangeInterval;

		var target = npc.Animation.LookObject;
		bool reaches = target.IsValid() && BulletTrace( SwingRay, Reach * StrikeReach, SwingRadius ).Run().GameObject is { } hit && hit.IsValid() && hit.Root == target.Root;
		Npc = Npc with { MaxRange = reaches ? StrikeRange : ApproachRange };

		if ( !target.IsValid() || npc.ActiveSchedule is not CombatEngageSchedule || npc.Movement is not { } movement || !movement.IsValid() )
			return;

		// They'd go on for as long as they can get closer, or go around like they would with a gun.
		bool isMoving = movement.Status == MovementLayer.MovementStatus.Moving;
		if ( reaches && isMoving )
			movement.Stop();

		// The outside of something large can still be too far from the rest of it.
		if ( !reaches && !isMoving && nextApproach )
		{
			movement.MoveTo( target.WorldPosition, ApproachRange, movement.RunSpeed, target );
			nextApproach = ApproachInterval;
		}
	}

	/// <summary>
	/// Hurt someone that an actor has hit with it.
	/// </summary>
	public void StrikeFor( BaseNpc npc, GameObject target, Vector3 position, float strength )
	{
		var damage = new DamageInfo( Ballistics.Damage * strength, npc.GameObject, GameObject ) { Position = position, Origin = npc.EyePosition };
		damage.Tags.Add( "melee" );
		target.GetComponent<IDamageable>()?.OnDamage( damage );

		var direction = (position - npc.EyePosition).Normal;
		ShootEffects( new ShotEffect( position, true, -direction, target, Surface.FindByName( "flesh" ), npc.EyePosition, NoEvents: true ) );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void ShowAttack( int index )
	{
		if ( AttackAt( index ) is not { } attack )
			return;
		ShowSwings( attack );
		bodyAttack = attack;
		sinceBodyAttack = 0;
		if ( IsHeldByOther )
			PostWeaponEvent( WeaponEvents.Attack );
		View?.Play( attack.Clip, attack.Start, attack.Duration, Speed );
	}

	// What's seen in first person is called the same, and hits at the same time.
	private protected override (string Clip, float Time)? FindBodyClip( BodyMoves moves )
	{
		if ( bodyAttack is null || moves.Find( bodyAttack.Clip ) is not { } clip )
			return null;

		// They end while they're still moving back to how they start out, so they go over into that before then.
		float time = bodyAttack.Start + sinceBodyAttack * Speed;
		if ( time < clip.Duration - BodyAttackOverlap * Speed )
			return (clip.Name, time);
		bodyAttack = null;
		return null;
	}

	/// <summary>
	/// Let an attack be heard as it's made.
	/// </summary>
	public void ShowSwings( MeleeAttack attack )
	{
		shown = attack;
		sinceShownAttack = 0;
		nextSwing = 0;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( IsUnattended )
		{
			UpdateAttack();
			UpdateNpcRange();
		}
		UpdateSwings();
	}

	void UpdateSwings()
	{
		if ( shown is null )
			return;
		for ( float time = sinceShownAttack * Speed; nextSwing < shown.Swings.Count && time >= shown.Swings[nextSwing]; nextSwing++ )
		{
			if ( !Application.IsDedicatedServer )
				PlayAttackSound();
			if ( !IsHeldByOther )
				PostWeaponEvent( WeaponEvents.Attack );
		}
		if ( nextSwing >= shown.Swings.Count )
			shown = null;
	}

	protected override void OnShootEffects( ShotEffect shot )
	{
		if ( Application.IsDedicatedServer || !shot.Hit )
			return;
		if ( ImpactSound.Find( ImpactSounds, shot.Surface ) is { } sound )
			Sound.Play( sound, shot.HitPosition );
		ImpactPrefab( shot.HitObject, shot.Surface, shot.HitPosition, shot.Normal, GetShotDirection( shot ) );
	}

	public override void Cancel() => current = shown = bodyAttack = null;
}
