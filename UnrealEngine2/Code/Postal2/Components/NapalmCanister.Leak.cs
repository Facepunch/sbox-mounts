using Sandbox;
using Sandbox.Npcs;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

public sealed partial class NapalmCanister
{
	[Property] public GameObject LeakPrefab { get; set; }
	[Property] public float PourSpeed { get; set; }
	[Property] public float PourLift { get; set; }
	[Property] public float PourVariance { get; set; }
	[Property] public float DripInterval { get; set; }
	[Property] public int ArcSamples { get; set; }
	[Property] public Vector3 StreamAcceleration { get; set; }
	[Property] public GameObject TrailPrefab { get; set; }
	FuelTrail trail;
	ParticleEffect[] stream;
	PlayerController shooter;
	FluidArc arc;

	Vector3 StreamVelocity()
	{
		var dir = (-WorldRotation.Forward + Vector3.Down * 0.3f).Normal;
		var motion = shooter.IsValid() ? shooter.Velocity : Vector3.Zero;
		return FluidPour.Velocity( dir, motion, PourSpeed, PourLift );
	}

	void TraceStream( float dt )
	{
		arc ??= new FluidArc( ArcSamples, WorldPosition );
		var trace = Scene.Trace.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" );
		if ( owner.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( owner );
		var hit = arc.Trace( trace, WorldPosition, StreamVelocity(), StreamAcceleration, DripInterval, dt );
		if ( hit.Hit && hit.Body?.BodyType == PhysicsBodyType.Static )
		{
			if ( !trail.IsValid() || !trail.Extend( hit.HitPosition, hit.Normal ) )
			{
				if ( trail.IsValid() ) trail.Ignite( trail.WorldPosition );
				var patch = TrailPrefab.Clone( hit.HitPosition, Rotation.FromToRotation( Vector3.Up, hit.Normal ) );
				trail = patch.GetComponent<FuelTrail>();
				trail.Begin( owner );
				patch.NetworkSpawn();
			}
			return;
		}
		if ( !hit.GameObject.IsValid() ) return;
		var pawn = hit.GameObject.GetComponentInParent<BaseNpc>()?.GameObject ?? hit.GameObject.GetComponentInParent<PlayerController>()?.GameObject;
		if ( pawn?.GetComponent<IDamageable>() is not { } target ) return;
		var damage = new DamageInfo( 10, owner, GameObject ) { Origin = WorldPosition, Position = hit.HitPosition };
		damage.Tags.Add( "burn" );
		target.OnDamage( damage );
	}

	protected override void OnUpdate()
	{
		if ( !leaking || Application.IsDedicatedServer ) return;
		if ( stream is null )
		{
			var leak = LeakPrefab.Clone( global::Transform.Zero, GameObject );
			stream = leak.GetComponentsInChildren<ParticleEffect>().ToArray();
			shooter = owner?.GetComponent<PlayerController>();
		}
		FluidPour.SetVelocity( stream, StreamVelocity(), PourVariance );
	}
}
