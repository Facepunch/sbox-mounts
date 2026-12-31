using System;

namespace SithEngine;

[Title( "Sith Breakable" )]
[Category( "Sith Engine" )]
[Icon( "broken_image" )]
[Library( "sith_breakable" )]
public sealed class SithBreakable : Component, Component.IDamageable
{
	[Property] public float Health { get; set; } = 40f;
	[Property] public string BreakSoundUrl { get; set; }
	[Property] public string BrokenModelUrl { get; set; }
	[Property] public bool Explodes { get; set; } = false;
	[Property] public float ExplosionDamage { get; set; } = 30f;
	[Property] public float ExplosionRadius { get; set; } = 128f;
	[Property] public float ExplosionForce { get; set; } = 250f;
	[Property] public string ExplosionMaterialUrl { get; set; }

	private bool _broken;

	public void OnDamage( in DamageInfo damage )
	{
		if ( _broken )
			return;

		// Match actor_cr.cog: minor glancing impact (< 1) doesn't detonate the crate, real hits accumulate cleanly.
		Health -= MathF.Max( 0f, damage.Damage );
		if ( Health > 0f )
			return;

		_broken = true;
		var origin = WorldPosition + Vector3.Up * 12f;

		SithMount.PlaySoundAtPosition( BreakSoundUrl, origin );

		if ( Explodes )
		{
			var fxGo = new GameObject( true, "SithExplosion" ) { WorldPosition = origin };
			var fx = fxGo.AddComponent<SithExplosionEffect>();
			fx.ExplosionMaterialUrl = ExplosionMaterialUrl;

			DealRadialExplosionDamage( origin );
		}

		if ( !string.IsNullOrWhiteSpace( BrokenModelUrl ) &&
			Model.Load( BrokenModelUrl ) is { IsError: false } brokenModel &&
			Components.Get<ModelRenderer>() is { } renderer )
		{
			renderer.Model = brokenModel;
			if ( Components.Get<ModelCollider>() is { } col )
				col.Model = brokenModel;
			return;
		}

		GameObject.Destroy();
	}

	private void DealRadialExplosionDamage( Vector3 origin )
	{
		float radius = MathF.Max( 16f, ExplosionRadius );
		float radiusSq = radius * radius;

		if ( ExplosionDamage > 0f )
		{
			var targets = Scene.GetAllComponents<Component.IDamageable>().ToArray();
			foreach ( var target in targets )
			{
				if ( target is not Component comp || !comp.IsValid() || comp.GameObject == GameObject )
					continue;

				var dist = comp.WorldPosition.Distance( origin );
				if ( dist > radius )
					continue;

				float falloff = 1f - (dist / radius);
				float dealt = ExplosionDamage * falloff;
				if ( dealt <= 0.5f )
					continue;

				var info = new DamageInfo( dealt, GameObject, GameObject )
				{
					Position = comp.WorldPosition
				};
				info.Tags.Add( "blast" );
				info.Tags.Add( "aoe" );
				target.OnDamage( info );
			}
		}

		if ( ExplosionForce > 0f )
		{
			foreach ( var rb in Scene.GetAllComponents<Rigidbody>() )
			{
				if ( !rb.IsValid() || !rb.MotionEnabled || rb.GameObject == GameObject )
					continue;

				var delta = rb.WorldPosition - origin;
				float distSq = delta.LengthSquared;
				if ( distSq > radiusSq || distSq < 1e-4f )
					continue;

				float dist = MathF.Sqrt( distSq );
				float falloff = 1f - (dist / radius);
				rb.Velocity += (delta / dist + Vector3.Up * 0.35f).Normal * (ExplosionForce * falloff);
			}
		}
	}
}
