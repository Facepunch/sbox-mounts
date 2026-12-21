namespace Quake;

[Hide]
public sealed class LavaVent : Component
{
	[Property] public Model Ball { get; set; }
	[Property] public float Speed { get; set; }
	private TimeUntil next;

	protected override void OnStart() => next = Game.Random.Float( 0, 5 );

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || next > 0 || !Ball.IsValid() ) return;
		next = Game.Random.Float( 3, 8 );
		var go = new GameObject( false, "Fireball" ) { WorldPosition = WorldPosition, NetworkMode = NetworkMode.Object };
		go.Tags.Add( "projectile" );
		go.AddComponent<TrailModelRenderer>().Model = Ball;
		go.AddComponent<SphereCollider>().Radius = 1;
		var body = go.AddComponent<Rigidbody>();
		body.EnhancedCcd = true;
		body.CollisionEventsEnabled = true;
		body.EnableImpactDamage = false;
		body.LinearDamping = 0;
		if ( Scene.PhysicsWorld.Gravity.z < 0 ) body.GravityScale = -800 / Scene.PhysicsWorld.Gravity.z;
		body.Velocity = new Vector3( Game.Random.Float( -50, 50 ), Game.Random.Float( -50, 50 ), Speed + Game.Random.Float( 0, 200 ) );
		go.AddComponent<LavaContact>();
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 5;
		go.Enabled = true;
		if ( Networking.IsActive ) go.NetworkSpawn();
	}
}

[Hide]
public sealed class LavaContact : Component, Component.ICollisionListener
{
	private bool spent;


	void ICollisionListener.OnCollisionStart( Collision hit )
	{
		if ( !Networking.IsHost || spent ) return;
		spent = true;
		if ( hit.Other.GameObject.IsValid() )
			hit.Other.GameObject.GetComponentInParent<IDamageable>()?.OnDamage( new DamageInfo( 20, GameObject, GameObject )
				{ Origin = WorldPosition, Position = hit.Contact.Point, Tags = ["burn"] } );
		GameObject.Destroy();
	}
}
