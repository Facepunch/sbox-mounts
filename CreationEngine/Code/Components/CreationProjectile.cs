namespace CreationEngine;

/// <summary>
/// Something that was shot. The host moves it, and everyone sees it start from the weapon that they see.
/// </summary>
[Title( "Creation Engine Projectile" )]
[Category( "Creation Engine" )]
[Hide]
public sealed class CreationProjectile : Component
{
	/// <summary>How long it takes until it's seen where it is.</summary>
	const float ConvergeTime = 0.15f;

	const float ImpulsePerDamage = 100, MaxTime = 20;

	/// <summary>How long what it leaves behind is there for.</summary>
	const float StuckTime = 30;

	/// <summary>How far what it leaves behind is in what it hit.</summary>
	const float StuckDepth = 4;

	[Property] public ProjectileInfo Info { get; set; }
	[Property] public List<ImpactSound> ImpactSounds { get; set; } = [];
	[Property] public float Damage { get; set; }
	[Property] public CreationRangedWeapon Weapon { get; set; }
	[Property] public GameObject Attacker { get; set; }
	[Property] public Vector3 Velocity { get; set; }

	GameObject visual;
	Vector3 offset;
	TimeSince age;
	float traveled;
	SoundHandle sound;

	/// <summary>
	/// Shoot something, which only the host can.
	/// </summary>
	public static void Launch( CreationRangedWeapon weapon, GameObject attacker, ProjectileInfo info, float damage, Ray ray, float power )
	{
		var go = new GameObject( false, info.Model is null ? "Projectile" : info.Model.ResourceName ) { NetworkMode = NetworkMode.Object };
		go.Tags.Add( "projectile", "removable" );
		go.WorldPosition = ray.Position;
		go.WorldRotation = Rotation.LookAt( ray.Forward );

		var projectile = go.AddComponent<CreationProjectile>();
		projectile.Info = info;
		projectile.ImpactSounds = weapon.ImpactSounds;
		projectile.Damage = damage;
		projectile.Weapon = weapon;
		projectile.Attacker = attacker;
		projectile.Velocity = ray.Forward * info.Speed * power;
		go.Enabled = true;
		go.NetworkSpawn();
	}

	protected override void OnStart()
	{
		age = 0;
		if ( Application.IsDedicatedServer || Info is null )
			return;

		visual = new GameObject( GameObject, true, "Visual" ) { NetworkMode = NetworkMode.Never };
		if ( Info.Model is not null )
			visual.AddComponent<ModelRenderer>().Model = Info.Model;
		if ( Info.LightRadius > 0 )
			AddLight( visual, Info );
		if ( Weapon.IsValid() && Weapon.SeenOrigin is { } origin )
			offset = origin - WorldPosition;
		if ( Info.FlySound is not null )
			sound = GameObject.PlaySound( Info.FlySound );
		UpdateVisual();
	}

	static void AddLight( GameObject go, ProjectileInfo info )
	{
		var light = go.AddComponent<PointLight>();
		light.LightColor = info.Color;
		light.Radius = info.LightRadius;
		light.Shadows = false;
	}

	protected override void OnUpdate() => UpdateVisual();

	void UpdateVisual()
	{
		if ( visual.IsValid() )
			visual.WorldPosition = WorldPosition + offset * Math.Max( 0, 1 - age / ConvergeTime );
	}

	protected override void OnDestroy()
	{
		sound?.Stop( 0.1f );
		base.OnDestroy();
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || Info is null )
			return;
		if ( age > MaxTime || traveled > Info.Range )
		{
			GameObject.Destroy();
			return;
		}

		var fall = Vector3.Down * Info.Gravity * Time.Delta;
		var end = WorldPosition + (Velocity + fall / 2) * Time.Delta;
		Velocity += fall;

		var hit = Trace( Scene, WorldPosition, end, Attacker, Weapon ).IgnoreGameObjectHierarchy( GameObject ).Run();
		traveled += hit.Distance;
		WorldPosition = hit.EndPosition;
		WorldRotation = Rotation.LookAt( Velocity );
		if ( !hit.Hit )
			return;

		hit.Direction = Velocity.Normal;
		Hit( hit, Info, Damage, Attacker, Weapon.IsValid() ? Weapon.GameObject : GameObject, ImpactSounds );
		GameObject.Destroy();
	}

	// Weapons aren't part of whoever has them shoot if no one holds them.
	static SceneTrace Trace( Scene scene, Vector3 from, Vector3 to, GameObject attacker, CreationRangedWeapon weapon ) => scene.Trace.Ray( from, to )
		.IgnoreGameObjectHierarchy( attacker ).IgnoreGameObjectHierarchy( weapon.IsValid() ? weapon.GameObject : null )
		.WithoutTags( "trigger", "playerclip", "playercontroller", "projectile" ).WithCollisionRules( "bullet" ).UseHitboxes();

	/// <summary>
	/// Shoot something that's there at once, which only the host can.
	/// </summary>
	public static void LaunchBeam( CreationRangedWeapon weapon, GameObject attacker, ProjectileInfo info, float damage, Ray ray )
	{
		var hit = Trace( weapon.Scene, ray.Position, ray.Position + ray.Forward * info.Range, attacker, weapon ).Run();
		hit.Direction = ray.Forward;
		ShowBeam( weapon, hit.EndPosition );
		if ( hit.Hit )
			Hit( hit, info, damage, attacker, weapon.GameObject, weapon.ImpactSounds );
	}

	static void Hit( SceneTraceResult hit, ProjectileInfo info, float damage, GameObject attacker, GameObject weapon, List<ImpactSound> sounds )
	{
		BaseCombatWeapon.ShootBullet( hit, damage, damage * ImpulsePerDamage, attacker, weapon, ["bullet", "arrow"], hitboxTags: false );
		ShowHit( new BaseCombatWeapon.ShotEffect( hit.HitPosition, true, hit.Normal, hit.GameObject, hit.Surface ), hit.Direction, info.StuckModel, hit.Hitbox?.Bone?.Index ?? -1, ImpactSound.Find( sounds, hit.Surface ) );
		if ( info.ExplosionRadius <= 0 )
			return;

		var position = hit.HitPosition + hit.Normal;
		ShowExplosion( position, info.Color, info.ExplosionRadius, info.ExplosionSound );
		if ( info.ExplosionDamage > 0 )
			Blast( hit.Scene, position, info, attacker, weapon, hit.GameObject?.GetComponentInParent<IDamageable>() as Component );
	}

	/// <summary>
	/// Hurt everyone around somewhere who can be seen from there. The engine's own blasts would throw them about.
	/// </summary>
	/// <param name="scene">The scene it's in.</param>
	/// <param name="position">Where it is.</param>
	/// <param name="info">How far it reaches, and how much it hurts.</param>
	/// <param name="attacker">Who's behind it.</param>
	/// <param name="weapon">What it came from.</param>
	/// <param name="victim">Whoever was hit, and has been hurt already, or null.</param>
	static void Blast( Scene scene, Vector3 position, ProjectileInfo info, GameObject attacker, GameObject weapon, Component victim )
	{
		const float PropImpulsePerDamage = 50;

		var hurt = new HashSet<IDamageable>();
		foreach ( var go in scene.FindInPhysics( new Sphere( position, info.ExplosionRadius ) ).ToArray() )
		{
			var target = go.GetComponentInParent<IDamageable>();
			var center = go.GetBounds().Center;
			if ( target is null || target == victim as IDamageable || hurt.Contains( target ) )
				continue;

			var blocked = scene.Trace.Ray( position, center ).WithoutTags( "trigger", "player", "npc", "projectile" ).IgnoreGameObjectHierarchy( go.Root ).Run();
			if ( blocked.Hit )
				continue;

			hurt.Add( target );
			var direction = (center - position).Normal;
			if ( target is Prop && go.GetComponentInParent<Rigidbody>() is { MotionEnabled: true } body )
				body.ApplyImpulse( direction * info.ExplosionDamage * PropImpulsePerDamage );
			var damage = new DamageInfo( info.ExplosionDamage, attacker, weapon ) { Position = center, Origin = position };
			// Games have players thrown about by explosions.
			damage.Tags.Add( "magic" );
			target.OnDamage( damage );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowHit( BaseCombatWeapon.ShotEffect shot, Vector3 direction, Model stuck, int bone, SoundEvent sound )
	{
		if ( Application.IsDedicatedServer )
			return;

		if ( sound is not null )
			Sound.Play( sound, shot.HitPosition );
		BaseCombatWeapon.ImpactPrefab( shot.HitObject, shot.Surface, shot.HitPosition, shot.Normal, direction );
		if ( stuck is null || !shot.HitObject.IsValid() )
			return;

		var go = new GameObject( true, "Stuck" );
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		go.WorldTransform = new Transform( shot.HitPosition + direction * StuckDepth, Rotation.LookAt( direction ) );
		go.AddComponent<ModelRenderer>().Model = stuck;
		go.AddComponent<CreationStuck>().Attach( shot.HitObject, bone );
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = StuckTime;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowExplosion( Vector3 position, Color color, float radius, SoundEvent sound )
	{
		const float FlashTime = 0.4f;

		if ( Application.IsDedicatedServer )
			return;

		if ( sound is not null )
			Sound.Play( sound, position );
		var go = new GameObject( true, "Explosion" );
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		go.WorldPosition = position;
		AddLight( go, new ProjectileInfo { Color = color, LightRadius = radius * 2 } );
		go.AddComponent<CreationFade>().Duration = FlashTime;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowBeam( CreationRangedWeapon weapon, Vector3 end )
	{
		const float BeamTime = 0.35f, Width = 2.5f, Segment = 24, Jitter = 5;
		const int MaxPoints = 48;

		if ( Application.IsDedicatedServer || !weapon.IsValid() || weapon.Spell is not { } spell )
			return;

		var start = weapon.SeenOrigin ?? weapon.WorldPosition;
		int count = Math.Clamp( (int)(start.Distance( end ) / Segment), 2, MaxPoints );
		var points = new List<Vector3>();
		for ( int i = 0; i <= count; i++ )
			points.Add( Vector3.Lerp( start, end, (float)i / count ) + (i == 0 || i == count ? default : Vector3.Random * Jitter) );

		var go = new GameObject( true, "Beam" );
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		go.WorldPosition = end;
		var line = go.AddComponent<LineRenderer>();
		line.UseVectorPoints = true;
		line.VectorPoints = points;
		line.Width = Width;
		line.Color = spell.Color;
		line.Opaque = false;
		line.Additive = true;
		line.CastShadows = false;
		if ( spell.LightRadius > 0 )
			AddLight( go, spell );
		go.AddComponent<CreationFade>().Duration = BeamTime;
	}
}

/// <summary>
/// Something that's stuck in what it hit, and moves along with it.
/// </summary>
[Hide]
public sealed class CreationStuck : Component
{
	GameObject target;
	SkinnedModelRenderer body;
	int bone;
	Transform local;

	internal void Attach( GameObject target, int bone )
	{
		this.target = target;
		this.bone = bone;
		if ( bone >= 0 )
			body = target.GetComponentInChildren<SkinnedModelRenderer>() ?? target.GetComponentInParent<SkinnedModelRenderer>();
		local = Frame.ToLocal( WorldTransform );
	}

	Transform Frame => body.IsValid() && body.Model.Bones.AllBones.ElementAtOrDefault( bone ) is { } found && body.TryGetBoneTransform( found, out var transform )
		? transform.WithScale( 1 ) : target.WorldTransform.WithScale( 1 );

	protected override void OnPreRender()
	{
		if ( target.IsValid() && target.Active )
			WorldTransform = Frame.ToWorld( local );
		else
			GameObject.Destroy();
	}
}

/// <summary>
/// Something that's only seen for a moment.
/// </summary>
[Hide]
public sealed class CreationFade : Component
{
	public float Duration { get; set; } = 1;

	TimeSince age;
	float[] radii;
	LineRenderer line;
	Color color;

	protected override void OnStart()
	{
		age = 0;
		radii = GetComponents<PointLight>().Select( x => x.Radius ).ToArray();
		line = GetComponent<LineRenderer>();
		color = line.IsValid() ? line.Color.Evaluate( 0 ) : default;
	}

	protected override void OnUpdate()
	{
		float left = 1 - age / Duration;
		if ( left <= 0 )
		{
			GameObject.Destroy();
			return;
		}

		int index = 0;
		foreach ( var light in GetComponents<PointLight>() )
			light.Radius = radii[index++] * left;
		if ( line.IsValid() )
			line.Color = color.WithAlphaMultiplied( left );
	}
}
