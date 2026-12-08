using Sandbox;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class ThrownMatch : Component
{
	[Property] public Vector3 Acceleration { get; set; }
	[Property] public float Lifetime { get; set; }
	[Property] public float Radius { get; set; }
	Vector3 velocity;
	GameObject thrower, lastProjectile, lastActor;
	[Sync( SyncFlags.FromHost )] TimeUntil expires { get; set; }
	[Sync( SyncFlags.FromHost )] bool burning { get; set; }
	[Property] public float FadeTime { get; set; }
	[Property] public float WaitAfterFade { get; set; }
	[Property] public ParticleEffect Flame { get; set; }
	[Property] public PointLight Light { get; set; }
	[Property] public float LightRadius { get; set; }
	[Property] public float LightBrightness { get; set; }
	[Property] public Vector2 FlameSize { get; set; }
	float FullLifetime => Lifetime + FadeTime + WaitAfterFade;
	[Property] public float ContactRadius { get; set; }
	bool settled, smoked, litFuel;
	[Property] public GameObject Smoke { get; set; }

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Extinguish( Vector3 position )
	{
		if ( !Application.IsDedicatedServer ) Smoke.Clone( position );
	}

	internal void Launch( GameObject owner )
	{
		thrower = owner;
		velocity = WorldRotation.Forward * (800 * Units.InchesPerUnit);
		expires = FullLifetime;
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || !burning || !Flame.IsValid() ) return;
		float elapsed = FadeTime + WaitAfterFade - expires;
		if ( elapsed <= 0 ) return;
		float fade = (elapsed / (FadeTime + 1)).Clamp( 0, 1 );
		if ( Light.IsValid() )
		{
			Light.Radius = UnrealLight.WorldRadius( LightRadius * (1 - fade) ) * Units.InchesPerUnit;
			Light.Intensity = UnrealLight.Intensity( LightBrightness * (1 - fade) );
		}
		float shrink = FlameSize.x * fade;
		Flame.InitialScale = new( System.MathF.Max( 0, FlameSize.x - shrink ), System.MathF.Max( 0, FlameSize.y - shrink ) );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( expires <= 0 ) { GameObject.Destroy(); return; }
		if ( burning && !smoked && expires <= WaitAfterFade )
		{
			smoked = true;
			Extinguish( WorldPosition );
		}
		if ( burning && !litFuel && expires > FadeTime + WaitAfterFade )
		{
			FuelTrail nearest = null;
			float closest = float.MaxValue;
			foreach ( var trail in Scene.GetAllComponents<FuelTrail>() )
			{
				float distance = WorldPosition.DistanceSquared( trail.WorldPosition );
				if ( distance >= closest || !trail.CanLight( WorldPosition, ContactRadius ) ) continue;
				closest = distance;
				nearest = trail;
			}
			FluidPuddle pool = null;
			foreach ( var candidate in Scene.GetAllComponents<FluidPuddle>() )
			{
				float distance = WorldPosition.DistanceSquared( candidate.WorldPosition );
				if ( distance > closest || !candidate.CanLight( WorldPosition, ContactRadius ) ) continue;
				closest = distance;
				pool = candidate;
			}
			if ( pool.IsValid() )
			{
				pool.Ignite( thrower );
				litFuel = true;
			}
			else if ( nearest.IsValid() )
			{
				nearest.Ignite( WorldPosition );
				litFuel = true;
			}
		}
		if ( settled ) return;
		if ( !burning || expires > FadeTime + WaitAfterFade ) velocity += Acceleration * Time.Delta;
		var trace = Scene.Trace.Ray( WorldPosition, WorldPosition + velocity * Time.Delta ).Radius( Radius )
			.IgnoreGameObjectHierarchy( thrower ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" );
		var hit = trace.Run();
		// A touch fires once on entry. Keep falling through the same actor until the sweep clears it.
		if ( lastActor.IsValid() && hit.Hit && lastActor.IsDescendant( hit.GameObject ) )
		{
			trace = trace.IgnoreGameObjectHierarchy( lastActor );
			hit = trace.Run();
		}
		else
			lastActor = null;
		// Touch projectiles along the sweep while still testing solid geometry behind them.
		GameObject touching = null;
		while ( hit.Hit && hit.GameObject.GetComponentInParent<Grenade>() is { } grenade )
		{
			touching = grenade.GameObject;
			if ( touching != lastProjectile ) grenade.LightByMatch();
			trace = trace.IgnoreGameObjectHierarchy( touching );
			hit = trace.Run();
		}
		lastProjectile = touching;
		WorldPosition = hit.EndPosition;
		if ( !hit.Hit ) return;
		if ( !burning )
		{
			burning = true;
			expires = FullLifetime;
		}
		var actor = hit.GameObject.GetComponentInParent<Prop>()?.GameObject ?? hit.GameObject.GetComponentInParent<Sandbox.Npcs.BaseNpc>()?.GameObject ??
			hit.GameObject.GetComponentInParent<PlayerController>()?.GameObject;
		if ( actor.IsValid() )
		{
			lastActor = actor;
			velocity = new Vector3( -0.15f * velocity.x, -0.15f * velocity.y, velocity.z );
			return;
		}
		velocity = Vector3.Reflect( velocity, hit.Normal ) * 0.15f;
		settled = velocity.Length < 60 * Units.InchesPerUnit && hit.Normal.z > 0.7f;
	}
}
