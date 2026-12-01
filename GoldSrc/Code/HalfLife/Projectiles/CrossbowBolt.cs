namespace GoldSrc.HalfLife;

[Hide]
public class CrossbowBolt : NpcProjectile
{
	internal const string ModelAsset = "mount://hl1/valve/models/crossbow_bolt.mdl.vmdl";
	internal virtual bool Explosive => Networking.MaxPlayers > 1;
	internal bool UseTargetDamage { get; set; }
	internal virtual float PlayerDamage => Explosive ? 20 : 10;
	internal virtual string ImpactMount => ModelMount?.Ident ?? "hl1";
	TimeUntil? _detonateAt;
	float _nextBubble = 0.2f;
	[Property] public float RollSpeed { get; set; }
	internal override float Lifetime => Velocity == Vector3.Zero ? float.PositiveInfinity : base.Lifetime;
	internal override void PrepareLaunch() => RollSpeed = 10;

	protected override void OnStart()
	{
		if ( Networking.IsHost ) Age = 0;
		base.OnStart();
	}

	internal override void Guide()
	{
		if ( RollSpeed != 0 ) WorldRotation *= Rotation.FromRoll( RollSpeed * Time.Delta );
		if ( Age < _nextBubble ) return;
		_nextBubble = Age + 0.1f;
		if ( WaterBody.Find( Scene, WorldPosition ).IsValid() ) Bubble( WorldPosition - Velocity * 0.1f, WorldPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Bubble( Vector3 start, Vector3 end ) => Blast.BubbleTrail( Scene, start, end, 1, "Crossbow bubble", ModelMount );

	internal override void HandleContact( SceneTraceResult hit )
	{
		var direction = Velocity.Normal;
		var victim = hit.GameObject?.GetComponentInParent<IDamageable>();
		if ( victim is not null )
		{
			var player = WeaponDamage.IsPlayer( hit.GameObject );
			var tags = new TagSet { "nevergib" };
			if ( !player ) tags.Add( "bullet" );
			var damage = Damage;
			if ( player )
				damage = UseTargetDamage ? WeaponDamage.ForTarget( Shooter, hit.GameObject, 10, 20 ) : PlayerDamage;
			BaseCombatWeapon.ShootBullet( hit, damage, 0, Shooter.IsValid() ? Shooter : GameObject, GameObject, tags );
		}
		WorldPosition = hit.EndPosition + (victim is null ? -direction * 12 : hit.Normal * 2);
		Velocity = Vector3.Zero;
		ImpactEffects( hit.EndPosition, direction, victim is not null, false, ImpactMount );
		if ( TryScheduleDetonation() ) return;

		if ( victim is null && (hit.Body is null || hit.Body.BodyType == PhysicsBodyType.Static) )
		{
			if ( direction != Vector3.Zero ) WorldRotation = Rotation.LookAt( direction ) * Rotation.FromRoll( Game.Random.Float( 0, 360 ) );
			GameObject.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 10;
			Enabled = false;
			return;
		}

		GameObject.Destroy();
	}

	protected bool TryScheduleDetonation()
	{
		if ( !Explosive ) return false;
		_detonateAt = 0.1f;
		return true;
	}

	protected override void OnFixedUpdate()
	{
		if ( _detonateAt is not { } delay )
		{
			base.OnFixedUpdate();
			return;
		}
		if ( delay > 0 ) return;
		Blast.DamageInRadius( GameObject, Shooter, WorldPosition, UseTargetDamage ? 0 : 40, 128, 40, "blast", "alwaysgib" );
		Explode( WorldPosition );
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	protected void Explode( Vector3 position )
	{
		bool water = WaterBody.Find( Scene, position ).IsValid();
		var mount = ModelMount;
		Blast.ExplosionFlash( "Crossbow bolt explosion", position, 1, water, mount );
		if ( mount is not null )
			NpcAudio.Play( mount.NpcAudio.Find( $"weapons/explode{Game.Random.Int( 3, 5 )}.wav" ), position, attenuation: 0.3f );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void ImpactEffects( Vector3 position, Vector3 direction, bool body, bool stick, string mountId = "hl1", string modelPath = null )
	{
		if ( Sandbox.Mounting.Directory.Get( mountId ) is not GameMount mount ) return;
		if ( body )
		{
			NpcAudio.Play( mount.NpcAudio.Find( "weapons/xbow_hitbod" ), position );
			return;
		}
		NpcAudio.Play( mount.NpcAudio.Find( "weapons/xbow_hit1.wav" ), position, Game.Random.Float( 0.95f, 1 ), Game.Random.Float( 0.98f, 1.05f ) );
		if ( !WaterBody.Find( Game.ActiveScene, position ).IsValid() ) StudioSparks.Emit( position, 6 );
		if ( !stick ) return;
		if ( modelPath is null )
		{
			if ( mount.FindMountPath( "models/crossbow_bolt.mdl" ) is not { } path ) return;
			modelPath = mountId == "hl1" ? ModelAsset : $"mount://{mountId}/{path}.vmdl";
		}
		var bolt = new GameObject( false, "Embedded crossbow bolt" );
		bolt.NetworkMode = NetworkMode.Never;
		bolt.WorldPosition = position - direction * 10;
		bolt.WorldRotation = Rotation.LookAt( direction );
		bolt.AddComponent<ModelRenderer>().Model = Model.Load( modelPath );
		bolt.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 5;
		bolt.Enabled = true;
	}
}
