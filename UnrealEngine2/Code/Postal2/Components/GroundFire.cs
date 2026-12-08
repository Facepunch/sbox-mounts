using Sandbox;
using System.Collections.Generic;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class GroundFire : Component
{
	[Property] public int FireDetail { get; set; }
	[Property] public GameObject Ignition { get; set; }
	[Property] public GameObject Ring { get; set; }
	[Property] public GameObject Puddle { get; set; }
	[Property] public float SpreadRadius { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public float GrowthTime { get; set; }
	[Property] public float CheckTime { get; set; }
	[Property] public float Lifetime { get; set; }
	[Property] public float FadeTime { get; set; }
	[Property] public float WaitAfterFade { get; set; }
	[Property] public SoundPointComponent BurningSound { get; set; }
	[Property] public float DamagePerSecond { get; set; }
	[Sync( SyncFlags.FromHost )] float radius { get; set; }
	[Sync( SyncFlags.FromHost )] TimeSince age { get; set; }
	GameObject attacker;
	static readonly Vector3[] SpreadDirections = [Vector3.Forward, Vector3.Backward, Vector3.Right, Vector3.Left];
	int nextDirection;
	ParticleRingEmitter ringEmitter, puddleEmitter;
	ParticleEffect particles;
	Vector2 verticalSpeed;
	float emissionRate;
	readonly HashSet<IDamageable> victims = new();
	float BurnAge => age - SpreadDirections.Length * CheckTime;

	internal bool ContainsFire( Vector3 point )
	{
		float elapsed = BurnAge;
		if ( elapsed < 0 || elapsed >= Lifetime ) return false;
		float reach = radius * (elapsed / GrowthTime).Clamp( 0, 1 ) + 10 * Units.InchesPerUnit;
		var offset = point - WorldPosition;
		return System.MathF.Abs( offset.z ) <= reach && offset.WithZ( 0 ).LengthSquared < reach * reach;
	}

	internal void Ignite( GameObject owner )
	{
		attacker = owner;
		age = 0;
		radius = SpreadRadius;
		CheckEdges();
	}

	internal void IgnitePool( GameObject owner, float size, float growth )
	{
		attacker = owner;
		age = 0;
		radius = size;
		GrowthTime = growth;
		nextDirection = SpreadDirections.Length;
	}

	void CheckEdges()
	{
		while ( nextDirection < SpreadDirections.Length && age >= nextDirection * CheckTime )
			CheckGround( SpreadDirections[nextDirection++] );
	}

	void CheckGround( Vector3 direction )
	{
		const float minimum = 50 * Units.InchesPerUnit;
		if ( radius <= minimum ) return;
		var origin = WorldPosition;
		var trace = Scene.Trace.WithoutTags( "trigger" );
		var edge = origin + direction * radius;
		var hit = trace.Ray( origin, edge ).Run();
		if ( !hit.Hit )
		{
			var below = edge + Vector3.Down * (40 * Units.InchesPerUnit);
			if ( trace.Ray( edge, below ).Run().Hit ) return;
			hit = trace.Ray( below, origin ).Run();
		}
		radius = hit.Hit ? System.MathF.Max( minimum, (hit.EndPosition - origin).WithZ( 0 ).Length ) : minimum;
	}

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || age >= GrowthTime ) return;
		if ( Ignition is not null && age < 0.25f ) PlayIgnition();
		ringEmitter = Ring.Clone( WorldPosition ).GetComponentInChildren<ParticleRingEmitter>();
		ringEmitter.Duration = GrowthTime - age;
		ringEmitter.Radius = radius * ((float)age / GrowthTime).Clamp( 0, 1 );
	}

	void PlayIgnition()
	{
		var flare = Ignition.Clone( global::Transform.Zero, GameObject );
		var particles = flare.GetComponentInChildren<ParticleEffect>();
		var box = flare.GetComponentInChildren<ParticleBoxEmitter>();
		int fullCount = (int)(0.45f * radius / Units.InchesPerUnit);
		particles.MaxParticles = System.Math.Max( 1, fullCount / System.Math.Max( 1, 10 - FireDetail ) );
		box.Rate = 4 * particles.MaxParticles;
		box.Duration = 0.25f - age;
		// Only the upper face rises as the pool grows.
		float rise = radius / 8;
		box.Size = new Vector3( 1.4f * radius, 1.4f * radius, box.Size.z + rise );
		box.LocalPosition += Vector3.Up * (rise * 0.5f);
	}

	protected override void OnFixedUpdate()
	{
		if ( Networking.IsHost && nextDirection < SpreadDirections.Length ) CheckEdges();
		if ( ringEmitter.IsValid() ) ringEmitter.Radius = radius * ((float)age / GrowthTime).Clamp( 0, 1 );
		float elapsed = BurnAge;
		if ( elapsed < 0 ) return;
		if ( elapsed >= Lifetime + FadeTime + WaitAfterFade )
		{
			if ( Networking.IsHost ) GameObject.Destroy();
			return;
		}
		float spread = radius * (elapsed / GrowthTime).Clamp( 0, 1 );
		if ( !Application.IsDedicatedServer ) UpdatePuddle( elapsed, spread );
		if ( !Networking.IsHost || elapsed >= Lifetime || spread <= 0 ) return;
		var origin = WorldPosition;
		foreach ( var obj in Scene.FindInPhysics( new Sphere( origin, spread ) ) )
		{
			var target = obj.GetComponent<IDamageable>() ?? obj.GetComponentInParent<IDamageable>();
			if ( target is not Component component || victims.Contains( target ) ) continue;
			var point = obj.GetComponent<Collider>()?.GetWorldBounds().ClosestPoint( origin ) ?? component.WorldPosition;
			float amount = DamagePerSecond * Time.Delta * (1 - point.Distance( origin ) / spread);
			if ( amount <= 0 ) continue;
			var hit = Scene.Trace.Ray( origin, point ).WithoutTags( "trigger" ).IgnoreGameObjectHierarchy( component.GameObject ).Run();
			if ( hit.Hit ) continue;
			victims.Add( target );
			var damage = new DamageInfo( amount, attacker, GameObject ) { Origin = origin, Position = point };
			damage.Tags.Add( "burn" );
			target.OnDamage( damage );
		}
		victims.Clear();
	}

	void UpdatePuddle( float elapsed, float spread )
	{
		if ( elapsed >= Lifetime + FadeTime )
		{
			if ( puddleEmitter.IsValid() ) puddleEmitter.Enabled = false;
			return;
		}

		if ( !puddleEmitter.IsValid() )
		{
			var puddle = Puddle.Clone( global::Transform.Zero, GameObject );
			puddleEmitter = puddle.GetComponentInChildren<ParticleRingEmitter>();
			particles = puddle.GetComponent<ParticleEffect>();
			var z = particles.InitialVelocity.Z;
			verticalSpeed = new( z.Constants.x, z.Constants.y );
			particles.MaxParticles = (int)System.MathF.Max( 40, radius / Units.InchesPerUnit - 40 );
			emissionRate = particles.MaxParticles * 1.3f;
			puddleEmitter.Rate = emissionRate;
			BurningSound.Enabled = true;
		}
		puddleEmitter.Radius = new( 0, spread );
		if ( elapsed < Lifetime ) return;
		float fraction = (elapsed - Lifetime) / FadeTime;
		puddleEmitter.Rate = emissionRate * (1 - 0.5f * fraction);
		var velocity = particles.InitialVelocity;
		float drop = verticalSpeed.x * fraction;
		velocity.Z = new( verticalSpeed.x - drop, verticalSpeed.y - drop );
		particles.InitialVelocity = velocity;
	}
}
