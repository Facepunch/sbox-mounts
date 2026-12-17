namespace Source1.BlackMesa;

/// <summary>weapon_snark: throws a snark, which hunts down the nearest living thing, biting until it pops.</summary>
public sealed class Snark : Weapon
{
	const float ThrowSpeed = 400;
	TimeUntil _nextThrow;

	public override Ray AimRay => HasOwner ? Owner.EyeTransform.ForwardRay : base.AimRay;
	public override bool CanPrimaryAttack() => !IsDeploying && _nextThrow <= 0 && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => false;
	public override void PrimaryAttack() => Throw();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Throw()
	{
		if ( !IsActive || !HasOwner || _nextThrow > 0 || !TakePrimaryAmmo() ) return;
		var aim = AimRay;
		Projectile.Spawn<ThrownSnark>( Attacker, MountContent.OfWeapon( this ), aim.Position + aim.Forward * 16, aim.Forward * ThrowSpeed + Owner.Velocity + Vector3.Up * 60,
			8, 100, "models/xenians/snark.mdl", weapon: this );
		Present();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Present()
	{
		TimeSinceShoot = 0;
		var duration = 1f;
		if ( WeaponModel is ViewModel view )
		{
			view.OnAttack();
			if ( Setup.ViewModel is { } model && WeaponClips.Duration( model, "snark_throw" ) is > 0 and var clip ) duration = clip;
		}
		else (WeaponModel as WeaponWorldModel)?.OnAttack();
		_nextThrow = duration;
		SetNextFire( duration );
		Sounds.PlayWeaponSound( this, "single_shot" );
		PostWeaponEvent( WeaponEvents.Attack );
		_ = Redraw( duration );
	}

	async Task Redraw( float after )
	{
		await GameTask.DelaySeconds( after );
		if ( !this.IsValid() || !IsActive ) return;
		if ( !HasPrimaryAmmo() )
		{
			if ( Networking.IsHost && Inventory.IsValid() ) Inventory.Remove( this );
			return;
		}
		WeaponModel?.OnDeploy();
	}
}

/// <summary>A snark: hops toward the nearest enemy, biting it, and pops after fifteen seconds.</summary>
public sealed class ThrownSnark : Projectile
{
	const float Life = 15;
	const float SightRange = 600;
	const float BiteRange = 40;
	const float BiteInterval = 0.5f;
	const float RunSpeed = 230;

	protected override float? Physical => 5;
	protected override float Lifetime => Life;
	protected internal override BlastMode Blast => BlastMode.Direct;
	TimeUntil _nextBite;

	protected override bool Simulate()
	{
		var body = GetComponent<Rigidbody>();
		if ( !body.IsValid() || Age < 0.3f ) return true;
		var target = FindTarget();
		if ( target is null )
		{
			Run( body, body.Velocity.WithZ( 0 ).Normal );
			return true;
		}
		var offset = target.WorldPosition - WorldPosition;
		if ( offset.Length < BiteRange )
		{
			if ( _nextBite <= 0 ) Bite( target );
			return true;
		}
		Run( body, offset.WithZ( 0 ).Normal );
		return true;
	}

	bool IsGrounded() => Scene.Trace.Ray( WorldPosition, WorldPosition + Vector3.Down * 8 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "projectile", "trigger" ).Run().Hit;

	/// <summary>Runs along the ground at its own pace; it never leaves it.</summary>
	void Run( Rigidbody body, Vector3 direction )
	{
		if ( !IsGrounded() ) return;
		if ( direction.LengthSquared < 0.01f ) direction = Vector3.Random.WithZ( 0 ).Normal;
		body.Velocity = direction * RunSpeed + Vector3.Up * System.Math.Min( 0, body.Velocity.z );
		WorldRotation = Rotation.LookAt( direction );
	}

	GameObject FindTarget()
	{
		GameObject best = null;
		var bestDistance = SightRange * SightRange;
		foreach ( var candidate in Scene.GetAllComponents<Sandbox.Npcs.BaseNpc>().Select( x => x.GameObject )
			.Concat( Scene.GetAllComponents<PlayerController>().Select( x => x.GameObject ) ) )
		{
			if ( !candidate.IsValid() || candidate.IsDescendant( Attacker ) || Attacker.IsDescendant( candidate ) || Npcs.HealthOf( candidate ) is { Health: <= 0 } ) continue;
			var distance = (candidate.WorldPosition - WorldPosition).LengthSquared;
			if ( distance > bestDistance ) continue;
			best = candidate;
			bestDistance = distance;
		}
		return best;
	}

	void Bite( GameObject target )
	{
		_nextBite = BiteInterval;
		var aim = target.WorldPosition + Vector3.Up * 30;
		var hit = Scene.Trace.Ray( WorldPosition, aim ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "projectile", "trigger" ).UseHitboxes().Run();
		if ( hit.GameObject.IsValid() && hit.GameObject.IsDescendant( target ) )
			BeamEffect.Hurt( hit, Damage, (aim - WorldPosition).Normal, Attacker, Weapon.IsValid() ? Weapon.GameObject : GameObject );
		Squeak( WorldPosition, MountName );
	}

	protected override void Expire()
	{
		Pop( WorldPosition, MountName );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Squeak( Vector3 position, string mount ) => BeamEffect.PlaySound( "npc_snark.Bite", position, mount );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Pop( Vector3 position, string mount )
	{
		BeamEffect.PlaySound( "npc_snark.Explode", position, mount );
		BeamEffect.Particle( "snark_burst_model", position, Vector3.Up, mount );
	}
}
