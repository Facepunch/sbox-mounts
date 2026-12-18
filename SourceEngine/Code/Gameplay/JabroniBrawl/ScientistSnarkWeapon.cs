namespace Source1.JabroniBrawl;

public sealed class ScientistSnarkWeapon : Weapon
{
	const float Refire = 0.3f;
	const float ThrowSpeed = 200;
	const int MaxActive = 5;
	TimeUntil _nextThrow;
	TimeUntil _nextFidget;
	TimeUntil? _redrawAt;

	public ScientistSnarkWeapon() => PrimaryDelay = Refire;

	internal override bool ShouldPlayIdle => _redrawAt is null;
	public override bool CanPrimaryAttack() => !IsDeploying && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => false;

	protected override void OnEquipped()
	{
		base.OnEquipped();
		_nextFidget = 1.75f;
		_redrawAt = null;
		if ( HasOwner && !IsProxy ) Sounds.PlayWeaponSound( this, "deploy" );
	}

	public override void PrimaryAttack() => Throw();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Throw()
	{
		if ( !IsActive || IsDeploying || _nextThrow > 0 || !Attacker.IsValid() ) return;
		var aim = AimRay;
		var trace = Scene.Trace.Ray( aim.Project( 20 ), aim.Project( 64 ) ).IgnoreGameObjectHierarchy( AimIgnoreRoot )
			.WithoutTags( "trigger", "projectile" );
		var path = trace.Run();
		if ( path.StartedSolid || path.Fraction <= 0.25f ) return;
		// The line trace gates the throw. Clear the creature's hull before placing it against a wall.
		var clearance = trace.Size( ScientistSnark.Hull ).Run();
		if ( clearance.StartedSolid || !TakePrimaryAmmo() ) return;
		var origin = clearance.EndPosition + (clearance.Hit ? clearance.Normal * 0.125f : Vector3.Zero);
		_nextThrow = Refire;

		// A sixth throw replaces the oldest living Snark belonging to this thrower.
		var owned = Scene.GetAllComponents<ScientistSnark>().Where( snark => snark.Attacker == Attacker && snark.Health > 0 )
			.OrderByDescending( snark => snark.FlightAge ).ToArray();
		foreach ( var snark in owned.Take( owned.Length - MaxActive + 1 ) ) snark.Pop();

		var velocity = aim.Forward * ThrowSpeed + Sandbox.Npcs.BaseNpc.GetVelocity( Attacker );
		Projectile.Spawn<ScientistSnark>( Attacker, Mount.GameId, origin, velocity, 5, 12.5f,
			ScientistSnark.ModelName, weapon: this, rotation: Rotation.FromYaw( Rotation.LookAt( aim.Forward ).Yaw() ) );
		PresentThrow();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PresentThrow()
	{
		SetNextFire( Refire );
		TimeSinceShoot = 0;
		_redrawAt = 1f;
		if ( WeaponModel is SourceViewModel view ) view.OnThrow( "throw" );
		else WeaponModel?.OnAttack();
		Sounds.PlayWeaponSound( this, "single_attack" );
		PostWeaponEvent( WeaponEvents.Attack );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !IsActive || WeaponModel is not SourceViewModel view ) return;
		if ( _redrawAt is { } redraw )
		{
			if ( redraw > 0 ) return;
			_redrawAt = null;
			if ( HasPrimaryAmmo() ) view.OnThrow( "up" );
			_nextFidget = Game.Random.Float( 10, 15 );
			return;
		}

		if ( _nextFidget > 0 || IsDeploying || !HasPrimaryAmmo() ) return;
		view.OnThrow( Game.Random.Float( 0, 1 ) < 0.75f ? "fidgetfit" : "fidgetnip" );
		_nextFidget = Game.Random.Float( 10, 15 );
	}
}
