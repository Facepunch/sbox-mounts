using System;

namespace Respawn;

internal sealed class SourceSurfaceImpactLoader( SourceSurfaceImpact.Kind kind ) : ResourceLoader<RespawnGameMount>
{
	internal static string PrefabPath( SourceSurfaceImpact.Kind kind ) => $"effects/surfaces/{kind.ToString().ToLowerInvariant()}.prefab";
	PrefabFile prefab;

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, $"{kind} impact" );
			var impact = root.AddComponent<SourceSurfaceImpact>();
			impact.MountName = Host.Ident;
			impact.Effect = kind;
		}
		return prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( prefab );
		prefab = null;
		base.Shutdown();
	}
}

public sealed class SourceSurfaceImpact : Component
{
	[Property] public string MountName { get; set; }
	public enum Kind { Cement, Wood, Soil, Flesh, AlienFlesh }
	[Property] public Kind Effect { get; set; }

	internal static Kind? FromMaterial( char code ) => code switch
	{
		'C' or 'T' => Kind.Cement,
		'W' => Kind.Wood,
		'D' or 'N' => Kind.Soil,
		'B' or 'F' => Kind.Flesh,
		'A' or 'H' => Kind.AlienFlesh,
		_ => null
	};

	protected override void OnStart()
	{
		// BaseCombatWeapon places the prefab facing into the surface.
		var normal = -WorldRotation.Forward;
		switch ( Effect )
		{
			case Kind.Soil:
				SoilImpact( WorldPosition + normal, normal );
				break;
			case Kind.Cement or Kind.Wood:
				DebrisImpact( WorldPosition, normal );
				break;
			case Kind.Flesh or Kind.AlienFlesh:
				var particle = GetComponentInParent<CreatureNpc>()?.BloodImpactParticle;
				if ( string.IsNullOrEmpty( particle ) )
					particle = Effect == Kind.AlienFlesh ? "blood_impact_yellow_01" : "blood_impact_red_01";
				MountedEffects.Spawn( particle, WorldTransform, MountName );
				break;
		}
		GameObject.Destroy();
	}

	static readonly ParticleFloat SmokeFade = WeaponEffects.LinearOverLife( 1, 0 );

	void DebrisImpact( Vector3 position, Vector3 normal )
	{
		var origin = position + normal;
		var count = Game.Random.Int( 4, 16 );
		var first = 0;
		for ( var i = 0; i < count; i++ ) first += Game.Random.Int( 0, 1 );
		for ( var variant = 1; variant <= 2; variant++ )
		{
			var pieces = variant == 1 ? first : count - first;
			if ( pieces == 0 ) continue;
			var name = Effect == Kind.Wood ? "wood" : "cement";
			var effect = Particles.Emitter( Game.ActiveScene, $"effects/fleck_{name}{variant}", MountName, false, true, pieces );
			if ( !effect.IsValid() ) continue;
			effect.WorldPosition = origin;
			effect.Lifetime = 3;
			effect.Force = true;
			effect.ForceDirection = Vector3.Down * 800;
			effect.Collision = true;
			effect.Bounce = 0.3f;
			effect.ApplyAlpha = true;
			effect.Alpha = SmokeFade;
			effect.ApplyRotation = true;
			effect.InitialRoll = new ParticleFloat( 0, 360 );
			effect.AngularVelocity = new ParticleVector3 { Z = new( 0, 360 ) };
			for ( var i = 0; i < pieces; i++ )
			{
				if ( effect.Emit( origin, 0 ) is not { } chip ) continue;
				var size = Game.Random.Int( 1, 2 );
				chip.Size = size * 2;
				chip.Velocity = (normal + Particles.InCube( 0.4f )) * (Game.Random.Float( 64, 128 ) * (3 - size));
				chip.Color = DebrisTint( Game.Random.Float( 0.75f, 1.25f ) );
			}
			effect.Invoke( 3, effect.DestroyGameObject );
		}

		var dustOrigin = origin + normal;
		var smoke = ImpactDust( dustOrigin, "particle/particle_smokegrenade", 2, 8, 1 );
		if ( smoke.IsValid() )
		{
			for ( var i = 1; i <= 2; i++ )
			{
				var velocity = (normal + Particles.InCube( 0.8f )) * Game.Random.Float( 2, 24 );
				velocity.z -= Game.Random.Float( 8, 32 );
				AddDust( smoke, velocity * i, Game.Random.Int( 2, 4 ), 1, Game.Random.Int( 100, 200 ) );
			}
		}

		var haze = ImpactDust( dustOrigin, "particle/particle_smokegrenade", 1, 4, 1.5f );
		if ( haze.IsValid() )
		{
			var cap = (normal + Particles.InCube( 0.8f )) * Game.Random.Float( 2, 24 );
			AddDust( haze, cap.WithZ( Game.Random.Float( -2, 2 ) ), Game.Random.Int( 4, 8 ), Game.Random.Float( 1, 1.5f ), Game.Random.Int( 100, 200 ) );
		}

		var dust = ImpactDust( dustOrigin, "effects/blood", 4, 4, 0.5f );
		if ( !dust.IsValid() ) return;
		for ( var i = 0; i < 4; i++ )
		{
			var velocity = (normal + Particles.InCube( 0.8f )) * Game.Random.Float( 8, 32 );
			velocity.z -= Game.Random.Float( 8, 64 );
			AddDust( dust, velocity, Game.Random.Int( 1, 4 ), Game.Random.Float( 0.25f, 0.5f ), 255 );
		}
	}

	void SoilImpact( Vector3 origin, Vector3 normal )
	{
		var smoke = ImpactDust( origin, "particle/particle_smokegrenade", 8, 4, 1 );
		var grit = ImpactDust( origin, "effects/blood", 4, 2, 0.75f );
		if ( smoke.IsValid() ) smoke.Damping = 18.42f;
		if ( grit.IsValid() ) grit.Damping = 18.42f;

		for ( int i = 0; i < 4; i++ )
		{
			Vector3 Burst() => (normal * Game.Random.Float( 1, 6 ) + Particles.InCube( 0.2f )).Normal * Game.Random.Float( 250, 500 ) * i;
			if ( smoke.IsValid() )
			{
				AddDust( smoke, Burst(), Game.Random.Int( 3, 4 ) * (i + 1), Game.Random.Float( 0.5f, 1 ), Game.Random.Int( 32, 255 ) );
				AddDust( smoke, (normal + Particles.InCube( 1 )).Normal * Game.Random.Float( 0, 50 ), Game.Random.Int( 1, 4 ), Game.Random.Float( 0.5f, 1 ), Game.Random.Int( 32, 64 ) );
			}
			if ( grit.IsValid() )
				AddDust( grit, Burst(), Game.Random.Int( 2, 4 ) * (i + 1), Game.Random.Float( 0.25f, 0.75f ), 255 );
		}
	}

	static Color DebrisTint( float shade )
	{
		var linear = MathF.Pow( 0.5f * shade, 2.2f );
		return new Color( linear, linear, linear );
	}

	ParticleEffect ImpactDust( Vector3 position, string material, int count, float growth, float lifetime )
	{
		var effect = Particles.Emitter( Game.ActiveScene, material, MountName, false, true, count );
		if ( !effect.IsValid() ) return null;
		effect.WorldPosition = position;
		effect.ApplyShape = true;
		effect.Scale = WeaponEffects.LinearOverLife( 1, growth );
		effect.ApplyAlpha = true;
		effect.Alpha = SmokeFade;
		effect.ApplyRotation = true;
		effect.InitialRoll = new ParticleFloat( 0, 360 );
		effect.AngularVelocity = new ParticleVector3 { Z = new( -115, 115 ) };
		var renderer = effect.GetComponent<ParticleSpriteRenderer>();
		renderer.DepthFeather = MathF.Max( renderer.DepthFeather, 4 );
		renderer.CameraFadeNear = 16;
		renderer.CameraFadeFar = 64;
		effect.Invoke( lifetime, effect.DestroyGameObject );
		return effect;
	}

	static void AddDust( ParticleEffect effect, Vector3 velocity, float radius, float life, int alpha )
	{
		effect.Lifetime = life;
		if ( effect.Emit( effect.WorldPosition, 0 ) is not { } puff ) return;
		puff.Velocity = velocity;
		puff.StartScale = radius * 2;
		puff.Size = puff.StartScale;
		puff.Color = DebrisTint( Game.Random.Float( 0.5f, 1.25f ) ).WithAlpha( alpha / 255f );
	}
}
