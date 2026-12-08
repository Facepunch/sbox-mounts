using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class ThrownScissors : Component, Component.IDamageable
{
	public record struct FlightSettings( float Speed, float MaxSpeed, float TossZ, Vector3 Acceleration, float Radius, int BounceLimit, float Lifetime );
	[Property] public FlightSettings Flight { get; set; }
	[Property] public float Damage { get; set; }
	[Property] public float MultiplayerDamage { get; set; }
	[Property] public float Momentum { get; set; }
	[Property] public SoundFile BodySound { get; set; }
	[Property] public SoundFile WallSound { get; set; }
	[Property] public SoundFile BounceSound { get; set; }
	[Property] public GameObject BounceEffect { get; set; }
	[Property] public GameObject StickEffect { get; set; }
	[Property] public GameObject SmokeEffect { get; set; }
	[Property] public float PickupRadius { get; set; }
	[Property] public int PickupAmount { get; set; }
	internal GameObject Pickup { get; set; }
	GameObject thrower;
	Vector3 velocity;
	TimeUntil expires;
	TimeSince launched;
	int lastBounceWindow = -1;
	int bounces;

	internal void Launch( GameObject owner, Vector3 direction, Vector3 ownerVelocity )
	{
		thrower = owner;
		velocity = direction * (Flight.Speed + 0.4f * System.MathF.Max( 0, Vector3.Dot( direction, ownerVelocity ) )) + Vector3.Up * Flight.TossZ;
		WorldRotation = Rotation.LookAt( -velocity );
		expires = Flight.Lifetime;
		launched = 0;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( expires <= 0 ) { GameObject.Destroy(); return; }
		velocity = (velocity + Flight.Acceleration * Time.Delta).ClampLength( Flight.MaxSpeed );
		var end = WorldPosition + velocity * Time.Delta;
		var trace = Scene.Trace.Ray( WorldPosition, end ).Radius( Flight.Radius ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).UseHitboxes();
		if ( thrower.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( thrower );
		var hit = trace.Run();
		WorldPosition = hit.EndPosition;
		WorldRotation = Rotation.LookAt( -velocity );
		if ( !hit.Hit ) return;
		if ( hit.GameObject.GetComponentInParent<IDamageable>() is not null )
		{
			var flesh = hit.GameObject.GetComponentInParent<BaseNpc>() is not null || hit.GameObject.GetComponentInParent<PlayerController>() is not null;
			BaseCombatWeapon.ShootBullet( hit, Networking.IsActive ? MultiplayerDamage : Damage, Momentum, thrower, GameObject, ["slash"], hitboxTags: false );
			PlayImpact( flesh ? Impact.Body : Impact.Object, hit.HitPosition, hit.Normal );
		}
		else
		{
			// Retail allows one counted bounce per 1.5-second interval starting at launch.
			int window = (int)(launched / 1.5f);
			if ( window != lastBounceWindow )
			{
				bounces++;
				lastBounceWindow = window;
			}
			if ( bounces < Flight.BounceLimit || hit.Body?.BodyType == PhysicsBodyType.Dynamic )
			{
				PlayImpact( Impact.Bounce, hit.HitPosition, hit.Normal );
				velocity = Vector3.Reflect( velocity, hit.Normal );
				return;
			}
			if ( Pickup.IsValid() )
			{
				var item = Pickup.Clone( WorldPosition - hit.Normal * (2 * PickupRadius), WorldRotation );
				var weapon = item.GetComponent<ScissorsWeapon>();
				weapon.StartingAmmo = PickupAmount;
				weapon.PickupRenderer.Model = GetComponent<ModelRenderer>().Model;
				var collider = item.GetComponent<BoxCollider>();
				collider.Center = Vector3.Zero;
				collider.Scale = Vector3.One * (2 * PickupRadius);
				item.GetComponent<Rigidbody>().MotionEnabled = false;
			}
			PlayImpact( Impact.Stick, hit.HitPosition, hit.Normal );
		}
		GameObject.Destroy();
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed || launched < 0.01f ) return;
		if ( !hit.Tags.Has( "bullet" ) && !hit.Tags.Has( "buckshot" ) && !hit.Tags.Has( "blunt" ) && !hit.Tags.Has( "slash" ) ) return;
		if ( Networking.IsActive && hit.Attacker.IsValid() && (hit.Attacker.GetComponent<PlayerController>().IsValid() || hit.Attacker.GetComponent<BaseNpc>().IsValid()) )
			thrower = hit.Attacker;
		var momentum = hit.Impulse.GetValueOrDefault();
		velocity = momentum + Vector3.Random.Normal * (0.1f * momentum.Length);
		PlayImpact( Impact.Deflect, WorldPosition, (hit.Position - WorldPosition).Normal );
	}

	public enum Impact : byte { Body, Object, Bounce, Stick, Deflect }

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayImpact( Impact impact, Vector3 position, Vector3 normal )
	{
		if ( Application.IsDedicatedServer ) return;
		var rotation = Rotation.LookAt( normal );
		if ( impact == Impact.Bounce ) BounceEffect?.Clone( position, rotation );
		if ( impact is Impact.Stick or Impact.Deflect ) StickEffect?.Clone( position, rotation );
		if ( impact == Impact.Stick ) SmokeEffect?.Clone( position, rotation );
		var sound = impact switch { Impact.Body => BodySound, Impact.Bounce or Impact.Deflect => BounceSound, _ => WallSound };
		if ( sound is null ) return;
		var pitch = impact is Impact.Bounce or Impact.Stick or Impact.Deflect ? Game.Random.Float( 0.96f, 1.04f ) : 1;
		var handle = Sound.PlayFile( sound, pitch: pitch );
		if ( handle.IsValid() ) handle.Position = position;
	}
}
