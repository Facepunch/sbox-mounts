using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public abstract class ThrownMeleeWeapon : Component
{
	protected GameObject shooter;
	GameObject pickup, wake, alert;
	int bloodStage;
	[Property] public GameObject WakePrefab { get; set; }
	[Property] public GameObject SparkPrefab { get; set; }
	[Property] public GameObject SmokePrefab { get; set; }
	protected string wallSound, bodySound, bounceSound;
	protected Vector3 velocity;
	float radius, spin, gravity;
	protected float roll, damage, momentum;
	protected float flightInterval;
	protected TimeUntil falling;
	TimeSince launched;

	internal void Launch( WindupMeleeWeapon weapon, GameObject attacker, GameObject item, Vector3 direction )
	{
		WakePrefab = weapon.WakePrefab;
		SparkPrefab = weapon.SparkPrefab;
		SmokePrefab = weapon.SmokePrefab;
		bounceSound = weapon.BounceSoundPath;
		wallSound = weapon.ThrowWallSoundPath;
		bodySound = weapon.ThrowBodySoundPath;
		var flight = GameObject.AddComponent<ProjectileFlightSound>();
		flight.SamplePath = weapon.FlightSoundPath;
		flight.Interval = weapon.FlightSoundInterval;
		flight.Pitch = FlightPitch;
		shooter = attacker;
		pickup = item;
		bloodStage = weapon.BloodStage;
		ApplyBlood( GetComponent<ModelRenderer>(), weapon );
		float moving = weapon.Holder is PlayerController player ? Vector3.Dot( player.Velocity, direction ) : 0;
		velocity = direction * (weapon.ThrowSpeed + 0.4f * System.MathF.Max( moving, 0 ));
		radius = weapon.ThrowRadius;
		spin = weapon.Spin;
		gravity = weapon.FallAcceleration;
		flightInterval = weapon.FlightInterval;
		falling = 0.2f + weapon.FlightTime;
		launched = 0;
		damage = Networking.IsActive ? weapon.ThrowMultiplayerDamage : weapon.ThrowDamage;
		momentum = weapon.ThrowMomentum;
		Orient();
		alert = ProjectileAlert.Attach( GameObject, shooter, weapon.AlertSize );
	}

	protected override void OnStart()
	{
		if ( !Application.IsDedicatedServer && WakePrefab.IsValid() )
			wake = WakePrefab.Clone( global::Transform.Zero, GameObject );
	}

	protected override void OnUpdate()
	{
		if ( wake.IsValid() ) wake.WorldRotation = WakeRotation;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		float dt = Time.Delta;
		if ( falling <= 0 ) velocity.z += gravity * dt;
		var trace = Scene.Trace.Ray( WorldPosition, WorldPosition + velocity * dt ).Radius( radius ).UseHitboxes().WithoutTags( "trigger" );
		if ( IgnoreThrower && shooter.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( shooter );
		var hit = FilterTrace( trace ).Run();
		WorldPosition = hit.EndPosition;
		roll += spin * dt;
		Orient();
		if ( alert.IsValid() ) alert.WorldRotation = Rotation.Identity;
		if ( !hit.Hit ) return;

		var defender = hit.GameObject.GetComponentInParent<Npcs.MountedPawn>();
		if ( defender.IsValid() && defender.TryCatchProjectile( GetComponent<ModelRenderer>(), pickup ) )
		{
			GameObject.Destroy();
			return;
		}
		bool blocked = defender.IsValid() && defender.BlocksMeleeFrom( WorldPosition );
		if ( blocked ) velocity = -velocity;
		OnImpact( hit, blocked, blocked ? (defender.CollisionCenter - WorldPosition).Normal : hit.Normal );
	}

	protected virtual SceneTrace FilterTrace( SceneTrace trace ) => trace;

	protected abstract void OnImpact( SceneTraceResult hit, bool blocked, Vector3 normal );

	protected void AddBlood( SceneTraceResult hit )
	{
		if ( Networking.IsActive || !Weapon.IsFlesh( hit.Surface ) ) return;
		var weapon = pickup.GetComponent<BloodMeleeWeapon>();
		if ( bloodStage >= weapon.BloodSkins.Length ) return;
		bloodStage++;
		ApplyBlood( GetComponent<ModelRenderer>(), weapon );
	}

	void ApplyBlood( ModelRenderer renderer, BloodMeleeWeapon weapon )
	{
		if ( bloodStage > 0 && bloodStage <= weapon.BloodSkins.Length )
			renderer.Materials.SetOverride( weapon.WorldBloodSlot, weapon.BloodSkins[bloodStage - 1] );
	}

	protected void Drop( Vector3 launch )
	{
		var recovered = pickup.Clone( WorldPosition );
		var weapon = recovered.GetComponent<BloodMeleeWeapon>();
		weapon.BloodStage = bloodStage;
		ApplyBlood( weapon.PickupRenderer, weapon );
		recovered.GetComponent<Rigidbody>().Velocity = launch;
		recovered.NetworkSpawn();
		GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	protected void PlayImpact( Vector3 position, Vector3 normal, bool spark, bool smoke, string samplePath, float pitch )
	{
		if ( Application.IsDedicatedServer ) return;
		var rotation = Rotation.LookAt( normal );
		if ( spark ) SparkPrefab?.Clone( position, rotation );
		if ( smoke ) SmokePrefab?.Clone( position, rotation );
		if ( SoundFile.Load( samplePath ) is not { } sample ) return;
		var sound = Sound.PlayFile( sample, 1, pitch );
		if ( sound.IsValid() ) sound.Position = position;
	}

	protected virtual bool IgnoreThrower => launched < 0.2f;
	protected virtual float FlightPitch => 0.7f;
	protected virtual Rotation WakeRotation => Rotation.FromYaw( 2000f * 360 / 65536 ) * Rotation.LookAt( WorldRotation.Forward );
	protected virtual void Orient() => WorldRotation = Rotation.FromYaw( -90 ) * Rotation.LookAt( -velocity ) * Rotation.FromRoll( roll );
}
