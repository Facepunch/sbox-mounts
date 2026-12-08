using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Weapons;

public class Grenade : Component, Component.ICollisionListener
{
	public record struct FlightSettings( bool Armed, float Speed, float MaxSpeed, float MinimumCharge, float UpRatio, float Spin, float FallAcceleration );
	[Property] public FlightSettings Flight { get; set; }
	[Property] public bool ExplodeOnTouch { get; set; } = true;
	[Property] public float WallBreakSpeed { get; set; } = -1;
	[Property] public float MatchFuse { get; set; }
	[Property] public GameObject Wick { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( UpdateWick ) )] bool matchLit { get; set; }
	[Property] public float Fuse { get; set; }
	[Property] public GameObject ExplosionPrefab { get; set; }
	[Property] public BaseAmmoResource PickupAmmo { get; set; }
	[Property] public float MinimumBounceSpeed { get; set; }
	[Property] public SoundFile BounceSound { get; set; }
	[Property] public GameObject ImpactPuff { get; set; }
	bool bounced;
	TimeUntil? detonation;
	protected GameObject Thrower { get; set; }
	protected bool Settled { get; set; }

	internal void Launch( Vector3 direction, Vector3 ownerVelocity, float charge, GameObject owner, float cookedSeconds )
	{
		StartFuse( owner, cookedSeconds );
		float speed = (Flight.Speed * System.MathF.Max( charge, Flight.MinimumCharge )).Clamp( 0, Flight.MaxSpeed );
		float forward = System.MathF.Max( 0, Vector3.Dot( ownerVelocity, direction ) );
		SetVelocity( direction * (speed + forward * (Flight.Armed ? 0.4f : 1)) + Vector3.Up * (Flight.Armed ? speed * Flight.UpRatio : 0),
			WallBreakSpeed >= 0 && charge == 0 );
	}

	internal void FireRound( GameObject owner, Vector3 velocity, bool impact )
	{
		StartFuse( owner, 0 );
		WallBreakSpeed = impact ? 0 : -1;
		SetVelocity( velocity, false );
	}

	void StartFuse( GameObject owner, float cookedSeconds )
	{
		Thrower = owner;
		// Stock keeps the projectile's default timer if the cooked fuse has already elapsed.
		if ( Fuse > 0 ) detonation = cookedSeconds < Fuse ? Fuse - cookedSeconds : Fuse;
	}

	void SetVelocity( Vector3 velocity, bool upright )
	{
		var body = GetComponent<Rigidbody>();
		if ( Scene.PhysicsWorld.Gravity.Length is > 0 and var gravity )
			body.GravityScale = Flight.FallAcceleration / gravity;
		body.Velocity = velocity;
		float SpinRate() => Game.Random.Float( -Flight.Spin, Flight.Spin );
		if ( upright ) WorldRotation = Rotation.Identity;
		else body.AngularVelocity = new( SpinRate(), SpinRate(), SpinRate() );
	}

	internal void LightByMatch()
	{
		if ( MatchFuse <= 0 ) return;
		matchLit = true;
		detonation = MatchFuse;
	}

	void UpdateWick( bool before, bool after )
	{
		if ( Wick.IsValid() ) Wick.Enabled = Flight.Armed || after;
	}

	protected override void OnFixedUpdate()
	{
		if ( Networking.IsHost && detonation is { } time && time <= 0 ) Explode( WorldPosition );
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed || collision.Other.IsTrigger || !collision.Other.GameObject.IsValid() ) return;
		var other = collision.Other.GameObject;
		var npc = other.GetComponentInParent<BaseNpc>();
		var pawn = npc.IsValid() ? npc.GameObject : other.GetComponentInParent<PlayerController>()?.GameObject;
		if ( !pawn.IsValid() )
		{
			if ( collision.Other.Body?.BodyType == PhysicsBodyType.Static )
			{
				if ( WallBreakSpeed >= 0 && collision.Contact.Speed.Length >= WallBreakSpeed )
				{
					var normal = collision.Contact.Normal;
					if ( Vector3.Dot( normal, WorldPosition - collision.Contact.Point ) < 0 ) normal = -normal;
					Explode( WorldPosition, normal: normal );
					return;
				}
				bounced = true;
				Settled = collision.Contact.Speed.Length < MinimumBounceSpeed
					&& Scene.Trace.Ray( WorldPosition, WorldPosition + Vector3.Down * (100 * Units.InchesPerUnit) )
						.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run().Hit;
				Bounce( collision.Contact.Point, !Settled, Game.Random.Float( 0.96f, 1.04f ) );
			}
			return;
		}
		if ( npc is { Health: <= 0 } || !BaseNpc.IsLiveTarget( pawn ) ) return;
		if ( pawn == Thrower )
		{
			if ( !matchLit && bounced && PickupAmmo is not null && !Networking.IsActive && pawn.GetComponent<BaseInventoryComponent>()?.GiveAmmo( PickupAmmo, 1 ) == 1 )
				GameObject.Destroy();
			return;
		}
		if ( ExplodeOnTouch || matchLit ) Explode( collision.Contact.Point, true, (collision.Contact.Point - pawn.WorldPosition).Normal );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Bounce( Vector3 position, bool playSound, float pitch )
	{
		if ( Application.IsDedicatedServer ) return;
		ImpactPuff.Clone( position );
		if ( playSound && Sound.PlayFile( BounceSound, 1, pitch ) is { } sound && sound.IsValid() ) sound.Position = position;
	}

	protected void Explode( Vector3 position, bool hitPawn = false, Vector3? normal = null )
	{
		if ( GameObject.IsDestroyed ) return;
		detonation = null;
		var blast = ExplosionPrefab.Clone( position, normal is { IsNearZeroLength: false } n ? Rotation.LookAt( n ) * Rotation.FromPitch( 90 ) : Rotation.Identity );
		// GrenadeExplosion checks one stock Actor collision radius below its origin.
		bool ground = !hitPawn && Scene.Trace.Ray( position, position + Vector3.Down * (22 * Units.InchesPerUnit) )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run().Hit;
		if ( !hitPawn && normal is { z: > 0.8f } && blast.GetComponent<MolotovFireColumn>() is { } fire ) fire.IgniteGround( Thrower );
		blast.GetComponent<Explosion>().Ignite( Thrower, hitPawn, ground );
		blast.NetworkSpawn();
		GameObject.Destroy();
	}
}
