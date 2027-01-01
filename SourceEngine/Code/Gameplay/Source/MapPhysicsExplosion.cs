using System;

namespace Source1;

/// <summary>Hammer's env_physexplosion applies an impulse at the source of the blast.</summary>
[Hide]
public sealed class MapPhysicsExplosion : Component, IMapInput
{
	[Flags]
	public enum Options { NoDamage = 1, Horizontal = 4, CheckVisibility = 8 }

	[Property] public Options SpawnFlags { get; set; }
	[Property] public float Magnitude { get; set; }
	[Property] public float Radius { get; set; }
	[Property] public float InnerRadius { get; set; }
	[Property] public List<GameObject> Targets { get; set; }

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) =>
		input.Equals( "Explode", StringComparison.OrdinalIgnoreCase ) ? this.Call( nameof( Explode ) ) : null;

	public void Explode()
	{
		if ( !Networking.IsHost ) return;

		// Zero radius limits the spatial query, but named targets have no distance limit.
		var radius = Radius > 0 ? Radius : Magnitude * 2.5f;
		var targets = Targets ?? Scene.FindInPhysics( new Sphere( WorldPosition, radius ) )
			.Select( hit => hit.GetComponentInParent<Rigidbody>()?.GameObject ).Distinct().ToList();
		foreach ( var target in targets )
		{
			if ( !target.IsValid() || !target.Active ) continue;
			// Apply a single impulse to the nearest part of a jointed prop.
			var body = target.GetComponent<Rigidbody>();
			if ( target.GetComponent<ModelPhysics>() is { } group )
				body = group.Bodies.Select( part => part.Component )
					.Where( b => b.IsValid() && b.PhysicsBody.IsValid() )
					.MinBy( b => b.PhysicsBody.MassCenter.DistanceSquared( WorldPosition ) );
			if ( body is not { MotionEnabled: true, PhysicsBody.IsValid: true } ) continue;
			var center = body.PhysicsBody.GetBounds().Center;
			var origin = SpawnFlags.HasFlag( Options.Horizontal ) ? WorldPosition.WithZ( center.z ) : WorldPosition;
			var delta = center - origin;
			if ( Radius > 0 && delta.Length > Radius ) continue;
			if ( SpawnFlags.HasFlag( Options.CheckVisibility ) )
			{
				var start = WorldPosition + (center - WorldPosition).Normal * InnerRadius;
				var trace = Scene.Trace.Ray( start, center ).IgnoreDynamic().WithoutTags( "trigger" ).Run();
				if ( trace.Hit && trace.GameObject != target ) continue;
			}

			var damage = MathF.Max( Magnitude - delta.Length / 2.5f, 1 );
			var impulse = delta.Normal * Projectile.ExplosiveImpulse( damage );
			if ( SpawnFlags.HasFlag( Options.NoDamage ) )
				PropDamage.ApplyImpulseAt( body.GameObject, origin, impulse );
			else
				PropDamage.ApplyHit( body.GameObject, GameObject, GameObject, origin, center, impulse, damage, [DamageTags.Explosion] );
		}
	}
}
