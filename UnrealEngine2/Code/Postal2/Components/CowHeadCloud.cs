using Sandbox;
using System.Collections.Generic;

namespace UnrealEngine2.Postal2.Weapons;

public class CowHeadCloud : Component
{
	[Property] public float Radius { get; set; }
	[Property] public float DamagePerSecond { get; set; }
	internal GameObject Attacker { get; set; }
	readonly Dictionary<IDamageable, float> distances = new();
	protected virtual float DamageRadius => Radius;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		float radius = DamageRadius;
		if ( radius <= 0 ) return;
		var center = WorldPosition;
		foreach ( var obj in Scene.FindInPhysics( new Sphere( center, radius ) ) )
		{
			if ( obj.GetComponentInParent<IDamageable>() is not { } target ) continue;
			var point = obj.GetComponent<Collider>()?.GetWorldBounds().ClosestPoint( center ) ?? obj.WorldPosition;
			float distance = center.Distance( point );
			if ( !distances.TryGetValue( target, out var previous ) || distance < previous ) distances[target] = distance;
		}
		foreach ( var (target, distance) in distances )
		{
			float amount = DamagePerSecond * Time.Delta * (1 - distance / radius);
			if ( amount < 0.5f || target is not Component component || !component.IsValid() ) continue;
			var hit = new DamageInfo( System.Math.Max( 1, (int)amount ), Attacker, GameObject ) { Origin = center, Position = component.WorldPosition };
			hit.Tags.Add( "poison" );
			target.OnDamage( hit );
		}
		distances.Clear();
	}
}
