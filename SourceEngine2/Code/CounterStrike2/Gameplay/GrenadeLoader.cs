using Sandbox;
using Sandbox.Mounting;
using SourceEngine2.Base;
using SourceEngine2.Formats;
using System;
using System.Collections.Generic;
using System.Linq;
using static SourceEngine2.Base.ParticleData;
using KV = System.Collections.Generic.Dictionary<string, object>;
namespace SourceEngine2.CounterStrike2;

internal sealed record GrenadeDefinition( GrenadeKind Kind, float Fuse, float Duration, string Sound, ParticleLayer[] Particles = null, string Bounce = null, float Soot = 0.5f, string Beep = null, string Wick = null )
{
	public string Loop { get; init; }
	public string FadeOut { get; init; }
	public ParticleLayer[] Burst { get; init; }
	public string[] Shards { get; init; }
}

internal sealed class GrenadeLoader( GameMount mount, GrenadeDefinition grenade, string model = null ) : ResourceLoader
{
	private const string Smoke = "materials/particle/particle_smokegrenade.vtex";
	private const string Glow = "materials/effects/muzzleflash4.vtex";

	private PrefabFile prefab;

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.PrefabFile;
		return name == "effect.prefab" ? new GrenadeLoader( mount, grenade ) : null;
	}

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, grenade.Kind.ToString() ) { NetworkMode = model is null ? NetworkMode.Never : NetworkMode.Object };
			if ( model is null )
				AddEffect( go );
			else
				AddProjectile( go );
		}
		return prefab = builder.Create();
	}

	private void AddProjectile( GameObject go )
	{
		var mesh = Model.Load( mount.Uri( model ) );
		go.AddComponent<ModelRenderer>().Model = mesh;
		var solid = go.AddComponent<SphereCollider>();
		solid.Center = mesh.Bounds.Center;
		solid.Radius = 3;
		if ( grenade.Kind != GrenadeKind.Bomb )
			go.AddComponent<Rigidbody>().EnhancedCcd = true;
		else
			Source2Keypad.Screen( go );
		go.Tags.Add( "debris" );
		if ( grenade.Bounce is not null )
			go.AddComponent<Source2Bounce>().Sound = GameResource.Load<SoundEvent>( grenade.Bounce );
		var projectile = go.AddComponent<Source2Projectile>();
		projectile.Kind = grenade.Kind;
		projectile.Fuse = grenade.Fuse;
		projectile.Duration = grenade.Duration;
		if ( grenade.Sound is not null )
			projectile.Sound = GameResource.Load<SoundEvent>( grenade.Sound );
		if ( grenade.Wick is not null )
		{
			go.AddComponent<Source2Liquid>();
			var wick = go.AddComponent<Source2Wick>();
			wick.Effect = GameObject.GetPrefab( mount.Uri( grenade.Wick ) );
			wick.Height = mesh.Bounds.Maxs.z;
		}
		projectile.Shards = (grenade.Shards ?? []).Select( x => Model.Load( mount.Uri( x ) ) ).ToList();
		if ( grenade.Beep is not null )
			projectile.Beep = GameResource.Load<SoundEvent>( grenade.Beep );
		if ( grenade.Kind != GrenadeKind.Decoy )
			projectile.Effect = GameObject.GetPrefab( $"{Path}/effect.prefab" );
	}

	private void AddEffect( GameObject go )
	{
		if ( grenade.Kind == GrenadeKind.Wick )
		{
			foreach ( var layer in grenade.Particles ?? [] )
				AddLayer( new GameObject( go, true, "Flame" ), layer with { Gravity = Vector3.Up * 50 }, grenade.Duration, 16 );
			return;
		}

		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = grenade.Kind switch
		{
			GrenadeKind.Smoke => grenade.Duration,
			GrenadeKind.Fire => grenade.Duration + 1,
			GrenadeKind.Flash => 4,
			_ => 6
		};

		switch ( grenade.Kind )
		{
			case GrenadeKind.Smoke:
				var smoke = go.AddComponent<Source2Smoke>();
				smoke.Duration = grenade.Duration;
				smoke.Puff = Texture.Load( mount.Uri( Smoke ) );
				break;
			case GrenadeKind.Fire:
				foreach ( var layer in grenade.Burst ?? [] )
					AddLayer( new GameObject( go, true, "Burst" ), layer with { Overbright = MathF.Min( layer.Overbright, 2 ) }, 0, 48 );
				AddFlames( go );
				break;
			case GrenadeKind.Flash:
				AddBurst( go, [Glow], 1, 0.15f, 220, 0, 0 ).Sprite.Additive = true;
				go.AddComponent<Source2FlashBlind>();
				break;
			case GrenadeKind.Bomb:
				AddExplosion( go, 4 );
				break;
			default:
				AddExplosion( go, 1 );
				break;
		}
	}

	private void AddExplosion( GameObject go, float size )
	{
		foreach ( var layer in grenade.Particles ?? [] )
			AddLayer( new GameObject( go, true, "Particles" ), layer with
			{
				Radius = layer.Radius * size,
				Spread = layer.Spread * size,
				Speed = layer.Speed * size,
				Offset = layer.Offset * size
			}, 0, 64 );

		var flash = new GameObject( go, true, "Light" );
		flash.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 0.15f;
		var light = flash.AddComponent<PointLight>();
		light.LightColor = new Color( 20, 10, 3 );
		light.Radius = 600 * size;
		light.Shadows = false;
	}

	private void AddLayer( GameObject go, ParticleLayer layer, float duration, int limit )
	{
		var looping = duration > 0 && layer.Rate > 0;
		var burst = Math.Min( layer.Count, Math.Min( limit, Math.Max( layer.Limit, 1 ) ) );
		go.LocalPosition += layer.Offset + Vector3.Up * (layer.Ground ?? 0);

		var effect = go.AddComponent<ParticleEffect>();
		effect.MaxParticles = Math.Clamp( looping ? layer.Limit : Math.Max( burst, (int)(layer.Rate * layer.Life.y) ), 1, limit );
		effect.Lifetime = new ParticleFloat( layer.Life.x, layer.Life.y );
		effect.ApplyShape = true;
		effect.Scale = new ParticleFloat
		{
			Type = ParticleFloat.ValueType.CurveRange,
			Evaluation = ParticleFloat.EvaluationType.Life,
			CurveA = Grow( layer.Radius.x * 2, layer ),
			CurveB = Grow( layer.Radius.y * 2, layer )
		};
		effect.Roll = layer.Roll is { } roll ? new ParticleFloat( roll.x, roll.y ) : new ParticleFloat( 0, 360 );
		effect.ApplyColor = true;
		effect.ApplyAlpha = true;
		effect.Gradient = new ParticleGradient { Type = ParticleGradient.ValueType.Range, ConstantA = layer.ColorA.WithAlpha( 1 ), ConstantB = layer.ColorB.WithAlpha( 1 ) };
		effect.Brightness = Math.Clamp( layer.Overbright, 1, 8 );
		var fadeIn = Math.Clamp( layer.FadeIn, 0.01f, 0.45f );
		var fadeOut = Math.Clamp( layer.FadeOut, 0.01f, 0.95f - fadeIn );
		effect.Alpha = new ParticleFloat
		{
			Type = ParticleFloat.ValueType.Curve,
			Evaluation = ParticleFloat.EvaluationType.Life,
			CurveA = new Curve( new Curve.Frame( 0, 0 ), new Curve.Frame( fadeIn, layer.Alpha ), new Curve.Frame( 1 - fadeOut, layer.Alpha ), new Curve.Frame( 1, 0 ) )
		};
		effect.Damping = layer.Damping;
		effect.ConstantMovement = layer.Velocity;
		if ( grenade.Kind == GrenadeKind.Wick )
			effect.LocalSpace = 1;
		effect.Force = !layer.Gravity.IsNearZeroLength;
		effect.ForceDirection = layer.Gravity;
		if ( layer.Lift > 0 )
		{
			effect.Force = true;
			var lift = go.AddComponent<Source2Lift>();
			lift.Strength = layer.Lift;
			lift.Duration = grenade.Duration;
		}

		var speed = (layer.Speed.x + layer.Speed.y) / 2;
		ParticleEmitter emitter;
		if ( layer.Ground is not null && speed == 0 )
		{
			var box = go.AddComponent<ParticleBoxEmitter>();
			box.Size = new Vector3( layer.Spread * 2, layer.Spread * 2, 0 );
			emitter = box;
		}
		else
		{
			var sphere = go.AddComponent<ParticleSphereEmitter>();
			sphere.Radius = layer.Spread;
			sphere.Velocity = speed;
			emitter = sphere;
		}
		emitter.Burst = burst;
		emitter.Rate = layer.Rate;
		emitter.Delay = layer.Delay;
		emitter.Loop = false;
		emitter.Duration = looping ? duration : Math.Max( layer.Duration, 0.1f );

		var sprite = go.AddComponent<ParticleSpriteRenderer>();
		sprite.Lighting = layer.Lit && grenade.Kind != GrenadeKind.Wick;
		sprite.Additive = layer.Additive;
		sprite.DepthFeather = grenade.Kind == GrenadeKind.Wick ? 0 : layer.Feather;
		var flipbook = go.AddComponent<Source2Flipbook>();
		flipbook.Frames = Frames( layer.Frames );
		flipbook.FrameRate = flipbook.Frames.Count / Math.Max( (layer.Life.x + layer.Life.y) / 2, 0.05f );
		flipbook.Loop = looping;
		if ( looping )
		{
			flipbook.Origin = new Vector2( 0.5f, 0.75f );
			effect.SheetSequence = true;
			effect.SequenceSpeed = 0;
			effect.SequenceTime = new ParticleFloat
			{
				Type = ParticleFloat.ValueType.Curve,
				Evaluation = ParticleFloat.EvaluationType.Life,
				CurveA = new Curve( new Curve.Frame( 0, 0 ), new Curve.Frame( 1, 0.999f ) )
			};
			sprite.PlaybackSpeed = 0;
		}
	}

	private static Curve Grow( float size, ParticleLayer layer )
		=> new( new Curve.Frame( 0, size * layer.StartScale ), new Curve.Frame( 1, size * layer.EndScale ) );

	private (ParticleEffect Effect, ParticleSpriteRenderer Sprite) AddBurst( GameObject go, string[] textures, int count, float lifetime, float size, float radius, float speed )
	{
		var effect = go.AddComponent<ParticleEffect>();
		effect.MaxParticles = count;
		effect.Lifetime = lifetime;
		effect.ApplyShape = true;
		effect.Scale = size;
		effect.Roll = new ParticleFloat( 0, 360 );
		effect.ApplyColor = true;
		effect.ApplyAlpha = true;
		effect.Alpha = Fade( 0.02f, 0.4f );
		var emitter = go.AddComponent<ParticleSphereEmitter>();
		emitter.Radius = radius;
		emitter.Velocity = speed;
		emitter.Burst = count;
		emitter.Rate = 0;
		emitter.Loop = false;
		emitter.Duration = 0.1f;
		var sprite = go.AddComponent<ParticleSpriteRenderer>();
		sprite.Lighting = false;
		var flipbook = go.AddComponent<Source2Flipbook>();
		flipbook.Frames = Frames( textures );
		flipbook.FrameRate = flipbook.Frames.Count / lifetime;
		return (effect, sprite);
	}

	private List<Texture> Frames( string[] textures )
		=> (textures ?? []).Select( x => Texture.Load( mount.Uri( x ) ) ).ToList();

	private static ParticleFloat Fade( float full, float hold ) => new()
	{
		Type = ParticleFloat.ValueType.Curve,
		Evaluation = ParticleFloat.EvaluationType.Life,
		CurveA = new Curve( new Curve.Frame( 0, 0 ), new Curve.Frame( full, 1 ), new Curve.Frame( hold, 1 ), new Curve.Frame( 1, 0 ) )
	};

	private void AddFlames( GameObject go )
	{
		var inferno = go.AddComponent<Source2Inferno>();
		inferno.Duration = grenade.Duration;
		if ( grenade.Loop is not null )
			inferno.Loop = GameResource.Load<SoundEvent>( grenade.Loop );
		if ( grenade.FadeOut is not null )
			inferno.FadeOut = GameResource.Load<SoundEvent>( grenade.FadeOut );
		const int count = 24;
		for ( var i = 0; i < count; i++ )
		{
			var spread = MathF.Sqrt( i / (float)count );
			var position = Rotation.FromYaw( i * 137.5f ).Forward * (140 * spread);
			foreach ( var layer in grenade.Particles ?? [] )
			{
				var flame = new GameObject( go, true, "Flame" );
				flame.LocalPosition = position;
				AddLayer( new GameObject( flame, true, "Particles" ), layer, grenade.Duration, 12 );
			}
		}

		for ( var i = 0; i < 5; i++ )
		{
			var smoke = new GameObject( go, true, "Smoke" );
			smoke.LocalPosition = Vector3.Up * 60 + (i == 0 ? Vector3.Zero : Rotation.FromYaw( i * 90 ).Forward * 80);
			var (drift, sprite) = AddStream( smoke, 2, 3, 3, 10, 30 );
			sprite.DepthFeather = 30;
			drift.Scale = new ParticleFloat( 90, 150 );
			drift.Tint = new Color( 0.05f, 0.045f, 0.04f, grenade.Soot );
			drift.ConstantMovement = Vector3.Up * 55;
			smoke.AddComponent<Source2Flipbook>().Frames = Frames( [Smoke] );
		}

		var light = go.AddComponent<PointLight>();
		light.LightColor = new Color( 5, 2.2f, 0.6f );
		light.Radius = 450;
		light.Shadows = false;
	}

	private (ParticleEffect, ParticleSpriteRenderer) AddStream( GameObject go, float shortest, float longest, float rate, int limit, float radius )
	{
		var effect = go.AddComponent<ParticleEffect>();
		effect.MaxParticles = limit;
		effect.Lifetime = new ParticleFloat( shortest, longest );
		effect.ApplyShape = true;
		effect.ApplyColor = true;
		effect.ApplyAlpha = true;
		effect.Alpha = Fade( 0.15f, 0.6f );
		var emitter = go.AddComponent<ParticleSphereEmitter>();
		emitter.Radius = radius;
		emitter.Velocity = 0;
		emitter.Burst = 1;
		emitter.Rate = rate;
		emitter.Loop = false;
		emitter.Duration = grenade.Duration;
		var sprite = go.AddComponent<ParticleSpriteRenderer>();
		sprite.Lighting = false;
		return (effect, sprite);
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( prefab );
		prefab = null;
		
	}
}
