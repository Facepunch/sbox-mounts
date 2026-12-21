namespace Quake.Mods.Hipnotic;

[Hide]
public sealed class Rubble : Component
{
	[Property] public Model[] Models { get; set; }
	[Property] public int Count { get; set; }
	[Property] public string HitSound { get; set; }

	public void Activate()
	{
		if ( !Networking.IsHost || Models is not { Length: > 0 } ) return;
		for ( int i = 0; i < Count; ++i )
		{
			if ( Game.Random.FromArray( Models ) is not { IsError: false } model ) continue;
			var go = new GameObject( false, "Rubble" ) { WorldPosition = WorldPosition, NetworkMode = NetworkMode.Object };
			go.AddComponent<ModelRenderer>().Model = model;
			var hull = go.AddComponent<SphereCollider>();
			hull.Radius = 1;
			hull.Elasticity = 0.5f;
			var body = go.AddComponent<Rigidbody>();
			body.EnhancedCcd = true;
			body.CollisionEventsEnabled = true;
			body.EnableImpactDamage = false;
			body.LinearDamping = body.AngularDamping = 0;
			if ( Scene.PhysicsWorld.Gravity.z < 0 ) body.GravityScale = -800 / Scene.PhysicsWorld.Gravity.z;
			body.Velocity = new Vector3( Game.Random.Float( -70, 70 ), Game.Random.Float( -70, 70 ), Game.Random.Float( 140, 210 ) );
			body.AngularVelocity = new Vector3( Game.Random.Float(), Game.Random.Float(), Game.Random.Float() ) * (600 * System.MathF.PI / 180);
			go.AddComponent<RubbleContact>().HitSound = HitSound;
			go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = Game.Random.Float( 13, 23 );
			go.Enabled = true;
			if ( Networking.IsActive ) go.NetworkSpawn();
		}
	}
}

[Hide]
public sealed class RubbleContact : Component, Component.ICollisionListener
{
	internal string HitSound;
	private bool hit;

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || hit || !collision.Other.GameObject.IsValid() ) return;
		if ( collision.Other.GameObject.GetComponentInParent<IDamageable>() is not { } target ) return;
		hit = true;
		target.OnDamage( new DamageInfo( 10, GameObject, GameObject ) { Origin = WorldPosition, Position = collision.Contact.Point } );
		if ( HitSound is not null ) MapAudio.Play( HitSound, WorldPosition );
	}
}
