using Sandbox;
using System.Collections.Generic;

namespace UnrealEngine2.Postal2.Weapons;

public sealed partial class FuelTrail
{
	[Property] public float DamagePerSecond { get; set; }
	[Property] public float BurnRadius { get; set; }
	[Property] public float BurnHeight { get; set; }
	[Property] public float BurnLifetime { get; set; }
	GameObject attacker;
	readonly HashSet<IDamageable> victims = new();

	internal bool Cool( Vector3 point, float amount )
	{
		if ( ignitionAge < 0 || extinguishedAt >= 0 || BurnElapsed >= BurnLifetime ) return false;
		var start = fromEnd ? WorldPosition + extent : WorldPosition;
		var direction = fromEnd ? -extent.Normal : extent.Normal;
		float length = System.MathF.Min( extent.Length, BurnElapsed * FlameSpeed );
		var offset = point - start;
		offset -= direction * offset.Dot( direction ).Clamp( 0, length );
		if ( System.MathF.Abs( offset.z ) > BurnHeight || offset.WithZ( 0 ).LengthSquared > BurnRadius * BurnRadius ) return false;

		cooling += amount;
		if ( cooling >= FireHealth ) extinguishedAt = age;
		return true;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || ignitionAge < 0 || extinguishedAt >= 0 ) return;
		float elapsed = age - ignitionAge;
		if ( elapsed < 0 || elapsed >= BurnLifetime ) return;
		var start = fromEnd ? WorldPosition + extent : WorldPosition;
		var direction = fromEnd ? -extent.Normal : extent.Normal;
		float length = System.MathF.Min( extent.Length, elapsed * FlameSpeed );
		var end = start + direction * length;
		if ( length >= extent.Length )
		{
			if ( Pool.IsValid() ) Pool.Ignite( attacker );
			Pool = null;
			if ( previous.IsValid() ) previous.Ignite( end );
			if ( nextTrail.IsValid() ) nextTrail.Ignite( end );
			previous = nextTrail = null;
		}
		var margin = new Vector3( BurnRadius, BurnRadius, BurnHeight );
		var area = new BBox( start - margin, start + margin ).AddPoint( end - margin ).AddPoint( end + margin );
		foreach ( var obj in Scene.FindInPhysics( area ) )
		{
			var target = obj.GetComponentInParent<IDamageable>();
			if ( target is null || victims.Contains( target ) ) continue;
			var bounds = obj.GetComponent<Collider>()?.GetWorldBounds() ?? new BBox( obj.WorldPosition, obj.WorldPosition );
			var origin = start + direction * (bounds.Center - start).Dot( direction ).Clamp( 0, length );
			var point = bounds.ClosestPoint( origin );
			var offset = point - origin;
			if ( System.MathF.Abs( offset.z ) > BurnHeight || offset.WithZ( 0 ).LengthSquared > BurnRadius * BurnRadius ) continue;
			victims.Add( target );
			var damage = new DamageInfo( DamagePerSecond * Time.Delta, attacker, GameObject ) { Origin = origin, Position = point };
			damage.Tags.Add( "burn" );
			target.OnDamage( damage );
		}
		victims.Clear();
	}
}
