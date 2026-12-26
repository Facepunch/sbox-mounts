using System;

namespace Respawn;

public abstract partial class Projectile
{
	public enum BlastMode { PropFalloff, Traced, Direct }
	protected internal virtual BlastMode Blast => BlastMode.PropFalloff;
	internal virtual bool IgnitesPropsOnBlast => Blast != BlastMode.Direct;

	internal static float ExplosiveImpulse( float damage ) => DamageForce.FromDamage( MathF.Min( damage, 100 ) ) * Random.Shared.Float( 0.85f, 1.15f );
	protected virtual float BlastImpulse( GameObject target, float damage ) => ExplosiveImpulse( damage );

	protected void ApplyBlast()
	{
		UnderwaterBlast = IsBlastUnderwater();
		if ( Radius <= 0 || Damage <= 0 ) return;
		var origin = WorldPosition + Vector3.Up;
		var targets = new HashSet<GameObject>();
		foreach ( var hit in Scene.FindInPhysics( new Sphere( origin, Radius ) ) )
		{
			var victim = hit.GetComponentInParent<Component.IDamageable>() as Component;
			var body = hit.GetComponentInParent<Rigidbody>();
			if ( victim.IsValid() ) targets.Add( victim.GameObject );
			if ( body.IsValid() && body.MotionEnabled ) targets.Add( body.GameObject );
		}

		foreach ( var target in targets )
		{
			if ( !target.IsValid() || target == GameObject ) continue;
			var prop = target.GetComponent<Prop>();
			var bounds = prop.IsValid() && prop.Model.IsValid() ? prop.Model.PhysicsBounds.Transform( target.WorldTransform ) : target.GetBounds();
			if ( SourceWaterMap.IsUnderwater( Scene, bounds.Center.WithZ( UnderwaterBlast ? bounds.Mins.z : bounds.Maxs.z ) ) != UnderwaterBlast ) continue;
			var center = bounds.Center;
			var damage = BlastDamageAt( target, origin, center, out var position );
			var direction = (center - origin).Normal;
			if ( damage <= 0 ) continue;
			var impulse = direction * BlastImpulse( target, damage );
			if ( prop?.Model?.GetData<PropDamageModifiers>() is { } modifiers )
			{
				damage *= modifiers.Explosive;
				if ( Blast == BlastMode.Traced && prop.IsProxy && (IgnitesPropsOnBlast || modifiers.ResistLethalBlast)
					&& !modifiers.FireResistant && damage >= 1 && (int)damage < prop.Health )
					PropFire.Ignite( prop );
			}
			if ( target.Network.IsProxy ) RemoteBlastHit( target, origin, position, damage, impulse );
			else ApplyBlastHit( target, origin, position, damage, impulse );
		}
	}

	protected virtual float BlastDamageAt( GameObject target, Vector3 origin, Vector3 center, out Vector3 position )
	{
		var trace = Scene.Trace.Ray( origin, center ).WithoutTags( "trigger", "debris" ).IgnoreGameObjectHierarchy( GameObject );
		var hit = trace.Run();
		position = hit.StartedSolid ? origin : hit.EndPosition;
		var transmission = 1f;
		if ( hit.Hit && hit.GameObject.IsValid() && !target.IsDescendant( hit.GameObject ) )
		{
			if ( trace.WithTag( "world" ).Run().Hit ) return 0;
			var blocker = hit.GameObject.GetComponentInParent<Rigidbody>();
			transmission = blocker.IsValid() ? 1 - (blocker.Mass / 350).Clamp( 0, 1 ) : 0.75f;
			position = center;
		}

		return Damage * (1 - origin.Distance( position ) / Radius) * transmission;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void RemoteBlastHit( GameObject target, Vector3 origin, Vector3 position, float damage, Vector3 impulse )
	{
		if ( target.IsValid() && (Networking.IsHost || !target.Network.IsProxy) )
			ApplyBlastHit( target, origin, position, damage, impulse );
	}

	void ApplyBlastHit( GameObject target, Vector3 origin, Vector3 position, float damage, Vector3 impulse )
	{
		var body = target.GetComponent<Rigidbody>();
		if ( body.IsValid() && !body.IsProxy && body.MotionEnabled )
			body.ApplyImpulseAt( origin, impulse );

		var info = new DamageInfo { Damage = damage, Origin = origin, Position = position, Impulse = impulse, Weapon = GameObject, Attacker = Attacker.IsValid() ? Attacker : GameObject };
		info.Tags.Add( DamageTags.Explosion );
		foreach ( var victim in target.GetComponents<Component.IDamageable>() ) victim.OnDamage( info );
	}
}
