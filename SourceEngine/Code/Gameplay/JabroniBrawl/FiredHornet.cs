namespace Source1.JabroniBrawl;

[Hide]
public sealed class FiredHornet : Projectile, Component.IDamageable
{
	const float SeekRange = 800;
	const float SeekDot = 0.34202f;
	const float FirstThink = 0.1f;
	const string FlightSound = "JB.Projectile.Hornet.Flight";
	const string BuzzSound = "JB.Projectile.Hornet.Buzz";
	const string ImpactSound = "JB.Projectile.Hornet.Impact";

	TimeUntil _nextSeek = FirstThink;
	float _flightSpeed;
	bool _rapid;
	bool _red;
	SoundHandle _flight;

	public float Health { get; set; } = 5;
	public float MaxHealth => 5;
	protected override float Lifetime => 3;
	internal override SceneTrace FlightHull( SceneTrace trace ) => trace.Size( Vector3.One * 8 );

	protected override Vector3 VisualLaunchOrigin()
	{
		var model = Weapon.WeaponModel;
		if ( model is SourceViewModel view && LaunchAttachment == "muzzle1" )
		{
			var renderer = view.Renderer;
			// Only the right gun names a muzzle. Both rigs animate independently.
			if ( renderer.IsValid() && renderer.SceneModel.IsValid() && renderer.GetAttachment( "muzzle" ) is { } muzzle
				&& renderer.TryGetBoneTransform( "MainBody", out var right )
				&& renderer.TryGetBoneTransform( "MainBody001", out var left ) )
			{
				var offset = right.PointToLocal( muzzle.Position );
				return view.DrawnPoint( left.PointToWorld( offset.WithY( -offset.y ) ) );
			}
			return WorldPosition;
		}
		if ( model is not SourceViewModel && LaunchAttachment is { } attachment
			&& model?.Renderer?.GetAttachment( attachment ) is { } worldMuzzle )
			return worldMuzzle.Position;
		return base.VisualLaunchOrigin();
	}

	protected override void AttachTrail( Vector3 tail )
		=> ProjectileTrail.Attach( Visual, MountName, new Color32( 255, 114, 0, 255 ), 1.5f, 1.5f, 0.5f,
			material: "neweffects/hornetgun/hornetgun_trail1", unitsPerTexture: 1000, pointDistance: 2 );

	protected override void OnStart()
	{
		base.OnStart();
		if ( !Application.IsDedicatedServer && Sounds.Sound( FlightSound, MountName ) is { } sound )
			_flight = GameObject.PlaySound( sound );

		if ( !Networking.IsHost ) return;
		_rapid = Velocity.LengthSquared > 800 * 800;
		_red = Game.Random.Int( 1, 5 ) <= 2;
		_flightSpeed = _red ? 800 : 525;

		var box = GameObject.AddComponent<BoxCollider>();
		box.Scale = Vector3.One * 8;
		box.Static = true;
		GameObject.Network.Refresh( box );
	}

	protected override void Steer()
	{
		if ( _rapid || _nextSeek > 0 ) return;

		var forward = Velocity.Normal;
		var enemy = FindEnemy( forward );
		var hasEnemy = enemy.IsValid();
		var direction = hasEnemy
			? (Npcs.CapturePoint( enemy ) - WorldPosition).Normal
			: (Rotation.LookAt( forward ) * new Angles( Game.Random.Float( -6, 6 ), Game.Random.Float( -6, 6 ), 0 ).ToRotation()).Forward;
		var alignment = forward.Dot( direction );
		if ( alignment < 0.5f ) Buzz( WorldPosition );

		_flightSpeed = hasEnemy ? (_red ? 800 : 525) : _flightSpeed * (_red ? 0.88f : 0.98f);
		Velocity = (forward + direction).Normal * (_red ? _flightSpeed * alignment : _flightSpeed);
		_nextSeek = _red ? Game.Random.Float( 0.1f, 0.3f ) : 0.1f;
	}

	GameObject FindEnemy( Vector3 forward )
	{
		var bestDistance = SeekRange * SeekRange;
		GameObject best = null;
		var ownerNpc = Attacker?.GetComponent<Sandbox.Npcs.BaseNpc>();
		foreach ( var collider in Scene.FindInPhysics( new Sphere( WorldPosition, SeekRange ) ) )
		{
			var target = collider.GetComponentInParent<PlayerController>()?.GameObject
				?? collider.GetComponentInParent<Sandbox.Npcs.BaseNpc>()?.GameObject;
			if ( !target.IsValid() || target == Attacker || target == best || Npcs.HealthOf( target ) is not { Health: > 0 } ) continue;
			if ( ownerNpc.IsValid() && ownerNpc.GetDisposition( target ) != Sandbox.Npcs.Disposition.Hostile ) continue;

			var point = Npcs.CapturePoint( target );
			var offset = point - WorldPosition;
			if ( offset.LengthSquared >= bestDistance || forward.Dot( offset.Normal ) < SeekDot ) continue;

			var sight = Scene.Trace.Ray( WorldPosition, point ).IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "trigger", "projectile" ).UseHitboxes().Run();
			if ( sight.StartedSolid || sight.Hit && sight.GameObject?.Root != target.Root ) continue;
			best = target;
			bestDistance = offset.LengthSquared;
		}
		return best;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Buzz( Vector3 position )
	{
		if ( Sounds.Sound( BuzzSound, Mount.GameId ) is { } sound ) Sound.Play( sound, position );
	}

	protected override void Hit( SceneTraceResult contact )
	{
		if ( contact.HasTag( "source1_sky" ) || contact.StartedSolid )
		{
			Expire();
			return;
		}

		if ( DamageVictim( contact, ["slash", "nevergib"] ) )
		{
			PlayImpact( contact, ImpactSound, impactEffect: false );
			Expire();
			return;
		}

		Reflect( contact, 1 );
	}

	public void OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || damage.Damage <= 0 ) return;
		Health -= damage.Damage;
		if ( Health <= 0 ) Expire();
	}

	protected override void OnDestroy()
	{
		_flight?.Stop();
		base.OnDestroy();
	}
}
