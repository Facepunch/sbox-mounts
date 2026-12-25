using Sandbox;
using System.Linq;

namespace SourceEngine2.CounterStrike2;

[Hide]
public sealed class BombSite : Component
{
	[Property] public string DamagePath { get; set; }

	internal static bool CanPlant( PlayerController player, out BombSite site )
	{
		site = null;
		if ( !player.IsValid() || !player.IsOnGround ) return false;
		var ground = player.GroundObject;
		if ( ground.IsValid() && (ground.GetComponentInParent<PlayerController>().IsValid()
			|| ground.GetComponentInParent<Rigidbody>() is { MotionEnabled: true }) ) return false;

		// Sandbox levels without authored sites still allow planting on solid ground.
		var restricted = false;
		foreach ( var target in player.Scene.GetAll<BombSite>() )
		{
			restricted = true;
			var trigger = target.GetComponent<ModelCollider>();
			if ( !trigger.IsValid() || !trigger.Touching.Contains( player.BodyCollider ) && !trigger.Touching.Contains( player.FeetCollider ) ) continue;
			site = target;
			return true;
		}
		return !restricted;
	}

	internal bool Blast( DamageInfo info, Vector3 origin, float radius )
	{
		if ( GameResource.Load<BombDamage>( DamagePath ) is not { IsError: false } data ) return false;
		var map = GameObject.Parent.WorldTransform;
		var index = data.FindSite( LocalTransform.PointToWorld( GetComponent<ModelCollider>().Model.PhysicsBounds.Center ) );
		if ( index < 0 ) return false;

		info.Origin = origin;
		foreach ( var victim in Scene.GetAll<IDamageable>().ToArray() )
		{
			if ( victim is not Component target || !target.IsValid() ) continue;
			info.Position = target.WorldPosition;
			var damage = data.Sample( index, map.PointToLocal( info.Position ) );
			if ( damage is null )
			{
				// The bake only covers walkable surfaces. For airborne targets use the floor below.
				var floor = Scene.Trace.Ray( info.Position, info.Position + Vector3.Down * radius ).IgnoreDynamic()
					.IgnoreGameObjectHierarchy( target.GameObject ).WithoutTags( "trigger" ).Run();
				if ( floor.Hit ) damage = data.Sample( index, map.PointToLocal( floor.EndPosition ) );
			}
			if ( damage is not > 0 ) continue;
			info.Damage = damage.Value;
			Projectile.ApplyDamage( victim, info );
		}
		return true;
	}
}
