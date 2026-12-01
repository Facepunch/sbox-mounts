namespace Source1.JabroniBrawl;

public abstract class PlacedTripmine : Projectile, Component.IDamageable
{
	const float BeamLength = 16384;
	const float ArmDelay = 1;
	const float SurfaceOffset = 0.333f;
	const float ProjectileBeamRadius = 3;
	const int ActiveLimit = 8;

	[Sync( SyncFlags.FromHost )] public bool Armed { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool Triggered { get; private set; }
	[Sync( SyncFlags.FromHost )] Vector3 BeamStart { get; set; }
	[Sync( SyncFlags.FromHost )] Vector3 BeamEnd { get; set; }
	TimeUntil _armAt;
	TimeUntil _tripAt;
	GameObject _support;
	Transform _supportPose;
	BoxCollider _hull;
	LineRenderer _beam;
	Vector3 _emitter;

	protected abstract string SoundPrefix { get; }
	protected abstract string BeamMaterial { get; }
	protected abstract Color BeamColor { get; }
	protected abstract float TriggerDelay { get; }
	protected GameObject Support => _support;
	public float Health { get; set; } = 1;
	public float MaxHealth => 1;
	protected internal override BlastMode Blast => BlastMode.Traced;

	protected static T Place<T>( GameObject owner, SceneTraceResult surface, string model, float damage, float radius ) where T : PlacedTripmine, new()
	{
		var orientation = Rotation.LookAt( surface.Normal ) * Rotation.FromPitch( 90 );
		var mine = Spawn<T>( owner, Mount.GameId, surface.EndPosition + surface.Normal * SurfaceOffset, Vector3.Zero, damage, radius, model, rotation: orientation );
		if ( !mine.IsValid() ) return null;
		mine.Age = 0;
		mine._support = surface.GameObject;
		if ( mine._support.IsValid() ) mine._supportPose = mine._support.WorldTransform.ToLocal( mine.WorldTransform );
		mine.PlaySound( "Placed" );
		var expired = mine.Scene.GetAllComponents<T>()
			.Where( placed => placed.Attacker == owner && !placed.Triggered )
			.OrderBy( placed => (float)placed.Age ).Skip( ActiveLimit ).ToArray();
		foreach ( var old in expired ) old.Deactivate();
		return mine;
	}

	protected override void OnStart()
	{
		base.OnStart();
		if ( !Networking.IsHost ) return;
		_armAt = ArmDelay;
		_hull = GameObject.AddComponent<BoxCollider>();
		_hull.Scale = Vector3.One * 16;
		_hull.Static = true;
		_hull.IsTrigger = true;
		_emitter = Model.Load( $"mount://{MountName}/{ModelPath}.vmdl" )?.Attachments.Get( "beam_attach" )?.WorldTransform.Position
			?? Vector3.Up;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( Triggered )
		{
			if ( _tripAt <= 0 ) OnTriggered();
			return;
		}

		if ( _support is not null && !_support.IsValid() )
		{
			if ( Armed ) Trigger();
			else Deactivate();
			return;
		}
		if ( _support.IsValid() ) WorldTransform = _support.WorldTransform.ToWorld( _supportPose );
		if ( !Armed )
		{
			if ( _armAt > 0 ) return;
			Armed = true;
			_hull.IsTrigger = false;
			PlaySound( "Activate" );
		}

		BeamStart = WorldTransform.PointToWorld( _emitter ) + WorldRotation.Up * SurfaceOffset;
		var hit = Scene.Trace.Ray( BeamStart, BeamStart + WorldRotation.Up * BeamLength )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).UseHitboxes().Run();
		BeamEnd = hit.EndPosition;
		if ( hit.GameObject?.GetComponentInParent<PlayerController>() is { IsValid: true } player
			&& Npcs.HealthOf( player.GameObject ) is not { Health: <= 0 } )
		{
			Trigger();
			return;
		}

		var beam = new Line( BeamStart, BeamEnd );
		foreach ( var projectile in Scene.GetAllComponents<Projectile>() )
		{
			if ( projectile == this || projectile is PlacedTripmine || projectile.Velocity.LengthSquared < 1 ) continue;
			var point = projectile.WorldPosition;
			var motion = projectile.Velocity * Time.Delta;
			if ( beam.ClosestPoint( point ).DistanceSquared( point ) > ProjectileBeamRadius * ProjectileBeamRadius
				&& (!beam.ClosestPoint( new Ray( point - motion, motion.Normal ), out var onBeam, out var onFlight )
					|| onFlight.DistanceSquared( point - motion ) > motion.LengthSquared
					|| onFlight.DistanceSquared( onBeam ) > ProjectileBeamRadius * ProjectileBeamRadius) ) continue;
			Trigger();
			break;
		}
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer ) return;
		if ( !Armed || Triggered )
		{
			if ( _beam.IsValid() ) _beam.Enabled = false;
			return;
		}
		_beam ??= MountedEffects.AddBeam( GameObject, BeamMaterial, MountName );
		MountedEffects.SetBeam( _beam, BeamStart, BeamEnd, 0.35f, 128, BeamColor );
	}

	protected void Trigger()
	{
		if ( Triggered ) return;
		Triggered = true;
		_tripAt = TriggerDelay;
		if ( _hull.IsValid() ) _hull.Enabled = false;
		PlaySound( "Trip" );
		OnTripped();
	}

	protected virtual void OnTripped() { }
	protected abstract void OnTriggered();

	protected void Deactivate()
	{
		PlaySound( "Deactivate" );
		GameObject.Destroy();
	}

	public virtual void OnDamage( in DamageInfo damage )
	{
		if ( Networking.IsHost && damage.Damage > 0 ) Trigger();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	protected void PlaySound( string action )
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( $"{SoundPrefix}.{action}", MountName ) is { } sound )
			Sound.Play( sound, WorldPosition );
	}
}
